using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>The EF Core implementation of <see cref="IShopifySyncStore"/>.</summary>
public sealed class EfShopifySyncStore : IShopifySyncStore
{
    private const string VariantOwnerType = "ProductVariant";
    private const string LocationOwnerType = "Location";
    private const string LocationCodePrefix = "SHOPIFY-";
    private const int MaxLocationNameLength = 200;
    private const int MaxLocationCodeLength = 64;
    private const int LookupBatchSize = 500;

    private readonly PenguinPlankDbContext _dbContext;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the store over the scoped database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="identifierGenerator">Generates identifiers for new rows.</param>
    /// <param name="timeProvider">The clock.</param>
    public EfShopifySyncStore(
        PenguinPlankDbContext dbContext,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task<ShopifySyncConnection?> GetConnectionAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        return _dbContext.IntegrationConnections
            .AsNoTracking()
            .Where(connection => connection.Id == connectionId)
            .Select(connection => new ShopifySyncConnection(connection.Id, connection.Platform, connection.Account, connection.ApiVersion))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ResolvedShopifyVariant>> ResolveVariantsAsync(
        ShopifySyncConnection connection,
        IReadOnlyList<ShopifyVariantLookup> lookups,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(lookups);

        var variantByShopifyId = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var variantByKey = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (ShopifyVariantLookup[] batch in lookups.Chunk(LookupBatchSize))
        {
            string[] ids = batch.Select(lookup => lookup.ShopifyVariantId).ToArray();
            string[] keys = batch.Select(lookup => lookup.ImportKey).ToArray();

            var links = await _dbContext.ShopifyVariantLinks
                .AsNoTracking()
                .Where(link => link.ConnectionId == connection.Id && ids.Contains(link.ShopifyVariantId))
                .Select(link => new { link.ShopifyVariantId, link.VariantId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var link in links)
            {
                variantByShopifyId[link.ShopifyVariantId] = link.VariantId;
            }

            var mappings = await _dbContext.EntityMappings
                .AsNoTracking()
                .Where(mapping => mapping.Platform == connection.Platform
                    && mapping.Account == connection.Account
                    && mapping.OwnerType == VariantOwnerType
                    && keys.Contains(mapping.ExternalId))
                .Select(mapping => new { mapping.ExternalId, mapping.InternalId })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var mapping in mappings)
            {
                variantByKey[mapping.ExternalId] = mapping.InternalId;
            }
        }

        var candidates = new List<(string ShopifyVariantId, Guid VariantId)>();
        foreach (ShopifyVariantLookup lookup in lookups)
        {
            if (variantByShopifyId.TryGetValue(lookup.ShopifyVariantId, out Guid linked))
            {
                candidates.Add((lookup.ShopifyVariantId, linked));
            }
            else if (variantByKey.TryGetValue(lookup.ImportKey, out Guid mapped))
            {
                candidates.Add((lookup.ShopifyVariantId, mapped));
            }
        }

        Guid[] candidateIds = candidates.Select(candidate => candidate.VariantId).Distinct().ToArray();
        var modes = new Dictionary<Guid, TrackingMode>();
        foreach (Guid[] batch in candidateIds.Chunk(LookupBatchSize))
        {
            var found = await _dbContext.ProductVariants
                .AsNoTracking()
                .Where(variant => batch.Contains(variant.Id))
                .Select(variant => new { variant.Id, variant.TrackingMode })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var variant in found)
            {
                modes[variant.Id] = variant.TrackingMode;
            }
        }

        // A local variant is claimed by one Shopify variant only; the first in Shopify order wins.
        var claimed = new HashSet<Guid>();
        var resolved = new List<ResolvedShopifyVariant>();
        foreach ((string shopifyVariantId, Guid variantId) in candidates)
        {
            if (modes.TryGetValue(variantId, out TrackingMode mode) && claimed.Add(variantId))
            {
                resolved.Add(new ResolvedShopifyVariant(shopifyVariantId, variantId, mode));
            }
        }

        return resolved;
    }

