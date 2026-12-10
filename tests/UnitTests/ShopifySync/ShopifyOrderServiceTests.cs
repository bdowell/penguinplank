using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
namespace UnitTests.ShopifySync;

public sealed class ShopifyOrderServiceTests
{
    private const string Workshop = "gid://shopify/Location/1";
    private const string Other = "gid://shopify/Location/2";
    private static readonly DateTimeOffset s_now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private readonly Store _store = new();
    private readonly Reader _reader = new();

    [Fact]
    public void Decide_NoFulfillmentOrders_AssumesTheWorkshopAndIsUnverified()
    {
        ShopifyOrderSnapshot? snapshot = ShopifyOrderSnapshotPolicy.Decide(Order("A", [Line("L1", 2, 1)], null), Workshop);

        Assert.NotNull(snapshot);
        Assert.Equal(ShopifyOrderLocation.Unverified, snapshot.Location);
        Assert.Equal(1, Assert.Single(snapshot.Lines).RemainingAtWorkshop);
        Assert.Null(snapshot.FulfillByUtc);
    }

    [Fact]
    public void Decide_PartlyFulfilledAndSplitAcrossLocations_PlansOnlyTheWorkshopsRemainingUnits()
    {
        DateTimeOffset early = s_now.AddDays(3);
        ShopifyOrderSnapshot? snapshot = ShopifyOrderSnapshotPolicy.Decide(
            Order("A", [Line("L1", 3, 2), Line("L2", 1, 1)],
            [
                new ShopifyFeedAssignment("L1", Workshop, 2, "OPEN", early.AddDays(2), null),
                new ShopifyFeedAssignment("L2", Other, 1, "OPEN", early, null),
                new ShopifyFeedAssignment("L1", Workshop, 1, "CLOSED", early.AddDays(-5), null),
            ]),
            Workshop);

        Assert.NotNull(snapshot);
        Assert.Equal(ShopifyOrderLocation.Mixed, snapshot.Location);
        Assert.Equal([(2, 0), (0, 1)], snapshot.Lines.Select(line => (line.RemainingAtWorkshop, line.RemainingElsewhere)));
        // Only the workshop's open work sets the deadline; another location's date and a closed fulfillment order do not.
        Assert.Equal(early.AddDays(2), snapshot.FulfillByUtc);
    }

    [Fact]
    public void Decide_AllWorkElsewhere_IsElsewhere()
    {
        ShopifyOrderSnapshot? snapshot = ShopifyOrderSnapshotPolicy.Decide(
            Order("A", [Line("L1", 1, 1)], [new ShopifyFeedAssignment("L1", Other, 1, "OPEN", null, null)]), Workshop);

        Assert.Equal(ShopifyOrderLocation.Elsewhere, snapshot!.Location);
    }

    [Fact]
    public void Decide_OnHold_RecordsTheHoldReason()
    {
        ShopifyOrderSnapshot? snapshot = ShopifyOrderSnapshotPolicy.Decide(
            Order("A", [Line("L1", 1, 1)], [new ShopifyFeedAssignment("L1", Workshop, 1, "ON_HOLD", null, "AWAITING_PAYMENT")]), Workshop);

        Assert.Equal("AWAITING_PAYMENT", snapshot!.HoldReason);
        Assert.Equal(ShopifyOrderLocation.Workshop, snapshot.Location);
    }

    [Fact]
    public void Decide_CancelledClosedOrNothingLeft_IsNotOpen()
    {
        Assert.Null(ShopifyOrderSnapshotPolicy.Decide(Order("A", [Line("L1", 1, 1)], null) with { CancelledAtUtc = s_now }, Workshop));
        Assert.Null(ShopifyOrderSnapshotPolicy.Decide(Order("A", [Line("L1", 1, 1)], null) with { Closed = true }, Workshop));
        Assert.Null(ShopifyOrderSnapshotPolicy.Decide(Order("A", [Line("L1", 1, 0)], null), Workshop));
        Assert.Null(ShopifyOrderSnapshotPolicy.Decide(Order("A", [Line("L1", 1, 1)], [new ShopifyFeedAssignment("L1", Workshop, 1, "CLOSED", null, null)]), Workshop));
    }

