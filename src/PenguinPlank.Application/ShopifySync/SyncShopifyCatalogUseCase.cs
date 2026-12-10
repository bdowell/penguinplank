using System.Globalization;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;

namespace PenguinPlank.Application.ShopifySync;

/// <summary>
/// A manual, read-only sync from Shopify. Catalog changes go through the existing import flow as a preview the Owner
/// reviews and applies. Shopify variant and inventory item ids are stored so a repeat sync updates the same records,
/// and the available quantity at each Shopify location is written to local stock, because Shopify is the source of
/// truth for stock. Event allocations are local and are never touched.
/// </summary>
/// <remarks>
/// Nothing is written to Shopify. Stock is only synced for variants already in the catalog: a variant created by the
/// returned preview is linked and stocked by the next sync, after the preview is applied.
/// </remarks>
public sealed class SyncShopifyCatalogUseCase
{
    /// <summary>The sync run resource name.</summary>
    public const string ResourceName = "ShopifyCatalog";

    /// <summary>The platform a connection must have.</summary>
    public const string ShopifyPlatform = CreateImportPreviewUseCase.ShopifyPlatform;

    private const string DefaultUnitOfMeasure = "each";
    private const string StockReason = "Shopify sync";

    private readonly IShopifySyncStore _store;
    private readonly IShopifyAdminClient _client;
    private readonly ICredentialStore _credentialStore;
    private readonly IImportPreviewCreator _previewCreator;
    private readonly IStockCommandService _stockService;
    private readonly ISyncHistoryStore _historyStore;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">Reads and writes the sync's local records.</param>
    /// <param name="client">Reads from Shopify.</param>
    /// <param name="credentialStore">Decides whether the connection's credential is usable.</param>
    /// <param name="previewCreator">Creates the import preview.</param>
    /// <param name="stockService">Writes stock movements.</param>
    /// <param name="historyStore">Records the sync run and its exceptions.</param>
    /// <param name="identifierGenerator">Generates run identifiers.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public SyncShopifyCatalogUseCase(
        IShopifySyncStore store,
        IShopifyAdminClient client,
        ICredentialStore credentialStore,
        IImportPreviewCreator previewCreator,
        IStockCommandService stockService,
        ISyncHistoryStore historyStore,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(credentialStore);
        ArgumentNullException.ThrowIfNull(previewCreator);
        ArgumentNullException.ThrowIfNull(stockService);
        ArgumentNullException.ThrowIfNull(historyStore);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _client = client;
        _credentialStore = credentialStore;
        _previewCreator = previewCreator;
        _stockService = stockService;
        _historyStore = historyStore;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Runs one sync.</summary>
    /// <param name="request">The sync request.</param>
    /// <param name="actor">The authenticated Owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The sync result, or a failure: <see cref="ErrorCode.Forbidden"/> (not an Owner), <see cref="ErrorCode.NotFound"/>
    /// (unknown connection), <see cref="ErrorCode.Validation"/> (not a Shopify connection, no usable credential, or a
    /// sync already running), <see cref="ErrorCode.ShopifySyncFailed"/> (the Shopify read failed), or the import flow's
    /// failure when the catalog preview cannot be created.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<ShopifySyncResult>> ExecuteAsync(
        SyncShopifyCatalogRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<ShopifySyncResult>(ErrorCode.Forbidden, "Only an Owner can sync from Shopify.");
        }

        ShopifySyncConnection? connection = await _store
            .GetConnectionAsync(request.ConnectionId, cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
        {
            return Result.Failure<ShopifySyncResult>(ErrorCode.NotFound, "The Shopify connection was not found.");
        }

        if (!string.Equals(connection.Platform, ShopifyPlatform, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure<ShopifySyncResult>(ErrorCode.Validation, "The connection must be a Shopify connection.");
        }

        Result<string> credential = await ResolveCredentialAsync(connection.Id, cancellationToken).ConfigureAwait(false);
        if (credential.IsFailure)
        {
            return Result.Failure<ShopifySyncResult>(credential.Error);
        }

        // Concurrent syncs would each compute stock deltas from the same balances and double-apply them.
        if (!ShopifySyncGate.TryEnter(connection.Id))
        {
            return Result.Failure<ShopifySyncResult>(ErrorCode.Validation, "A Shopify sync is already running for this connection.");
        }

        try
        {
            return await RunAsync(request, actor, connection, credential.Value, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ShopifySyncGate.Exit(connection.Id);
        }
    }

    private async Task<Result<string>> ResolveCredentialAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        Result<CredentialResolution> resolved = await _credentialStore
            .ResolveAsync(connectionId, cancellationToken)
            .ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result.Failure<string>(resolved.Error);
        }

        return resolved.Value is { Decision: CredentialUseDecision.Usable, Reference: not null } usable
            ? Result.Success(usable.Reference.Value)
            : Result.Failure<string>(ErrorCode.Validation, "The Shopify connection has no usable credential.");
    }

    private async Task<Result<ShopifySyncResult>> RunAsync(
        SyncShopifyCatalogRequest request,
        ActorContext actor,
        ShopifySyncConnection connection,
        string credentialReference,
        CancellationToken cancellationToken)
    {
        Guid runId = _identifierGenerator.NewId();
        await _historyStore
            .BeginRunAsync(new NewSyncRun(runId, connection.Id, ResourceName, _timeProvider.GetUtcNow()), cancellationToken)
            .ConfigureAwait(false);

        Result<ShopifyCatalogSnapshot> fetched = await _client
            .FetchCatalogAsync(new ShopifyStore(connection.Account, connection.ApiVersion, credentialReference), cancellationToken)
            .ConfigureAwait(false);
        if (fetched.IsFailure)
        {
            await FailRunAsync(runId, "Shopify fetch", fetched.Error.Message, cancellationToken).ConfigureAwait(false);
            return Result.Failure<ShopifySyncResult>(fetched.Error);
        }

        ShopifyCatalogSnapshot snapshot = fetched.Value;
        var previewRequest = new CreateImportPreviewRequest(
            connection.Id,
            string.IsNullOrWhiteSpace(request.UnitOfMeasure) ? DefaultUnitOfMeasure : request.UnitOfMeasure,
            IncludeArchived: false,
            FileName: "shopify-sync.csv",
            ShopifyCatalogCsvBuilder.Build(snapshot.Products),
            "shopify-sync-" + runId.ToString("N", CultureInfo.InvariantCulture));
        Result<Guid> preview = await _previewCreator.CreateAsync(previewRequest, actor, cancellationToken).ConfigureAwait(false);
        if (preview.IsFailure)
        {
            await FailRunAsync(runId, "Catalog preview", preview.Error.Message, cancellationToken).ConfigureAwait(false);
            return Result.Failure<ShopifySyncResult>(preview.Error);
        }

        StockSyncOutcome stock = await SyncLinksAndStockAsync(runId, actor, connection, snapshot, cancellationToken).ConfigureAwait(false);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        await _historyStore
            .CompleteRunAsync(
                new SyncRunCompletion(
                    runId,
                    stock.LinksChanged + stock.StockLevelsUpdated,
                    stock.Failed,
                    now,
                    stock.Failed == 0 ? now : null),
                cancellationToken)
            .ConfigureAwait(false);

        SyncHistorySummary? summary = await _historyStore.GetSummaryAsync(connection.Id, cancellationToken).ConfigureAwait(false);
        return Result.Success(new ShopifySyncResult(
            preview.Value,
            snapshot.Products.Count,
            stock.VariantsFetched,
            stock.LinksChanged,
            stock.StockLevelsUpdated,
            stock.AwaitingImport,
            stock.SerializedSkipped,
            stock.Failed,
            summary?.LastSuccessAtUtc));
    }

    private async Task<StockSyncOutcome> SyncLinksAndStockAsync(
        Guid runId,
        ActorContext actor,
        ShopifySyncConnection connection,
        ShopifyCatalogSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var lookups = new List<ShopifyVariantLookup>();
        var inventoryItemByVariant = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ShopifyProduct product in snapshot.Products)
        {
            foreach (ShopifyVariant variant in product.Variants)
            {
                lookups.Add(new ShopifyVariantLookup(variant.Id, ShopifyCatalogCsvBuilder.VariantKey(product, variant)));
                if (!string.IsNullOrWhiteSpace(variant.InventoryItemId))
                {
                    inventoryItemByVariant[variant.Id] = variant.InventoryItemId;
                }
            }
        }

        IReadOnlyList<ResolvedShopifyVariant> resolved = await _store
            .ResolveVariantsAsync(connection, lookups, cancellationToken)
            .ConfigureAwait(false);

        int linksChanged = await _store
            .UpsertLinksAsync(
                connection.Id,
                resolved
                    .Where(entry => inventoryItemByVariant.ContainsKey(entry.ShopifyVariantId))
                    .Select(entry => new ShopifyVariantLinkRequest(entry.VariantId, entry.ShopifyVariantId, inventoryItemByVariant[entry.ShopifyVariantId]))
                    .ToList(),
                cancellationToken)
            .ConfigureAwait(false);

        var quantityVariants = resolved
            .Where(entry => entry.TrackingMode == TrackingMode.Quantity && inventoryItemByVariant.ContainsKey(entry.ShopifyVariantId))
            .ToList();
        var variantByItem = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (ResolvedShopifyVariant entry in quantityVariants)
        {
            variantByItem[inventoryItemByVariant[entry.ShopifyVariantId]] = entry.VariantId;
        }

        var outcome = new StockSyncOutcome
        {
            VariantsFetched = lookups.Count,
            LinksChanged = linksChanged,
            AwaitingImport = lookups.Count - resolved.Count,
            SerializedSkipped = resolved.Count(entry => entry.TrackingMode == TrackingMode.Serialized),
        };

        // Keep what Shopify reported, exactly and dated, for order planning. Only items a sync has linked are kept.
        var linkedItems = inventoryItemByVariant.Where(pair => resolved.Any(entry => entry.ShopifyVariantId == pair.Key)).Select(pair => pair.Value).ToHashSet(StringComparer.Ordinal);
        var snapshotLocationNames = snapshot.Locations.ToDictionary(location => location.Id, location => location.Name, StringComparer.Ordinal);
        await _store
            .ReplaceInventorySnapshotAsync(
                connection.Id,
                [
                    .. snapshot.Levels
                        .Where(level => linkedItems.Contains(level.InventoryItemId))
                        .Select(level => new InventorySnapshotRow(level.InventoryItemId, level.LocationId, snapshotLocationNames.GetValueOrDefault(level.LocationId) ?? level.LocationId, level.Available, level.Committed, level.OnHand)),
                ],
                _timeProvider.GetUtcNow(),
                cancellationToken)
            .ConfigureAwait(false);
        Dictionary<(Guid VariantId, Guid LocationId), int> desired =
            await BuildDesiredQuantitiesAsync(connection, snapshot, variantByItem, cancellationToken).ConfigureAwait(false);
        var locationIds = desired.Keys.Select(key => key.LocationId).Distinct().ToList();
        IReadOnlyDictionary<(Guid VariantId, Guid LocationId), int> current = await _store
            .GetQuantitiesAsync(variantByItem.Values.ToList(), locationIds, cancellationToken)
            .ConfigureAwait(false);

        // A balance Shopify no longer reports at a Shopify location is stock Shopify no longer has.
        foreach ((Guid VariantId, Guid LocationId) key in current.Keys)
        {
            desired.TryAdd(key, 0);
        }

        foreach ((Guid VariantId, Guid LocationId) key in desired.Keys.Order())
        {
            int delta = desired[key] - current.GetValueOrDefault(key);
            if (delta == 0)
            {
                continue;
            }

            Result<Guid> corrected = await _stockService
                .RecordCorrectionAsync(
                    new CorrectionRequest { LocationId = key.LocationId, VariantId = key.VariantId, SignedQuantity = delta, Reason = StockReason },
                    actor,
                    cancellationToken)
                .ConfigureAwait(false);
            if (corrected.IsSuccess)
            {
                outcome.StockLevelsUpdated++;
                continue;
            }

            outcome.Failed++;
            await QueueExceptionAsync(runId, "Stock " + key.VariantId.ToString("D", CultureInfo.InvariantCulture), corrected.Error.Message, cancellationToken)
                .ConfigureAwait(false);
        }

        return outcome;
    }

    private async Task<Dictionary<(Guid VariantId, Guid LocationId), int>> BuildDesiredQuantitiesAsync(
        ShopifySyncConnection connection,
        ShopifyCatalogSnapshot snapshot,
        Dictionary<string, Guid> variantByItem,
        CancellationToken cancellationToken)
    {
        var locationNames = snapshot.Locations.ToDictionary(location => location.Id, StringComparer.Ordinal);
        var localLocations = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var desired = new Dictionary<(Guid VariantId, Guid LocationId), int>();

        // Only the workshop's Shopify location holds real stock; other Shopify locations (for example a local-delivery
        // location) stay in the snapshot for planning warnings but never become local stock. The business stocks one
        // place, so when the store has a single Shopify location and none is linked yet, it becomes the workshop's.
        string? workshop = await _store.GetWorkshopShopifyLocationIdAsync(connection.Id, cancellationToken).ConfigureAwait(false);
        if (workshop is null && snapshot.Locations.Count == 1)
        {
            workshop = await _store.LinkWorkshopShopifyLocationAsync(connection, snapshot.Locations[0], cancellationToken).ConfigureAwait(false);
        }

        foreach (ShopifyInventoryLevel level in snapshot.Levels)
        {
            if (!variantByItem.TryGetValue(level.InventoryItemId, out Guid variantId))
            {
                continue;
            }

            if (workshop is not null && !string.Equals(level.LocationId, workshop, StringComparison.Ordinal))
            {
                continue;
            }

            if (!localLocations.TryGetValue(level.LocationId, out Guid locationId))
            {
                ShopifyLocation location = locationNames.GetValueOrDefault(level.LocationId) ?? new ShopifyLocation(level.LocationId, level.LocationId);
                locationId = await _store.EnsureLocationAsync(connection, location, cancellationToken).ConfigureAwait(false);
                localLocations[level.LocationId] = locationId;
            }

            desired[(variantId, locationId)] = Math.Max(0, level.Available);
        }

        return desired;
    }

    private async Task FailRunAsync(Guid runId, string resource, string error, CancellationToken cancellationToken)
    {
        await QueueExceptionAsync(runId, resource, error, cancellationToken).ConfigureAwait(false);
        await _historyStore
            .CompleteRunAsync(new SyncRunCompletion(runId, 0, 1, _timeProvider.GetUtcNow(), null), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task QueueExceptionAsync(Guid runId, string resource, string error, CancellationToken cancellationToken)
    {
        await _historyStore
            .QueueExceptionAsync(
                new SyncExceptionDraft(
                    _identifierGenerator.NewId(),
                    runId,
                    resource,
                    SyncErrorRedactor.Redact(error),
                    _timeProvider.GetUtcNow()),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed class StockSyncOutcome
    {
        public int VariantsFetched { get; init; }

        public int LinksChanged { get; init; }

        public int AwaitingImport { get; init; }

        public int SerializedSkipped { get; init; }

        public int StockLevelsUpdated { get; set; }

        public int Failed { get; set; }
    }
}