    /// <inheritdoc />
    public async Task<int> UpsertLinksAsync(
        Guid connectionId,
        IReadOnlyList<ShopifyVariantLinkRequest> links,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(links);

        if (links.Count == 0)
        {
            return 0;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<ShopifyVariantLink> existing = await _dbContext.ShopifyVariantLinks
            .Where(link => link.ConnectionId == connectionId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var byVariant = existing.ToDictionary(link => link.VariantId);
        var byShopifyVariant = existing.ToDictionary(link => link.ShopifyVariantId, StringComparer.Ordinal);

        int changed = 0;
        foreach (ShopifyVariantLinkRequest request in links)
        {
            ShopifyVariantLink? link = byShopifyVariant.GetValueOrDefault(request.ShopifyVariantId) ?? byVariant.GetValueOrDefault(request.VariantId);
            if (link is null)
            {
                link = new ShopifyVariantLink
                {
                    Id = _identifierGenerator.NewId(),
                    ConnectionId = connectionId,
                    VariantId = request.VariantId,
                    ShopifyVariantId = request.ShopifyVariantId,
                    ShopifyInventoryItemId = request.ShopifyInventoryItemId,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                };
                _dbContext.ShopifyVariantLinks.Add(link);
                byVariant[link.VariantId] = link;
                byShopifyVariant[link.ShopifyVariantId] = link;
                changed++;
            }
            else if (link.VariantId != request.VariantId
                || link.ShopifyVariantId != request.ShopifyVariantId
                || link.ShopifyInventoryItemId != request.ShopifyInventoryItemId)
            {
                link.VariantId = request.VariantId;
                link.ShopifyVariantId = request.ShopifyVariantId;
                link.ShopifyInventoryItemId = request.ShopifyInventoryItemId;
                link.UpdatedAtUtc = now;
                byVariant[link.VariantId] = link;
                byShopifyVariant[link.ShopifyVariantId] = link;
                changed++;
            }
        }

        if (changed > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return changed;
    }

    /// <inheritdoc />
    public async Task<Guid> EnsureLocationAsync(
        ShopifySyncConnection connection,
        ShopifyLocation location,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(location);

        // A mapping an Owner made to an existing local location (for example the workshop) is honored.
        Guid? mapped = await _dbContext.EntityMappings
            .AsNoTracking()
            .Where(mapping => mapping.Platform == connection.Platform
                && mapping.Account == connection.Account
                && mapping.ExternalId == location.Id)
            .Select(mapping => (Guid?)mapping.InternalId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (mapped is not null)
        {
            return mapped.Value;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Guid locationId = _identifierGenerator.NewId();
        string name = location.Name.Length > MaxLocationNameLength ? location.Name[..MaxLocationNameLength] : location.Name;
        string code = LocationCodePrefix + locationId.ToString("N", CultureInfo.InvariantCulture);
        _dbContext.Locations.Add(new Location
        {
            Id = locationId,
            LocationCode = code[..Math.Min(code.Length, MaxLocationCodeLength)],
            Name = name,
            Type = LocationType.Shopify,
            ActiveFlag = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        _dbContext.EntityMappings.Add(new EntityMapping
        {
            Id = _identifierGenerator.NewId(),
            ConnectionId = connection.Id,
            Platform = connection.Platform,
            Account = connection.Account,
            ExternalId = location.Id,
            OwnerType = LocationOwnerType,
            InternalId = locationId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return locationId;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<(Guid VariantId, Guid LocationId), int>> GetQuantitiesAsync(
        IReadOnlyCollection<Guid> variantIds,
        IReadOnlyCollection<Guid> locationIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        ArgumentNullException.ThrowIfNull(locationIds);

        var quantities = new Dictionary<(Guid VariantId, Guid LocationId), int>();
        Guid[] locations = locationIds.ToArray();
        foreach (Guid[] batch in variantIds.Chunk(LookupBatchSize))
        {
            var balances = await _dbContext.InventoryBalances
                .AsNoTracking()
                .Where(balance => batch.Contains(balance.VariantId) && locations.Contains(balance.LocationId))
                .Select(balance => new { balance.VariantId, balance.LocationId, balance.Quantity })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            foreach (var balance in balances)
            {
                quantities[(balance.VariantId, balance.LocationId)] = balance.Quantity;
            }
        }

        return quantities;
    }

    /// <inheritdoc />
    public async Task ReplaceInventorySnapshotAsync(
        Guid connectionId,
        IReadOnlyList<InventorySnapshotRow> rows,
        DateTimeOffset syncedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<ShopifyInventorySnapshot> existing = await _dbContext.ShopifyInventorySnapshots
            .Where(row => row.ConnectionId == connectionId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Update rows in place, add new ones and drop the rest, so the unique key is never held twice within one save.
        Dictionary<(string Item, string Location), ShopifyInventorySnapshot> byKey =
            existing.ToDictionary(row => (row.ShopifyInventoryItemId, row.ShopifyLocationId));
        HashSet<(string Item, string Location)> kept = [];
        foreach (InventorySnapshotRow row in rows)
        {
            (string Item, string Location) key = (row.ShopifyInventoryItemId, row.ShopifyLocationId);
            if (!kept.Add(key))
            {
                continue;
            }

            string name = row.LocationName.Length > MaxLocationNameLength ? row.LocationName[..MaxLocationNameLength] : row.LocationName;
            if (byKey.TryGetValue(key, out ShopifyInventorySnapshot? current))
            {
                current.LocationName = name;
                current.Available = row.Available;
                current.Committed = row.Committed;
                current.OnHand = row.OnHand;
                current.SyncedAtUtc = syncedAtUtc;
                current.UpdatedAtUtc = syncedAtUtc;
                continue;
            }

            _dbContext.ShopifyInventorySnapshots.Add(new ShopifyInventorySnapshot
            {
                Id = _identifierGenerator.NewId(),
                ConnectionId = connectionId,
                ShopifyInventoryItemId = row.ShopifyInventoryItemId,
                ShopifyLocationId = row.ShopifyLocationId,
                LocationName = name,
                Available = row.Available,
                Committed = row.Committed,
                OnHand = row.OnHand,
                SyncedAtUtc = syncedAtUtc,
                CreatedAtUtc = syncedAtUtc,
                UpdatedAtUtc = syncedAtUtc,
            });
        }

        _dbContext.ShopifyInventorySnapshots.RemoveRange(existing.Where(row => !kept.Contains((row.ShopifyInventoryItemId, row.ShopifyLocationId))));
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UpsertInventorySnapshotAsync(
        Guid connectionId,
        InventorySnapshotRow row,
        DateTimeOffset syncedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ShopifyInventorySnapshot? existing = await _dbContext.ShopifyInventorySnapshots
            .SingleOrDefaultAsync(snapshot =>
                snapshot.ConnectionId == connectionId
                && snapshot.ShopifyInventoryItemId == row.ShopifyInventoryItemId
                && snapshot.ShopifyLocationId == row.ShopifyLocationId,
                cancellationToken)
            .ConfigureAwait(false);

        string name = row.LocationName.Length > MaxLocationNameLength ? row.LocationName[..MaxLocationNameLength] : row.LocationName;
        if (existing is null)
        {
            _dbContext.ShopifyInventorySnapshots.Add(new ShopifyInventorySnapshot
            {
                Id = _identifierGenerator.NewId(),
                ConnectionId = connectionId,
                ShopifyInventoryItemId = row.ShopifyInventoryItemId,
                ShopifyLocationId = row.ShopifyLocationId,
                LocationName = name,
                Available = row.Available,
                Committed = row.Committed,
                OnHand = row.OnHand,
                SyncedAtUtc = syncedAtUtc,
                CreatedAtUtc = syncedAtUtc,
                UpdatedAtUtc = syncedAtUtc,
            });
        }
        else
        {
            existing.LocationName = name;
            existing.Available = row.Available;
            existing.Committed = row.Committed;
            existing.OnHand = row.OnHand;
            existing.SyncedAtUtc = syncedAtUtc;
            existing.UpdatedAtUtc = syncedAtUtc;
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string?> LinkWorkshopShopifyLocationAsync(
        ShopifySyncConnection connection,
        ShopifyLocation location,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(location);
        Guid? workshopId = await PenguinPlank.Infrastructure.Markets.WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        if (workshopId is not Guid workshop)
        {
            return null;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        EntityMapping? existing = await _dbContext.EntityMappings
            .Where(mapping => mapping.ConnectionId == connection.Id && mapping.OwnerType == LocationOwnerType && mapping.ExternalId == location.Id)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            _dbContext.EntityMappings.Add(new EntityMapping
            {
                Id = _identifierGenerator.NewId(),
                ConnectionId = connection.Id,
                Platform = connection.Platform,
                Account = connection.Account,
                ExternalId = location.Id,
                OwnerType = LocationOwnerType,
                InternalId = workshop,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }
        else
        {
            existing.InternalId = workshop;
            existing.UpdatedAtUtc = now;
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return location.Id;
    }

    /// <inheritdoc />
    public async Task<string?> GetWorkshopShopifyLocationIdAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        Guid? workshopId = await PenguinPlank.Infrastructure.Markets.WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        if (workshopId is not Guid workshop)
        {
            return null;
        }

        return await _dbContext.EntityMappings
            .AsNoTracking()
            .Where(mapping => mapping.ConnectionId == connectionId && mapping.OwnerType == LocationOwnerType && mapping.InternalId == workshop)
            .OrderBy(mapping => mapping.CreatedAtUtc)
            .Select(mapping => mapping.ExternalId)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
