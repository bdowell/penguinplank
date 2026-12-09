using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
namespace PenguinPlank.UnitTests.Fulfillment;

/// <summary>What a linked Shopify order commits, and when that count can be trusted.</summary>
public sealed class ShopifyCommitmentPolicyTests
{
    private const string BoardGid = "gid://shopify/ProductVariant/1";
    private const string TrayGid = "gid://shopify/ProductVariant/2";
    private static readonly Guid s_board = Guid.NewGuid();
    private static readonly Guid s_tray = Guid.NewGuid();
    private static readonly Guid s_orderId = Guid.NewGuid();
    private static readonly DateTimeOffset s_synced = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly ShopifyStore s_store = new("demo-shop", "2025-01", "main");
    private static readonly Dictionary<string, Guid> s_variants = new() { [BoardGid] = s_board, [TrayGid] = s_tray };

    [Theory]
    [InlineData("#HEY5K394NB", "HEY5K394NB")]
    [InlineData("HEY5K394NB", "HEY5K394NB")]
    [InlineData("  #1042 ", "1042")]
    public void ToSearch_OrderName_SearchesWithAndWithoutTheHash(string reference, string name)
    {
        ShopifyOrderSearch? search = ShopifyCommitmentPolicy.ToSearch(reference);

        Assert.NotNull(search);
        Assert.Equal(name, search.OrderName);
        Assert.Equal($"name:{name} OR name:#{name}", search.Query);
    }

    [Fact]
    public void ToSearch_OrderGlobalId_SearchesById()
    {
        ShopifyOrderSearch? search = ShopifyCommitmentPolicy.ToSearch("gid://shopify/Order/12345");

        Assert.Equal(new ShopifyOrderSearch("id:12345", "gid://shopify/Order/12345", null), search);
    }

    [Theory]
    [InlineData("#10 42")]
    [InlineData("1042\" OR name:*")]
    [InlineData("#")]
    [InlineData("gid://shopify/Order/12a")]
    public void ToSearch_TextThatCouldChangeTheSearch_IsRejected(string reference) =>
        Assert.Null(ShopifyCommitmentPolicy.ToSearch(reference));

    [Fact]
    public void Resolve_OpenOrder_CountsUnfulfilledUnitsOfLinkedVariantsCappedAtCurrentQuantity()
    {
        ShopifyOrderRead order = Order("#HEY5K394NB",
            new ShopifyOrderLineRead(BoardGid, 2, 2),
            new ShopifyOrderLineRead(BoardGid, 1, 1),
            new ShopifyOrderLineRead(TrayGid, 3, 1),
            new ShopifyOrderLineRead("gid://shopify/ProductVariant/unlinked", 5, 5),
            new ShopifyOrderLineRead(null, 1, 1));

        OrderCommitment commitment = Resolve("#HEY5K394NB", [order], Counts((s_board, 2), (s_tray, 4)));

        Assert.True(commitment.IsVerified);
        Assert.Equal(3, commitment.Units[s_board]);
        Assert.Equal(1, commitment.Units[s_tray]);
        Assert.Equal(2, commitment.Units.Count);
    }

    [Fact]
    public void Resolve_FulfilledLines_CommitNothing()
    {
        OrderCommitment commitment = Resolve("#1042", [Order("#1042", new ShopifyOrderLineRead(BoardGid, 0, 2))], Counts());

        Assert.True(commitment.IsVerified);
        Assert.Empty(commitment.Units);
    }

    [Fact]
    public void Resolve_CancelledOrder_CommitsNothing()
    {
        ShopifyOrderRead cancelled = Order("#1042", new ShopifyOrderLineRead(BoardGid, 2, 2)) with { IsCancelled = true };

        OrderCommitment commitment = Resolve("#1042", [cancelled], Counts());

        Assert.True(commitment.IsVerified);
        Assert.Empty(commitment.Units);
    }

    [Fact]
    public void Resolve_NameMatchIgnoresHashAndCase()
    {
        OrderCommitment commitment = Resolve("hey5k394nb", [Order("#HEY5K394NB", new ShopifyOrderLineRead(BoardGid, 1, 1))], Counts((s_board, 0)));

        Assert.True(commitment.IsVerified);
        Assert.Equal(1, commitment.Units[s_board]);
    }

