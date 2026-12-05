using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;
namespace PenguinPlank.Infrastructure.Fulfillment;

/// <summary>
/// Stores the choice of the workshop's Shopify location as the sync's existing location mapping: the chosen Shopify location
/// maps to the workshop, so the sync's location lookup sends its stock there.
/// </summary>
public sealed class EfWorkshopShopifyLocationStore : IWorkshopShopifyLocationStore
{
    private const string LocationOwnerType = "Location";
    private const string ShopifyPlatform = "Shopify";
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the store.</summary>
    /// <param name="dbContext">The scoped context.</param>
    /// <param name="identifierGenerator">Generates identifiers for new mappings.</param>
    /// <param name="timeProvider">The clock.</param>
    public EfWorkshopShopifyLocationStore(PenguinPlankDbContext dbContext, IIdentifierGenerator identifierGenerator, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _dbContext = dbContext;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ShopifyLocationChoice>> ListAsync(CancellationToken cancellationToken)
    {
        Guid? workshopId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        Guid[] connections = await _dbContext.IntegrationConnections.AsNoTracking()
            .Where(connection => connection.Platform == ShopifyPlatform)
            .Select(connection => connection.Id)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var mappings = await _dbContext.EntityMappings.AsNoTracking()
            .Where(mapping => mapping.OwnerType == LocationOwnerType && connections.Contains(mapping.ConnectionId))
            .Select(mapping => new { mapping.ConnectionId, mapping.ExternalId, mapping.InternalId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        Guid[] mappedLocalIds = [.. mappings.Select(mapping => mapping.InternalId).Distinct()];
        Dictionary<Guid, string> localNames = await _dbContext.Locations.AsNoTracking()
            .Where(location => mappedLocalIds.Contains(location.Id))
            .ToDictionaryAsync(location => location.Id, location => location.Name, cancellationToken).ConfigureAwait(false);
        var reported = (await _dbContext.ShopifyInventorySnapshots.AsNoTracking()
            .Where(row => connections.Contains(row.ConnectionId))
            .Select(row => new { row.ConnectionId, row.ShopifyLocationId, row.LocationName, row.Available, row.SyncedAtUtc })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(row => (row.ConnectionId, row.ShopifyLocationId))
            .ToDictionary(
                group => group.Key,
                group => (Name: group.OrderByDescending(row => row.SyncedAtUtc).First().LocationName, Units: group.Sum(row => Math.Max(0, row.Available))));

        // Every Shopify location the sync has seen: mapped ones, and ones that only appear in the stored quantities.
        IEnumerable<(Guid ConnectionId, string LocationId)> keys = mappings.Select(mapping => (mapping.ConnectionId, mapping.ExternalId))
            .Concat(reported.Keys)
            .Distinct();
        return
        [
            .. keys.Select(key =>
            {
                var mapping = mappings.FirstOrDefault(item => item.ConnectionId == key.ConnectionId && item.ExternalId == key.LocationId);
                bool isWorkshop = mapping is not null && mapping.InternalId == workshopId;
                (string Name, int Units) seen = reported.GetValueOrDefault(key);
                string name = seen.Name
                    ?? (mapping is not null && !isWorkshop ? localNames.GetValueOrDefault(mapping.InternalId) : null)
                    ?? key.LocationId;
                return new ShopifyLocationChoice(key.ConnectionId, key.LocationId, name, isWorkshop, seen.Units);
            })
            .OrderByDescending(choice => choice.IsWorkshop)
            .ThenBy(choice => choice.Name, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<RetiredBalance>>> FindBalancesToRetireAsync(Guid connectionId, string shopifyLocationId, CancellationToken cancellationToken)
    {
        Result<Guid> workshop = await ValidateAsync(connectionId, shopifyLocationId, cancellationToken).ConfigureAwait(false);
        if (workshop.IsFailure)
        {
            return Result.Failure<IReadOnlyList<RetiredBalance>>(workshop.Error);
        }

        Guid[] retiring = await RetiringLocationIdsAsync(connectionId, workshop.Value, cancellationToken).ConfigureAwait(false);
        List<RetiredBalance> balances = await _dbContext.InventoryBalances.AsNoTracking()
            .Where(balance => retiring.Contains(balance.LocationId) && balance.Quantity != 0)
            .OrderBy(balance => balance.LocationId).ThenBy(balance => balance.VariantId)
            .Select(balance => new RetiredBalance(balance.LocationId, balance.VariantId, balance.Quantity))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success<IReadOnlyList<RetiredBalance>>(balances);
    }

    /// <inheritdoc />
    public async Task<Result> MapToWorkshopAsync(Guid connectionId, string shopifyLocationId, CancellationToken cancellationToken)
    {
        Result<Guid> workshop = await ValidateAsync(connectionId, shopifyLocationId, cancellationToken).ConfigureAwait(false);
        if (workshop.IsFailure)
        {
            return Result.Failure(workshop.Error);
        }

        Guid[] retiring = await RetiringLocationIdsAsync(connectionId, workshop.Value, cancellationToken).ConfigureAwait(false);
        IntegrationConnection connection = await _dbContext.IntegrationConnections.AsNoTracking()
            .SingleAsync(item => item.Id == connectionId, cancellationToken).ConfigureAwait(false);
        List<EntityMapping> mappings = await _dbContext.EntityMappings
            .Where(mapping => mapping.ConnectionId == connectionId && mapping.OwnerType == LocationOwnerType)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        EntityMapping? chosen = mappings.FirstOrDefault(mapping => mapping.ExternalId == shopifyLocationId);
        if (chosen is null)
        {
            _dbContext.EntityMappings.Add(new EntityMapping
            {
                Id = _identifierGenerator.NewId(),
                ConnectionId = connectionId,
                Platform = connection.Platform,
                Account = connection.Account,
                ExternalId = shopifyLocationId,
                OwnerType = LocationOwnerType,
                InternalId = workshop.Value,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }
        else
        {
            chosen.InternalId = workshop.Value;
            chosen.UpdatedAtUtc = now;
        }

        // The other Shopify locations hold no stock for this business, so the sync should no longer stock them locally.
        _dbContext.EntityMappings.RemoveRange(mappings.Where(mapping => mapping.ExternalId != shopifyLocationId));
        List<Location> retired = await _dbContext.Locations
            .Where(location => retiring.Contains(location.Id) && location.ActiveFlag)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (Location location in retired)
        {
            location.ActiveFlag = false;
            location.UpdatedAtUtc = now;
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    // Returns the workshop's id after checking the connection is a Shopify connection and the Shopify location is one the
    // sync has seen for it.
    private async Task<Result<Guid>> ValidateAsync(Guid connectionId, string shopifyLocationId, CancellationToken cancellationToken)
    {
        bool isShopify = await _dbContext.IntegrationConnections.AsNoTracking()
            .AnyAsync(connection => connection.Id == connectionId && connection.Platform == ShopifyPlatform, cancellationToken).ConfigureAwait(false);
        if (!isShopify)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The Shopify connection was not found.");
        }

        bool known = await _dbContext.EntityMappings.AsNoTracking()
                .AnyAsync(mapping => mapping.ConnectionId == connectionId && mapping.OwnerType == LocationOwnerType && mapping.ExternalId == shopifyLocationId, cancellationToken).ConfigureAwait(false)
            || await _dbContext.ShopifyInventorySnapshots.AsNoTracking()
                .AnyAsync(row => row.ConnectionId == connectionId && row.ShopifyLocationId == shopifyLocationId, cancellationToken).ConfigureAwait(false);
        if (!known)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "That Shopify location has not been seen by a sync. Run a Shopify sync first.");
        }

        Guid? workshop = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        return workshop is Guid id
            ? Result.Success(id)
            : Result.Failure<Guid>(ErrorCode.Validation, "There is no active Workshop location.");
    }

    // The sync-created Shopify locations mapped for this connection. The workshop and event locations are never included.
    private async Task<Guid[]> RetiringLocationIdsAsync(Guid connectionId, Guid workshopId, CancellationToken cancellationToken)
    {
        Guid[] mapped = await _dbContext.EntityMappings.AsNoTracking()
            .Where(mapping => mapping.ConnectionId == connectionId && mapping.OwnerType == LocationOwnerType && mapping.InternalId != workshopId)
            .Select(mapping => mapping.InternalId)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return await _dbContext.Locations.AsNoTracking()
            .Where(location => mapped.Contains(location.Id) && location.Type == LocationType.Shopify)
            .Select(location => location.Id)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
    }
}
