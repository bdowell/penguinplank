using PenguinPlank.Domain.Marketing;

namespace UnitTests.Marketing;

/// <summary>Unit tests for <see cref="SocialAvailabilityPolicy"/>.</summary>
public sealed class SocialAvailabilityPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_limit = TimeSpan.FromHours(24);

    private static SocialAvailabilityResult Evaluate(
        int? shopify = 5,
        string? unknownReason = null,
        DateTimeOffset? syncedAt = null,
        int? local = 5)
    {
        return SocialAvailabilityPolicy.Evaluate(
            shopify,
            unknownReason,
            syncedAt ?? s_now.AddHours(-1),
            local,
            s_now,
            s_limit);
    }

    [Fact]
    public void Evaluate_FreshAndSellable_IsAvailable()
    {
        Assert.Equal(AvailabilityState.Available, Evaluate().State);
    }

    [Fact]
    public void Evaluate_ShopifyCommittedToZero_IsOutOfStock()
    {
        Assert.Equal(AvailabilityState.OutOfStock, Evaluate(shopify: 0, local: 5).State);
    }

    [Fact]
    public void Evaluate_AllocatedToZeroWhileShopifyHasStock_IsOutOfStock()
    {
        Assert.Equal(AvailabilityState.OutOfStock, Evaluate(shopify: 4, local: 0).State);
    }

    [Fact]
    public void Evaluate_NegativeQuantity_IsOutOfStock()
    {
        Assert.Equal(AvailabilityState.OutOfStock, Evaluate(shopify: 3, local: -2).State);
    }

    [Fact]
    public void Evaluate_LowerOfTheTwoIsPositive_IsAvailable()
    {
        Assert.Equal(AvailabilityState.Available, Evaluate(shopify: 1, local: 50).State);
        Assert.Equal(AvailabilityState.Available, Evaluate(shopify: 50, local: 1).State);
    }

    [Fact]
    public void Evaluate_SyncExactlyAtLimit_IsNotStale()
    {
        Assert.Equal(AvailabilityState.Available, Evaluate(syncedAt: s_now - s_limit).State);
    }

    [Fact]
    public void Evaluate_SyncOneTickOverLimit_IsStale()
    {
        SocialAvailabilityResult result = Evaluate(syncedAt: s_now - s_limit - TimeSpan.FromTicks(1));

        Assert.Equal(AvailabilityState.Stale, result.State);
        Assert.Contains("24", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Evaluate_NoSyncTime_IsStale()
    {
        SocialAvailabilityResult result = SocialAvailabilityPolicy.Evaluate(5, null, null, 5, s_now, s_limit);

        Assert.Equal(AvailabilityState.Stale, result.State);
    }

    [Fact]
    public void Evaluate_UnknownShopifyQuantity_IsUnknown()
    {
        Assert.Equal(AvailabilityState.Unknown, Evaluate(shopify: null).State);
    }

    [Fact]
    public void Evaluate_UnknownReasonSupplied_IsUnknownWithThatReason()
    {
        SocialAvailabilityResult result = Evaluate(unknownReason: " Variant is not linked to Shopify. ");

        Assert.Equal(AvailabilityState.Unknown, result.State);
        Assert.Equal("Variant is not linked to Shopify.", result.Reason);
    }

    [Fact]
    public void Evaluate_UnknownLocalQuantity_IsUnknown()
    {
        Assert.Equal(AvailabilityState.Unknown, Evaluate(local: null).State);
    }

    [Fact]
    public void Evaluate_UnknownAndStale_UnknownWins()
    {
        SocialAvailabilityResult result = Evaluate(shopify: null, syncedAt: s_now.AddDays(-10));

        Assert.Equal(AvailabilityState.Unknown, result.State);
    }

    [Fact]
    public void Evaluate_StaleAndZero_StaleWins()
    {
        SocialAvailabilityResult result = Evaluate(shopify: 0, local: 0, syncedAt: s_now.AddDays(-10));

        Assert.Equal(AvailabilityState.Stale, result.State);
    }

    [Fact]
    public void Evaluate_AnyResult_HasNonEmptyReason()
    {
        Assert.False(string.IsNullOrWhiteSpace(Evaluate().Reason));
        Assert.False(string.IsNullOrWhiteSpace(Evaluate(shopify: 0).Reason));
        Assert.False(string.IsNullOrWhiteSpace(Evaluate(local: null).Reason));
    }
}