    [Fact]
    public void Resolve_OnlyPartialNameMatches_IsNotFound()
    {
        OrderCommitment commitment = Resolve("#1042", [Order("#10420")], Counts());

        Assert.Equal(CommitmentUnknownReason.OrderNotFound, commitment.Reason);
        Assert.Contains("#1042", commitment.Detail, StringComparison.Ordinal);
        Assert.Empty(commitment.Units);
    }

    [Fact]
    public void Resolve_TwoMatchingOrders_IsAmbiguous()
    {
        OrderCommitment commitment = Resolve("1042", [Order("#1042"), Order("1042") with { Id = "gid://shopify/Order/2" }], Counts());

        Assert.Equal(CommitmentUnknownReason.OrderAmbiguous, commitment.Reason);
    }

    [Fact]
    public void Resolve_ById_MatchesOnlyThatOrder()
    {
        ShopifyOrderRead order = Order("#1042", new ShopifyOrderLineRead(BoardGid, 1, 1)) with { Id = "gid://shopify/Order/77" };

        OrderCommitment commitment = Resolve("gid://shopify/Order/77", [order], Counts((s_board, 1)));

        Assert.True(commitment.IsVerified);
    }

    // Regression: an unfulfilled Shopify line alone counted as committed stock. With Shopify holding nothing for orders at the
    // workshop (the bread boards: available 0, committed 0), the linked order gets no committed units.
    [Fact]
    public void Limit_NothingCommittedAtTheWorkshop_CountsNoneOfTheOrdersUnfulfilledUnits()
    {
        var order = new LinkedFaireOrder(s_orderId, "#HEY5K394NB", new DateOnly(2026, 12, 10), "HEY5K394NB");
        Dictionary<Guid, WorkshopVariantCount> counts = Exact((s_board, Available: 0, Committed: 0, OnHand: 0));
        OrderCommitment resolved = ShopifyCommitmentPolicy.Resolve(order, ShopifyCommitmentPolicy.ToSearch(order.ShopifyOrderReference)!,
            [Order("#HEY5K394NB", new ShopifyOrderLineRead(BoardGid, 1, 1))], s_variants, counts);

        OrderCommitment limited = Assert.Single(ShopifyCommitmentPolicy.LimitToShopifyCommitted([(order, resolved)], counts));

        Assert.True(limited.IsVerified);
        Assert.Empty(limited.Units);
    }

    [Fact]
    public void Limit_CommittedAndOnHandAtTheWorkshop_CountsTheOrdersUnits()
    {
        var order = new LinkedFaireOrder(s_orderId, "#1042", new DateOnly(2026, 12, 10), "1042");
        Dictionary<Guid, WorkshopVariantCount> counts = Exact((s_board, Available: 0, Committed: 1, OnHand: 1));
        var resolved = new OrderCommitment(s_orderId, CommitmentUnknownReason.None, null, new Dictionary<Guid, int> { [s_board] = 1 });

        OrderCommitment limited = Assert.Single(ShopifyCommitmentPolicy.LimitToShopifyCommitted([(order, resolved)], counts));

        Assert.Equal(1, limited.Units[s_board]);
    }

    [Fact]
    public void Limit_TwoLinkedOrdersShareOneCommittedUnit_OnlyTheEarlierOrderCountsIt()
    {
        Guid laterId = Guid.NewGuid();
        var earlier = new LinkedFaireOrder(s_orderId, "#1", new DateOnly(2026, 12, 10), "B");
        var later = new LinkedFaireOrder(laterId, "#2", new DateOnly(2026, 12, 12), "A");
        Dictionary<Guid, WorkshopVariantCount> counts = Exact((s_board, Available: 0, Committed: 1, OnHand: 1));
        var claim = new Dictionary<Guid, int> { [s_board] = 1 };

        IReadOnlyList<OrderCommitment> limited = ShopifyCommitmentPolicy.LimitToShopifyCommitted(
            [(later, new OrderCommitment(laterId, CommitmentUnknownReason.None, null, claim)), (earlier, new OrderCommitment(s_orderId, CommitmentUnknownReason.None, null, claim))],
            counts);

        Assert.Empty(limited[0].Units);
        Assert.Equal(1, limited[1].Units[s_board]);
    }

