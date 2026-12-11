using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;
namespace PenguinPlank.Infrastructure.Fulfillment;

/// <summary>
/// Loads the linked Faire orders and the workshop's Shopify connection, with its variant links and the counts the last sync
/// stored at the workshop's Shopify location. Orders are read from the connection the workshop is linked to, because that
/// location's stock is what fills orders.
/// </summary>
public sealed class EfShopifyCommitmentContextStore : IShopifyCommitmentContextStore
{
    private const string LocationOwnerType = "Location";
    private readonly PenguinPlankDbContext _dbContext;
    private readonly ICredentialStore _credentials;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The context to read with.</param>
    /// <param name="credentials">Resolves the connection's credential reference.</param>
    public EfShopifyCommitmentContextStore(PenguinPlankDbContext dbContext, ICredentialStore credentials)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(credentials);
        _dbContext = dbContext;
        _credentials = credentials;
    }

    /// <inheritdoc />
    public async Task<ShopifyCommitmentContext> LoadAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(faireOrderIds);
        Guid[] ids = [.. faireOrderIds.Distinct()];
        List<LinkedFaireOrder> orders = ids.Length == 0
            ? []
            : (await _dbContext.FaireOrders
                .AsNoTracking()
                // A shipped order no longer holds Shopify stock in the plan.
                .Where(order => ids.Contains(order.Id) && order.ShopifyOrderReference != null && order.ShippedAtUtc == null && order.Source == OrderSource.Faire)
                .Select(order => new { order.Id, order.ShopifyOrderReference, order.ShipDate, order.OrderNumber })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .Where(order => !string.IsNullOrWhiteSpace(order.ShopifyOrderReference))
                .OrderBy(order => order.Id)
                // The Where above keeps only orders with a Shopify reference.
                .Select(order => new LinkedFaireOrder(order.Id, order.ShopifyOrderReference!.Trim(), order.ShipDate, order.OrderNumber))
                .ToList();
        if (orders.Count == 0)
        {
            return Unavailable(orders, null);
        }

        Guid? workshopId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        var workshopLinks = workshopId is Guid workshop
            ? await _dbContext.EntityMappings
                .AsNoTracking()
                .Where(mapping => mapping.OwnerType == LocationOwnerType && mapping.InternalId == workshop)
                .Select(mapping => new { mapping.ConnectionId, mapping.ExternalId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false)
            : [];
        Guid[] connectionIds = [.. workshopLinks.Select(link => link.ConnectionId).Distinct()];
        if (connectionIds.Length != 1)
        {
            return Unavailable(orders, connectionIds.Length == 0
                ? "Choose the workshop's Shopify location in Settings before linked Shopify orders can be read."
                : "The workshop is linked to more than one Shopify connection, so linked Shopify orders cannot be read.");
        }

        Guid connectionId = connectionIds[0];
        var connection = await _dbContext.IntegrationConnections
            .AsNoTracking()
            .Where(row => row.Id == connectionId)
            .Select(row => new { row.Platform, row.Account, row.ApiVersion, row.IsPaused })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (connection is null || connection.IsPaused || !string.Equals(connection.Platform, "Shopify", StringComparison.OrdinalIgnoreCase))
        {
            return Unavailable(orders, "The workshop's Shopify connection is paused or missing, so linked Shopify orders cannot be read.");
        }

        Result<CredentialResolution> credential = await _credentials.ResolveAsync(connectionId, cancellationToken).ConfigureAwait(false);
        if (credential.IsFailure || credential.Value is not { Decision: CredentialUseDecision.Usable, Reference: not null } usable)
        {
            return Unavailable(orders, "The workshop's Shopify connection has no usable credential, so linked Shopify orders cannot be read.");
        }

        var links = await _dbContext.ShopifyVariantLinks
            .AsNoTracking()
            .Where(link => link.ConnectionId == connectionId)
            .Select(link => new { link.VariantId, link.ShopifyVariantId, link.ShopifyInventoryItemId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        string[] locationIds = [.. workshopLinks.Select(link => link.ExternalId).Distinct()];
        List<ShopifyInventorySnapshot> rows = await _dbContext.ShopifyInventorySnapshots
            .AsNoTracking()
            .Where(row => row.ConnectionId == connectionId && locationIds.Contains(row.ShopifyLocationId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var counts = new Dictionary<Guid, WorkshopVariantCount>();
        foreach (var link in links)
        {
            ShopifyInventorySnapshot[] atWorkshop = [.. rows.Where(row => row.ShopifyInventoryItemId == link.ShopifyInventoryItemId)];
            if (atWorkshop.Length > 0)
            {
                // Unlike the plan's available count, an oversold (negative) count is kept. Committed and on hand stay unknown when any
                // row was synced before they were stored.
                int available = (int)Math.Clamp(atWorkshop.Sum(row => (long)row.Available), int.MinValue, int.MaxValue);
                int? committed = atWorkshop.All(row => row.Committed is not null) ? (int)Math.Clamp(atWorkshop.Sum(row => (long)row.Committed.GetValueOrDefault()), int.MinValue, int.MaxValue) : null;
                int? onHand = atWorkshop.All(row => row.OnHand is not null) ? (int)Math.Clamp(atWorkshop.Sum(row => (long)row.OnHand.GetValueOrDefault()), int.MinValue, int.MaxValue) : null;
                counts[link.VariantId] = new WorkshopVariantCount(available, atWorkshop.Min(row => row.SyncedAtUtc), committed, onHand);
            }
        }

        Dictionary<string, Guid> variants = links
            .GroupBy(link => link.ShopifyVariantId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().VariantId, StringComparer.Ordinal);
        return new ShopifyCommitmentContext(
            new ShopifyStore(connection.Account, connection.ApiVersion, usable.Reference.Value),
            null,
            orders,
            variants,
            counts);
    }

    private static ShopifyCommitmentContext Unavailable(List<LinkedFaireOrder> orders, string? problem) =>
        new(null, problem, orders, new Dictionary<string, Guid>(), new Dictionary<Guid, WorkshopVariantCount>());
}