    [Fact]
    public async Task RefreshAsync_Success_AppliesTheOpenOrdersAndReadsOnlyUnknownLeaversAsync()
    {
        _store.OpenIds = ["gid://shopify/Order/old", "gid://shopify/Order/done"];
        _reader.Feed = Result.Success(new ShopifyOrderFeed(
            [
                Order("gid://shopify/Order/new", [Line("L1", 1, 1)], [new ShopifyFeedAssignment("L1", Workshop, 1, "OPEN", null, null)]),
                Order("gid://shopify/Order/done", [Line("L2", 1, 0)], []) with { FulfillmentStatus = "FULFILLED" },
            ],
            true));
        _reader.Statuses = Result.Success<IReadOnlyList<ShopifyOrderStatus>>([new ShopifyOrderStatus("gid://shopify/Order/old", true, s_now, false, "UNFULFILLED")]);

        Result<ShopifyOrderRefreshResult> result = await Service().RefreshAsync(s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value.OpenOrders);
        // The order that is still returned but has nothing left is known from the feed, so only the missing one is read by id.
        Assert.Equal(["gid://shopify/Order/old"], Assert.Single(_reader.StatusRequests));
        (IReadOnlyList<ShopifyOrderSnapshot> open, IReadOnlyList<ShopifyOrderStatus> left, string? note) = Assert.Single(_store.Applied);
        Assert.Equal("gid://shopify/Order/new", Assert.Single(open).Order.Id);
        Assert.Null(note);
        Assert.Equal(["gid://shopify/Order/done", "gid://shopify/Order/old"], left.Select(status => status.Id).Order(StringComparer.Ordinal));
        Assert.Equal("FULFILLED", left.Single(status => status.Id.EndsWith("done", StringComparison.Ordinal)).FulfillmentStatus);
        Assert.Empty(_store.Failures);
    }