    [Fact]
    public void Limit_Oversold_CountsNoMoreThanOnHand()
    {
        var order = new LinkedFaireOrder(s_orderId, "#1042", new DateOnly(2026, 12, 10), "1042");
        Dictionary<Guid, WorkshopVariantCount> counts = Exact((s_board, Available: -2, Committed: 3, OnHand: 1), (s_tray, Available: 2, Committed: 1, OnHand: 3));
        var resolved = new OrderCommitment(s_orderId, CommitmentUnknownReason.None, null, new Dictionary<Guid, int> { [s_board] = 3, [s_tray] = 1 });

        OrderCommitment limited = Assert.Single(ShopifyCommitmentPolicy.LimitToShopifyCommitted([(order, resolved)], counts));

        Assert.Equal((1, 1), (limited.Units[s_board], limited.Units[s_tray]));
    }

    [Fact]
    public void Limit_UnverifiedOrder_IsLeftUnknownAndTakesNoUnits()
    {
        var unknownOrder = new LinkedFaireOrder(s_orderId, "#1", new DateOnly(2026, 12, 9), "A");
        Guid otherId = Guid.NewGuid();
        var other = new LinkedFaireOrder(otherId, "#2", new DateOnly(2026, 12, 10), "B");
        Dictionary<Guid, WorkshopVariantCount> counts = Exact((s_board, Available: 0, Committed: 1, OnHand: 1));
        OrderCommitment unknown = OrderCommitment.Unknown(s_orderId, CommitmentUnknownReason.ChangedSinceSync, "Changed.");

        IReadOnlyList<OrderCommitment> limited = ShopifyCommitmentPolicy.LimitToShopifyCommitted(
            [(unknownOrder, unknown), (other, new OrderCommitment(otherId, CommitmentUnknownReason.None, null, new Dictionary<Guid, int> { [s_board] = 1 }))],
            counts);

        Assert.Equal(CommitmentUnknownReason.ChangedSinceSync, limited[0].Reason);
        Assert.Equal(1, limited[1].Units[s_board]);
    }

