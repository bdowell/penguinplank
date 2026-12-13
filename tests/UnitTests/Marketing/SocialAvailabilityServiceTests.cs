using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialAvailabilityService"/> using a fixed clock and hand-written readers.</summary>
public sealed class SocialAvailabilityServiceTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_variant = Guid.NewGuid();

    private readonly FakeFulfillmentStockReader _stock = new();
    private readonly FakeInventoryReader _inventory = new();

    [Fact]
    public async Task EvaluateAsync_FreshSyncAndStockOnBothSides_IsAvailableAsync()
    {
        Arrange(shopify: 5, syncAge: TimeSpan.FromHours(2), local: 3);

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Available, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_SyncExactlyAtLimit_IsStillFreshAsync()
    {
        Arrange(shopify: 5, syncAge: TimeSpan.FromHours(24), local: 3);

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Available, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_ShopifyAvailableIsZero_IsOutOfStockAsync()
    {
        Arrange(shopify: 0, syncAge: TimeSpan.FromHours(1), local: 9);

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.OutOfStock, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_WorkshopQuantityNotHeldIsZero_IsOutOfStockAsync()
    {
        Arrange(shopify: 9, syncAge: TimeSpan.FromHours(1), local: 0);

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.OutOfStock, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_SyncOlderThanLimit_IsStaleAsync()
    {
        Arrange(shopify: 5, syncAge: TimeSpan.FromHours(24) + TimeSpan.FromMinutes(1), local: 3);

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Stale, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_ShorterConfiguredLimit_MakesAnOlderSyncStaleAsync()
    {
        Arrange(shopify: 5, syncAge: TimeSpan.FromHours(3), local: 3);

        SocialAvailabilityResult result = await CreateService(freshnessHours: 2).EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Stale, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_ShopifyQuantityUnknown_IsUnknownWithTheReasonAndSkipsTheWorkshopReadAsync()
    {
        _stock.Item = new VariantFulfillmentStock(s_variant, null, StockUnknownReason.VariantNotLinked, null);

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Unknown, result.State);
        Assert.Contains("not linked", result.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, _inventory.Calls);
    }

    [Fact]
    public async Task EvaluateAsync_NoShopifyRecord_IsUnknownAsync()
    {
        _stock.Item = null;

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Unknown, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_ShopifyReadThrows_FallsBackToUnknownAsync()
    {
        _stock.Failure = new InvalidOperationException("boom");

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Unknown, result.State);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public async Task EvaluateAsync_WorkshopReadReturnsFailure_FallsBackToUnknownAsync()
    {
        Arrange(shopify: 5, syncAge: TimeSpan.FromHours(1), local: 3);
        _inventory.Available = Result.Failure<int>(ErrorCode.NotFound, "no balance");

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Unknown, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_WorkshopReadThrows_FallsBackToUnknownAsync()
    {
        Arrange(shopify: 5, syncAge: TimeSpan.FromHours(1), local: 3);
        _inventory.Failure = new InvalidOperationException("boom");

        SocialAvailabilityResult result = await CreateService().EvaluateAsync(s_variant, CancellationToken.None);

        Assert.Equal(AvailabilityState.Unknown, result.State);
    }

    [Fact]
    public async Task EvaluateAsync_CancelledRead_IsNotSwallowedAsync()
    {
        _stock.Failure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => CreateService().EvaluateAsync(s_variant, CancellationToken.None));
    }

    [Fact]
    public void New_InvalidOptions_Throws()
    {
        Assert.Throws<ArgumentException>(() => CreateService(freshnessHours: 0));
    }

    private void Arrange(int shopify, TimeSpan syncAge, int local)
    {
        _stock.Item = new VariantFulfillmentStock(s_variant, shopify, StockUnknownReason.None, s_now - syncAge);
        _inventory.Available = Result.Success(local);
    }

    private SocialAvailabilityService CreateService(int freshnessHours = 24)
    {
        return new SocialAvailabilityService(
            _stock,
            _inventory,
            new FakeTimeProvider(s_now),
            new SocialPlannerOptions { StockFreshnessHours = freshnessHours });
    }
}