    [Fact]
    public async Task RefreshAsync_FeedFails_KeepsTheSnapshotAndRecordsTheFailureAsync()
    {
        _reader.Feed = Result.Failure<ShopifyOrderFeed>(ErrorCode.ShopifySyncFailed, "Shopify could not be reached.");

        Result<ShopifyOrderRefreshResult> result = await Service().RefreshAsync(s_owner, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Empty(_store.Applied);
        Assert.Equal("Shopify could not be reached.", Assert.Single(_store.Failures));
    }

    [Fact]
    public async Task RefreshAsync_StatusReadFails_KeepsTheSnapshotAsync()
    {
        _store.OpenIds = ["gid://shopify/Order/old"];
        _reader.Feed = Result.Success(new ShopifyOrderFeed([], true));
        _reader.Statuses = Result.Failure<IReadOnlyList<ShopifyOrderStatus>>(ErrorCode.ShopifySyncFailed, "Shopify is throttling requests; try again shortly.");

        Result<ShopifyOrderRefreshResult> result = await Service().RefreshAsync(s_owner, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Empty(_store.Applied);
        Assert.Single(_store.Failures);
    }

    [Fact]
    public async Task RefreshAsync_ApplyRejected_RecordsTheFailureAsync()
    {
        _reader.Feed = Result.Success(new ShopifyOrderFeed([], true));
        _store.ApplyResult = Result.Failure<int>(ErrorCode.StaleVersion, "Shopify orders changed while refreshing. Refresh Shopify again.");

        Result<ShopifyOrderRefreshResult> result = await Service().RefreshAsync(s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Single(_store.Failures);
    }

    [Fact]
    public async Task RefreshAsync_FulfillmentOrdersNotReadable_RecordsTheLocationsNoteAsync()
    {
        _reader.Feed = Result.Success(new ShopifyOrderFeed([Order("gid://shopify/Order/1", [Line("L1", 1, 1)], null)], false));

        Result<ShopifyOrderRefreshResult> result = await Service().RefreshAsync(s_owner, CancellationToken.None);

        Assert.Equal(ShopifyOrderService.LocationsUnverifiedNote, result.Value.Note);
        Assert.Equal(ShopifyOrderLocation.Unverified, Assert.Single(_store.Applied[0].Open).Location);
    }

    [Fact]
    public async Task RefreshAsync_Staff_IsForbiddenAndReadsNothingAsync()
    {
        Result<ShopifyOrderRefreshResult> result = await Service().RefreshAsync(new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, _reader.FeedReads);
    }

    [Fact]
    public async Task RefreshAsync_AnotherSyncRunning_IsRefusedAsync()
    {
        Assert.True(ShopifySyncGate.TryEnter(_store.ConnectionId));
        try
        {
            Result<ShopifyOrderRefreshResult> result = await Service().RefreshAsync(s_owner, CancellationToken.None);

            Assert.True(result.IsFailure);
            Assert.Equal(0, _reader.FeedReads);
        }
        finally
        {
            ShopifySyncGate.Exit(_store.ConnectionId);
        }
    }

    [Fact]
    public async Task Edits_MissingOrMalformedVersion_AreStaleAsync()
    {
        ShopifyOrderService service = Service();

        Assert.Equal(ErrorCode.StaleVersion, (await service.SetPlanningShipByAsync(Guid.NewGuid(), null, new DateOnly(2026, 12, 20), s_owner, CancellationToken.None)).Error.Code);
        Assert.Equal(ErrorCode.StaleVersion, (await service.SetLineVariantAsync(Guid.NewGuid(), "\"bad\"", null, s_owner, CancellationToken.None)).Error.Code);
        Assert.Empty(_store.Edits);
    }

    [Fact]
    public async Task Edits_Staff_AreForbiddenAsync()
    {
        Result result = await Service().SetDuplicateDecisionAsync(Guid.NewGuid(), ETag.Encode(new byte[8]), ShopifyDuplicateDecision.Separate, new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
    }

    [Fact]
    public async Task Edits_Owner_PassTheVersionAndTimeAsync()
    {
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];
        Guid orderId = Guid.NewGuid();

        Result result = await Service().SetPlanningShipByAsync(orderId, ETag.Encode(version), new DateOnly(2026, 12, 20), s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        (Guid id, byte[] sent, DateTimeOffset at) = Assert.Single(_store.Edits);
        Assert.Equal(orderId, id);
        Assert.Equal(version, sent);
        Assert.Equal(s_now, at);
    }

    private ShopifyOrderService Service() => new(_store, _reader, new FixedClock());

    private static ShopifyFeedLine Line(string id, int current, int unfulfilled) => new(id, "Bread board", "Cherry", "BB-CH-01", "gid://shopify/ProductVariant/1", current, unfulfilled);

    private static ShopifyFeedOrder Order(string id, IReadOnlyList<ShopifyFeedLine> lines, IReadOnlyList<ShopifyFeedAssignment>? assignments) =>
        new(id, "#" + id, s_now.AddDays(-2), null, false, "PAID", "UNFULFILLED", null, "web", lines, assignments);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => s_now;
    }

    private sealed class Reader : IShopifyOpenOrderReader
    {
        public Result<ShopifyOrderFeed> Feed { get; set; } = Result.Success(new ShopifyOrderFeed([], true));

        public Result<IReadOnlyList<ShopifyOrderStatus>> Statuses { get; set; } = Result.Success<IReadOnlyList<ShopifyOrderStatus>>([]);

        public int FeedReads { get; private set; }

        public List<IReadOnlyList<string>> StatusRequests { get; } = [];

        public Task<Result<ShopifyOrderFeed>> ReadOpenOrdersAsync(ShopifyStore store, CancellationToken cancellationToken)
        {
            FeedReads++;
            return Task.FromResult(Feed);
        }

        public Task<Result<IReadOnlyList<ShopifyOrderStatus>>> ReadStatusesAsync(ShopifyStore store, IReadOnlyList<string> orderIds, CancellationToken cancellationToken)
        {
            StatusRequests.Add(orderIds);
            return Task.FromResult(Statuses);
        }
    }

    private sealed class Store : IShopifyOrderStore
    {
        public Guid ConnectionId { get; } = Guid.NewGuid();

        public IReadOnlyList<string> OpenIds { get; set; } = [];

        public Result<int> ApplyResult { get; set; } = Result.Success(0);

        public List<(IReadOnlyList<ShopifyOrderSnapshot> Open, IReadOnlyList<ShopifyOrderStatus> Left, string? Note)> Applied { get; } = [];

        public List<string> Failures { get; } = [];

        public List<(Guid Id, byte[] Version, DateTimeOffset Now)> Edits { get; } = [];

        public Task<Result<ShopifyOrderTarget>> GetTargetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(new ShopifyOrderTarget(ConnectionId, new ShopifyStore("shop", "2026-10", "main"), Workshop)));

        public Task<IReadOnlyList<string>> ListOpenOrderIdsAsync(Guid connectionId, CancellationToken cancellationToken) => Task.FromResult(OpenIds);

        public Task<Result<int>> ApplyAsync(Guid connectionId, IReadOnlyList<ShopifyOrderSnapshot> open, IReadOnlyList<ShopifyOrderStatus> noLongerOpen, string? note, DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            Applied.Add((open, noLongerOpen, note));
            return Task.FromResult(ApplyResult);
        }

        public Task RecordFailureAsync(Guid connectionId, string problem, DateTimeOffset nowUtc, CancellationToken cancellationToken)
        {
            Failures.Add(problem);
            return Task.CompletedTask;
        }

        public Task<ShopifyPlanningView> GetPlanningAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result> SetPlanningShipByAsync(Guid orderId, byte[] expectedRowVersion, DateOnly? shipBy, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
            Record(orderId, expectedRowVersion, nowUtc);

        public Task<Result> SetLineVariantAsync(Guid lineId, byte[] expectedRowVersion, Guid? variantId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
            Record(lineId, expectedRowVersion, nowUtc);

        public Task<Result> SetDuplicateDecisionAsync(Guid orderId, byte[] expectedRowVersion, ShopifyDuplicateDecision decision, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
            Record(orderId, expectedRowVersion, nowUtc);

        private Task<Result> Record(Guid id, byte[] version, DateTimeOffset now)
        {
            Edits.Add((id, version, now));
            return Task.FromResult(Result.Success());
        }
    }
}