    [Fact]
    public void Resolve_CommittedCountNotSyncedYet_IsUnknown()
    {
        OrderCommitment commitment = Resolve("#1042", [Order("#1042", new ShopifyOrderLineRead(BoardGid, 1, 1))],
            new Dictionary<Guid, WorkshopVariantCount> { [s_board] = new(1, s_synced) });

        Assert.Equal(CommitmentUnknownReason.NoInventoryRecord, commitment.Reason);
        Assert.Contains("Refresh inventory", commitment.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_OrderChangedAfterTheSync_IsUnknown()
    {
        ShopifyOrderRead changed = Order("#1042", new ShopifyOrderLineRead(BoardGid, 2, 2)) with { UpdatedAtUtc = s_synced.AddMinutes(1) };

        OrderCommitment commitment = Resolve("#1042", [changed], Counts((s_board, 2)));

        Assert.Equal(CommitmentUnknownReason.ChangedSinceSync, commitment.Reason);
        Assert.Contains("Refresh inventory", commitment.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_CommittedVariantWithoutASyncedCount_IsUnknown()
    {
        OrderCommitment commitment = Resolve("#1042", [Order("#1042", new ShopifyOrderLineRead(BoardGid, 2, 2))], Counts());

        Assert.Equal(CommitmentUnknownReason.NoInventoryRecord, commitment.Reason);
    }

    [Fact]
    public async Task ExecuteAsync_NoUsableStore_EveryLinkedOrderIsUnknownWithoutReadingShopifyAsync()
    {
        var reader = new FakeOrderReader();
        var context = new ShopifyCommitmentContext(null, "Choose the workshop's Shopify location.", [new LinkedFaireOrder(s_orderId, "#1042")],
            s_variants, Counts());

        IReadOnlyList<OrderCommitment> result = await new ReadShopifyCommitmentsUseCase(new FakeContextStore(context), reader)
            .ExecuteAsync([s_orderId], CancellationToken.None);

        OrderCommitment commitment = Assert.Single(result);
        Assert.Equal(CommitmentUnknownReason.ShopifyUnavailable, commitment.Reason);
        Assert.Equal("Choose the workshop's Shopify location.", commitment.Detail);
        Assert.Empty(reader.Searches);
    }

    [Fact]
    public async Task ExecuteAsync_ReadFails_LaterOrdersShareTheFailureWithoutMoreReadsAsync()
    {
        var reader = new FakeOrderReader { Failure = "Shopify did not allow reading orders." };
        Guid second = Guid.NewGuid();
        var context = new ShopifyCommitmentContext(s_store, null,
            [new LinkedFaireOrder(s_orderId, "#1042"), new LinkedFaireOrder(second, "#1043")], s_variants, Counts());

        IReadOnlyList<OrderCommitment> result = await new ReadShopifyCommitmentsUseCase(new FakeContextStore(context), reader)
            .ExecuteAsync([s_orderId, second], CancellationToken.None);

        Assert.All(result, commitment => Assert.Equal((CommitmentUnknownReason.ReadFailed, "Shopify did not allow reading orders."), (commitment.Reason, commitment.Detail)));
        Assert.Single(reader.Searches);
    }

    [Fact]
    public async Task ExecuteAsync_UnsearchableReference_IsUnknownAndNotSentToShopifyAsync()
    {
        var reader = new FakeOrderReader();
        var context = new ShopifyCommitmentContext(s_store, null, [new LinkedFaireOrder(s_orderId, "order 1042")], s_variants, Counts());

        IReadOnlyList<OrderCommitment> result = await new ReadShopifyCommitmentsUseCase(new FakeContextStore(context), reader)
            .ExecuteAsync([s_orderId], CancellationToken.None);

        Assert.Equal(CommitmentUnknownReason.ReferenceNotSearchable, Assert.Single(result).Reason);
        Assert.Empty(reader.Searches);
    }

    [Fact]
    public async Task ExecuteAsync_FoundOrder_ReturnsItsCommittedUnitsAsync()
    {
        var reader = new FakeOrderReader { Orders = [Order("#1042", new ShopifyOrderLineRead(BoardGid, 2, 2))] };
        var context = new ShopifyCommitmentContext(s_store, null, [new LinkedFaireOrder(s_orderId, "#1042")], s_variants, Counts((s_board, 2)));

        IReadOnlyList<OrderCommitment> result = await new ReadShopifyCommitmentsUseCase(new FakeContextStore(context), reader)
            .ExecuteAsync([s_orderId], CancellationToken.None);

        OrderCommitment commitment = Assert.Single(result);
        Assert.Equal((s_orderId, true, 2), (commitment.FaireOrderId, commitment.IsVerified, commitment.Units[s_board]));
        Assert.Equal("name:1042 OR name:#1042", Assert.Single(reader.Searches).Query);
    }

    private static OrderCommitment Resolve(string reference, IReadOnlyList<ShopifyOrderRead> found, Dictionary<Guid, WorkshopVariantCount> counts) =>
        ShopifyCommitmentPolicy.Resolve(new LinkedFaireOrder(s_orderId, reference), ShopifyCommitmentPolicy.ToSearch(reference)!, found, s_variants, counts);

    private static ShopifyOrderRead Order(string name, params ShopifyOrderLineRead[] lines) =>
        new("gid://shopify/Order/1", name, false, s_synced.AddHours(-1), lines);

    // Counts whose committed and on-hand counts never limit the test; Exact sets them.
    private static Dictionary<Guid, WorkshopVariantCount> Counts(params (Guid VariantId, int Available)[] counts) =>
        counts.ToDictionary(count => count.VariantId, count => new WorkshopVariantCount(count.Available, s_synced, 100, 100));

    private static Dictionary<Guid, WorkshopVariantCount> Exact(params (Guid VariantId, int Available, int Committed, int OnHand)[] counts) =>
        counts.ToDictionary(count => count.VariantId, count => new WorkshopVariantCount(count.Available, s_synced, count.Committed, count.OnHand));

    private sealed class FakeContextStore(ShopifyCommitmentContext context) : IShopifyCommitmentContextStore
    {
        public Task<ShopifyCommitmentContext> LoadAsync(IReadOnlyCollection<Guid> faireOrderIds, CancellationToken cancellationToken) =>
            Task.FromResult(context);
    }

    private sealed class FakeOrderReader : IShopifyOrderReader
    {
        public List<ShopifyOrderSearch> Searches { get; } = [];

        public IReadOnlyList<ShopifyOrderRead> Orders { get; init; } = [];

        public string? Failure { get; init; }

        public Task<Result<IReadOnlyList<ShopifyOrderRead>>> FindAsync(ShopifyStore store, ShopifyOrderSearch search, CancellationToken cancellationToken)
        {
            Searches.Add(search);
            return Task.FromResult(Failure is null
                ? Result.Success(Orders)
                : Result.Failure<IReadOnlyList<ShopifyOrderRead>>(ErrorCode.ShopifySyncFailed, Failure));
        }
    }
}
