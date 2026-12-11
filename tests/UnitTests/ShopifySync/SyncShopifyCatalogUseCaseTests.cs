using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;

namespace UnitTests.ShopifySync;

/// <summary>The manual Shopify sync: links, stock, and the last-successful-sync timestamp, with every dependency faked.</summary>
public class SyncShopifyCatalogUseCaseTests
{
    private static readonly Guid s_connectionId = Guid.NewGuid();
    private static readonly Guid s_variantId = Guid.NewGuid();
    private static readonly Guid s_locationId = Guid.NewGuid();

    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);

    [Fact]
    public async Task Execute_NonOwner_IsForbiddenAndReadsNothingAsync()
    {
        Harness harness = new();

        Result<ShopifySyncResult> result = await harness.UseCase.ExecuteAsync(
            new SyncShopifyCatalogRequest(s_connectionId, null),
            new ActorContext(Guid.NewGuid(), Role.Staff),
            CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, harness.Client.Fetches);
    }

    [Fact]
    public async Task Execute_RepeatSync_LinksOnceAndDoesNotReapplyStockAsync()
    {
        Harness harness = new();

        Result<ShopifySyncResult> first = await harness.Run();
        Result<ShopifySyncResult> second = await harness.Run();

        Assert.True(first.IsSuccess);
        Assert.Equal(1, first.Value.StockLevelsUpdated);
        Assert.Equal(1, first.Value.VariantsAwaitingImport);
        Assert.Equal(5, harness.Store.Quantities[(s_variantId, s_locationId)]);
        Assert.Single(harness.Store.Links);
        Assert.Equal(0, second.Value.StockLevelsUpdated);
        Assert.Single(harness.Stock.Corrections);
        Assert.Equal("Shopify sync", harness.Stock.Corrections[0].Reason);
        Assert.NotNull(second.Value.LastSuccessfulSyncUtc);
    }

    [Fact]
    public async Task Execute_ItemGoneFromShopify_ZeroesLocalBalanceAsync()
    {
        Harness harness = new();
        await harness.Run();
        harness.Client.Snapshot = harness.Client.Snapshot with { Levels = [] };

        await harness.Run();

        Assert.Equal(0, harness.Store.Quantities[(s_variantId, s_locationId)]);
    }

    [Fact]
    public async Task Execute_StockWriteFails_DoesNotAdvanceLastSuccessAsync()
    {
        Harness harness = new();
        harness.Stock.Fail = true;

        Result<ShopifySyncResult> result = await harness.Run();

        Assert.Equal(1, result.Value.FailedCount);
        Assert.Null(result.Value.LastSuccessfulSyncUtc);
    }

    [Fact]
    public async Task Execute_ShopifyFails_FailsRunWithoutLastSuccessAsync()
    {
        Harness harness = new();
        harness.Client.Failure = true;

        Result<ShopifySyncResult> result = await harness.Run();

        Assert.Equal(ErrorCode.ShopifySyncFailed, result.Error.Code);
        Assert.Empty(harness.Previews.Requests);
        Assert.Null(harness.History.LastSuccess);
    }

    [Fact]
    public async Task Execute_StoresShopifysOwnCountsForLinkedItemsOnlyAsync()
    {
        Harness harness = new();

        await harness.Run();

        InventorySnapshotRow row = Assert.Single(harness.Store.Snapshot);
        Assert.Equal(new InventorySnapshotRow("gid://i/1", "gid://l/1", "Warehouse", 5), row);
        Assert.NotNull(harness.Store.SnapshotAtUtc);
    }

    [Fact]
    public async Task Execute_ShopifyReportsZero_StoresAVerifiedZeroRowAsync()
    {
        Harness harness = new();
        harness.Client.Snapshot = harness.Client.Snapshot with { Levels = [new ShopifyInventoryLevel("gid://i/1", "gid://l/1", 0)] };

        await harness.Run();

        Assert.Equal(0, Assert.Single(harness.Store.Snapshot).Available);
    }

    [Fact]
    public async Task Execute_ShopifyFails_LeavesThePreviousCountsAloneAsync()
    {
        Harness harness = new();
        await harness.Run();
        DateTimeOffset? before = harness.Store.SnapshotAtUtc;
        harness.Client.Failure = true;

        await harness.Run();

        Assert.Equal(before, harness.Store.SnapshotAtUtc);
        Assert.Single(harness.Store.Snapshot);
    }
    [Fact]
    public async Task UpdateInventory_Confirmed_ReconcilesOnlyTheAffectedLocalBalanceAsync()
    {
        var store = new FakeStore();
        store.Quantities[(s_variantId, s_locationId)] = 2;
        var stock = new FakeStock { Store = store };
        var writer = new FakeInventoryWriter();
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, store, stock, new FakeIds(), TimeProvider.System);

        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 5, 8, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        Assert.Equal(8, store.Quantities[(s_variantId, s_locationId)]);
        Assert.Equal(6, Assert.Single(stock.Corrections).SignedQuantity);
        Assert.Equal(8, Assert.Single(store.Snapshot).Available);
        Assert.Equal(1, writer.Writes);
    }

    [Fact]
    public async Task UpdateInventory_AtANonWorkshopLocation_RefreshesTheSnapshotButNotLocalStockAsync()
    {
        var store = new FakeStore { WorkshopLocation = "gid://l/workshop" };
        store.Quantities[(s_variantId, s_locationId)] = 2;
        var stock = new FakeStock { Store = store };
        var writer = new FakeInventoryWriter();
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, store, stock, new FakeIds(), TimeProvider.System);

        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 5, 8, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        Assert.Empty(stock.Corrections);
        Assert.Empty(store.EnsuredLocations);
        Assert.Equal(2, store.Quantities[(s_variantId, s_locationId)]);
        Assert.Equal(8, Assert.Single(store.Snapshot).Available);
    }

    [Fact]
    public async Task Execute_WorkshopChosen_IgnoresStockAtOtherShopifyLocationsButKeepsThemInTheSnapshotAsync()
    {
        Harness harness = new();
        harness.Store.WorkshopLocation = "gid://l/1";
        harness.Client.Snapshot = harness.Client.Snapshot with
        {
            Locations = [new ShopifyLocation("gid://l/1", "Workshop"), new ShopifyLocation("gid://l/2", "Local delivery")],
            Levels = [new ShopifyInventoryLevel("gid://i/1", "gid://l/1", 5), new ShopifyInventoryLevel("gid://i/1", "gid://l/2", 3)],
        };

        await harness.Run();

        Assert.Equal(["gid://l/1"], harness.Store.EnsuredLocations.Distinct());
        Assert.Equal(5, harness.Store.Quantities[(s_variantId, s_locationId)]);
        Assert.Equal(["gid://l/1", "gid://l/2"], harness.Store.Snapshot.Select(row => row.ShopifyLocationId).Order());
    }

    [Fact]
    public async Task Execute_NoWorkshopChosen_StocksEveryShopifyLocationAsBeforeAsync()
    {
        Harness harness = new();
        harness.Client.Snapshot = harness.Client.Snapshot with
        {
            Locations = [new ShopifyLocation("gid://l/1", "Workshop"), new ShopifyLocation("gid://l/2", "Local delivery")],
            Levels = [new ShopifyInventoryLevel("gid://i/1", "gid://l/1", 5), new ShopifyInventoryLevel("gid://i/1", "gid://l/2", 3)],
        };

        await harness.Run();

        Assert.Contains("gid://l/2", harness.Store.EnsuredLocations);
        Assert.Empty(harness.Store.LinkedWorkshopLocations);
    }

    [Fact]
    public async Task Execute_SingleShopifyLocationAndNoneLinked_LinksItToTheWorkshopAsync()
    {
        Harness harness = new();

        await harness.Run();

        Assert.Equal(["gid://l/1"], harness.Store.LinkedWorkshopLocations);
        Assert.Equal(5, harness.Store.Quantities[(s_variantId, s_locationId)]);
    }

    [Fact]
    public async Task Execute_WorkshopAlreadyLinked_DoesNotLinkAgainAsync()
    {
        Harness harness = new();
        harness.Store.WorkshopLocation = "gid://l/1";

        await harness.Run();

        Assert.Empty(harness.Store.LinkedWorkshopLocations);
    }

    [Fact]
    public async Task UpdateInventory_Confirmed_PassesGeneratedIdentifierAsIdempotencyKeyAsync()
    {
        var known = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var store = new FakeStore();
        store.Quantities[(s_variantId, s_locationId)] = 2;
        var writer = new FakeInventoryWriter();
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, store, new FakeStock { Store = store }, new FixedIds(known), TimeProvider.System);
        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 5, 8, s_owner, CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Equal(known.ToString("D"), writer.LastIdempotencyKey);
    }
    [Fact]
    public async Task UpdateInventory_StaleQuantity_DoesNotWriteAsync()
    {
        var store = new FakeStore();
        var writer = new FakeInventoryWriter();
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, store, new FakeStock(), new FakeIds(), TimeProvider.System);

        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 4, 8, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Equal(0, writer.Writes);
    }

    [Fact]
    public async Task UpdateInventory_ShopifyRejectsStaleWrite_LeavesLocalStockUnchangedAsync()
    {
        var store = new FakeStore();
        store.Quantities[(s_variantId, s_locationId)] = 2;
        var stock = new FakeStock { Store = store };
        var writer = new FakeInventoryWriter { RejectWrite = true };
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, store, stock, new FakeIds(), TimeProvider.System);

        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 5, 8, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(stock.Corrections);
        Assert.Equal(2, store.Quantities[(s_variantId, s_locationId)]);
    }

    [Fact]
    public async Task UpdateInventory_LocalCorrectionFails_ReportsConfirmedShopifyButUnrefreshedAsync()
    {
        var writer = new FakeInventoryWriter();
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, new FakeStore(), new FakeStock { Fail = true }, new FakeIds(), TimeProvider.System);

        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 5, 8, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        Assert.Equal(1, writer.Writes);
    }

    [Fact]
    public async Task UpdateInventory_ShopifyRecheckFails_LeavesLocalStockUnchangedAsync()
    {
        var store = new FakeStore();
        store.Quantities[(s_variantId, s_locationId)] = 2;
        var writer = new FakeInventoryWriter { FailReadAfterWrite = true };
        var stock = new FakeStock { Store = store };
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, store, stock, new FakeIds(), TimeProvider.System);

        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 5, 8, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        Assert.Equal(2, store.Quantities[(s_variantId, s_locationId)]);
        Assert.Empty(stock.Corrections);
    }

    [Fact]
    public async Task UpdateInventory_Staff_IsForbiddenAsync()
    {
        var writer = new FakeInventoryWriter();
        var useCase = new UpdateShopifyInventoryUseCase(new FakeTarget(), writer, new FakeStore(), new FakeStock(), new FakeIds(), TimeProvider.System);

        Result<bool> result = await useCase.ExecuteAsync(s_connectionId, s_variantId, "location", 5, 8,
            new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, writer.Writes);
    }

    private sealed class FakeTarget : IShopifyInventoryTargetStore
    {
        public Task<Result<ShopifyInventoryTarget>> ResolveAsync(Guid connectionId, Guid variantId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ShopifyInventoryTarget(
                new ShopifySyncConnection(connectionId, "Shopify", "demo", "2026-04"),
                new ShopifyStore("demo", "2026-04", "main"), "item")));
    }

    private sealed class FakeInventoryWriter : IShopifyInventoryWriter
    {
        private int _quantity = 5;
        public int Writes { get; private set; }
        public bool FailReadAfterWrite { get; init; }
        public bool RejectWrite { get; init; }
        public string? LastIdempotencyKey { get; private set; }

        public Task<Result<IReadOnlyList<ShopifyInventoryAtLocation>>> ReadAvailableAsync(
            ShopifyStore store, string inventoryItemId, CancellationToken cancellationToken) =>
            Task.FromResult(FailReadAfterWrite && Writes > 0
                ? Result.Failure<IReadOnlyList<ShopifyInventoryAtLocation>>(ErrorCode.ShopifySyncFailed, "Unavailable")
                : Result.Success<IReadOnlyList<ShopifyInventoryAtLocation>>([new("location", "Warehouse", _quantity)]));

        public Task<Result> SetAvailableAsync(
            ShopifyStore store, string inventoryItemId, string locationId, int expected, int quantity,
            string idempotencyKey, CancellationToken cancellationToken)
        {
            Writes++;
            LastIdempotencyKey = idempotencyKey;
            if (RejectWrite)
            {
                return Task.FromResult(Result.Failure(ErrorCode.StaleVersion, "stale"));
            }

            _quantity = quantity;
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class Harness
    {
        public Harness()
        {
            UseCase = new SyncShopifyCatalogUseCase(Store, Client, new FakeCredentials(), Previews, Stock, History, new FakeIds(), TimeProvider.System);
        }

        public FakeStore Store { get; } = new();

        public FakeClient Client { get; } = new();

        public FakePreviews Previews { get; } = new();

        public FakeStock Stock { get; } = new() { };

        public FakeHistory History { get; } = new();

        public SyncShopifyCatalogUseCase UseCase { get; }

        public Task<Result<ShopifySyncResult>> Run()
        {
            Stock.Store = Store;
            return UseCase.ExecuteAsync(new SyncShopifyCatalogRequest(s_connectionId, null), s_owner, CancellationToken.None);
        }
    }

    private sealed class FakeIds : IIdentifierGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    private sealed class FixedIds(Guid id) : IIdentifierGenerator
    {
        public Guid NewId() => id;
    }
    private sealed class FakeClient : IShopifyAdminClient
    {
        public int Fetches { get; private set; }

        public bool Failure { get; set; }

        // One imported variant with 5 available, plus one variant that is not imported yet.
        public ShopifyCatalogSnapshot Snapshot { get; set; } = new(
            [
                new ShopifyProduct("p1", "shirt", "Shirt", null, null, "ACTIVE", ["Size"],
                [
                    new ShopifyVariant("gid://v/1", "S1", null, null, ["M"], "gid://i/1"),
                    new ShopifyVariant("gid://v/2", "S2", null, null, ["L"], "gid://i/2"),
                ]),
            ],
            [new ShopifyLocation("gid://l/1", "Warehouse")],
            [new ShopifyInventoryLevel("gid://i/1", "gid://l/1", 5), new ShopifyInventoryLevel("gid://i/2", "gid://l/1", 9)]);

        public Task<Result<ShopifyCatalogSnapshot>> FetchCatalogAsync(ShopifyStore store, CancellationToken cancellationToken)
        {
            Fetches++;
            return Task.FromResult(Failure
                ? Result.Failure<ShopifyCatalogSnapshot>(ErrorCode.ShopifySyncFailed, "Shopify could not be reached.")
                : Result.Success(Snapshot));
        }
    }

    private sealed class FakeStore : IShopifySyncStore
    {
        public Dictionary<(Guid, Guid), int> Quantities { get; } = [];

        public HashSet<string> Links { get; } = [];

        public List<InventorySnapshotRow> Snapshot { get; } = [];

        public DateTimeOffset? SnapshotAtUtc { get; private set; }

        public Task ReplaceInventorySnapshotAsync(Guid connectionId, IReadOnlyList<InventorySnapshotRow> rows, DateTimeOffset syncedAtUtc, CancellationToken cancellationToken)
        {
            Snapshot.Clear();
            Snapshot.AddRange(rows);
            SnapshotAtUtc = syncedAtUtc;
            return Task.CompletedTask;
        }

        public Task UpsertInventorySnapshotAsync(Guid connectionId, InventorySnapshotRow row, DateTimeOffset syncedAtUtc, CancellationToken cancellationToken)
        {
            Snapshot.RemoveAll(existing => existing.ShopifyInventoryItemId == row.ShopifyInventoryItemId && existing.ShopifyLocationId == row.ShopifyLocationId);
            Snapshot.Add(row);
            SnapshotAtUtc = syncedAtUtc;
            return Task.CompletedTask;
        }

        public Task<ShopifySyncConnection?> GetConnectionAsync(Guid connectionId, CancellationToken cancellationToken) =>
            Task.FromResult<ShopifySyncConnection?>(new ShopifySyncConnection(connectionId, "Shopify", "demo", "2025-01"));

        // Only the first Shopify variant exists in the local catalog.
        public Task<IReadOnlyList<ResolvedShopifyVariant>> ResolveVariantsAsync(
            ShopifySyncConnection connection,
            IReadOnlyList<ShopifyVariantLookup> lookups,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ResolvedShopifyVariant>>([new ResolvedShopifyVariant("gid://v/1", s_variantId, TrackingMode.Quantity)]);

        public Task<int> UpsertLinksAsync(Guid connectionId, IReadOnlyList<ShopifyVariantLinkRequest> links, CancellationToken cancellationToken) =>
            Task.FromResult(links.Count(link => Links.Add(link.ShopifyVariantId)));

        // The Shopify location chosen as the workshop, or null when none is chosen.
        public string? WorkshopLocation { get; set; }

        // Every Shopify location the code asked to turn into a local location.
        public List<string> EnsuredLocations { get; } = [];

        public Task<string?> GetWorkshopShopifyLocationIdAsync(Guid connectionId, CancellationToken cancellationToken) =>
            Task.FromResult(WorkshopLocation);

        public List<string> LinkedWorkshopLocations { get; } = [];

        public Task<string?> LinkWorkshopShopifyLocationAsync(ShopifySyncConnection connection, ShopifyLocation location, CancellationToken cancellationToken)
        {
            LinkedWorkshopLocations.Add(location.Id);
            WorkshopLocation = location.Id;
            return Task.FromResult<string?>(location.Id);
        }

        public Task<Guid> EnsureLocationAsync(ShopifySyncConnection connection, ShopifyLocation location, CancellationToken cancellationToken)
        {
            EnsuredLocations.Add(location.Id);
            return Task.FromResult(s_locationId);
        }

        public Task<IReadOnlyDictionary<(Guid VariantId, Guid LocationId), int>> GetQuantitiesAsync(
            IReadOnlyCollection<Guid> variantIds,
            IReadOnlyCollection<Guid> locationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<(Guid VariantId, Guid LocationId), int>>(
                Quantities.ToDictionary(pair => (pair.Key.Item1, pair.Key.Item2), pair => pair.Value));
    }

    private sealed class FakeStock : IStockCommandService
    {
        public FakeStore? Store { get; set; }

        public bool Fail { get; set; }

        public List<CorrectionRequest> Corrections { get; } = [];

        public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                return Task.FromResult(Result.Failure<Guid>(ErrorCode.Validation, "no"));
            }

            Corrections.Add(request);
            (Guid, Guid) key = (request.VariantId, request.LocationId);
            Store!.Quantities[key] = Store.Quantities.GetValueOrDefault(key) + request.SignedQuantity;
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        }

        public Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakePreviews : IImportPreviewCreator
    {
        public List<CreateImportPreviewRequest> Requests { get; } = [];

        public Task<Result<Guid>> CreateAsync(CreateImportPreviewRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        }
    }

    private sealed class FakeCredentials : ICredentialStore
    {
        public Task<Result> StashReferenceAsync(Guid connectionId, CredentialReference reference, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<CredentialResolution>> ResolveAsync(Guid connectionId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new CredentialResolution(CredentialUseDecision.Usable, CredentialReference.Create("main").Value)));

        public Task<Result> RecordCredentialStateAsync(Guid connectionId, CredentialState state, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeHistory : ISyncHistoryStore
    {
        public DateTimeOffset? LastSuccess { get; private set; }

        public Task BeginRunAsync(NewSyncRun run, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> CompleteRunAsync(SyncRunCompletion completion, CancellationToken cancellationToken)
        {
            LastSuccess = completion.LastSuccessAtUtc ?? LastSuccess;
            return Task.FromResult(true);
        }

        public Task<bool> QueueExceptionAsync(SyncExceptionDraft exception, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<SyncHistorySummary?> GetSummaryAsync(Guid connectionId, CancellationToken cancellationToken) =>
            Task.FromResult<SyncHistorySummary?>(new SyncHistorySummary(connectionId, false, LastSuccess, 0, 0));

        public Task<SyncExceptionRecord?> GetExceptionAsync(Guid exceptionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> SetExceptionStatusAsync(Guid exceptionId, SyncExceptionStatus status, DateTimeOffset nowUtc, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SyncExceptionRecord>> ListUnresolvedExceptionsAsync(Guid connectionId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
