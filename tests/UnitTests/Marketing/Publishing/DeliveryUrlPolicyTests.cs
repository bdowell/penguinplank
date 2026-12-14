using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="DeliveryUrlPolicy"/>.</summary>
public sealed class DeliveryUrlPolicyTests
{
    private static readonly DateTimeOffset s_issued = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_expires = s_issued.AddHours(2);

    [Fact]
    public void ExpiresAt_Window_AddsWindowToIssueTime()
    {
        Assert.Equal(s_expires, DeliveryUrlPolicy.ExpiresAt(s_issued, TimeSpan.FromHours(2)));
    }

    [Fact]
    public void ExpiresAt_SmallestWindow_OneTickAfterIssue()
    {
        Assert.Equal(s_issued.AddTicks(1), DeliveryUrlPolicy.ExpiresAt(s_issued, TimeSpan.FromTicks(1)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ExpiresAt_NonPositiveWindow_Rejected(long ticks)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DeliveryUrlPolicy.ExpiresAt(s_issued, TimeSpan.FromTicks(ticks)));
    }

    [Fact]
    public void IsServable_OneSecondBeforeExpiry_Servable()
    {
        Assert.True(DeliveryUrlPolicy.IsServable(new DeliveryLink(s_expires, false, false), s_expires.AddSeconds(-1)));
    }

    [Fact]
    public void IsServable_ExactlyAtExpiry_NotServable()
    {
        Assert.False(DeliveryUrlPolicy.IsServable(new DeliveryLink(s_expires, false, false), s_expires));
    }

    [Fact]
    public void IsServable_OneSecondAfterExpiry_NotServable()
    {
        Assert.False(DeliveryUrlPolicy.IsServable(new DeliveryLink(s_expires, false, false), s_expires.AddSeconds(1)));
    }

    [Fact]
    public void IsServable_RevokedBeforeExpiry_NotServable()
    {
        Assert.False(DeliveryUrlPolicy.IsServable(new DeliveryLink(s_expires, true, false), s_issued));
    }

    [Fact]
    public void IsServable_ImagePurgedBeforeExpiry_NotServable()
    {
        Assert.False(DeliveryUrlPolicy.IsServable(new DeliveryLink(s_expires, false, true), s_issued));
    }

    [Fact]
    public void IsServable_RevokedExpiredAndPurged_NotServable()
    {
        Assert.False(DeliveryUrlPolicy.IsServable(new DeliveryLink(s_expires, true, true), s_expires.AddDays(1)));
    }

    [Fact]
    public void IsServable_NullLink_Rejected()
    {
        Assert.Throws<ArgumentNullException>(() => DeliveryUrlPolicy.IsServable(null!, s_issued));
    }
}
