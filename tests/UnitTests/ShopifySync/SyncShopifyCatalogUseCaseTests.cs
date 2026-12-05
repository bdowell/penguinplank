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

        public Task<Guid> EnsureLocationAsync(ShopifySyncConnection connection, ShopifyLocation location, CancellationToken cancellationToken) =>
            Task.FromResult(s_locationId);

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
