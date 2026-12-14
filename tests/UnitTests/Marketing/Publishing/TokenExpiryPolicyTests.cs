using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>Unit tests for <see cref="TokenExpiryPolicy"/> and <see cref="CertificateExpiryPolicy"/>.</summary>
public sealed class TokenExpiryPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_warning = TimeSpan.FromDays(7);
    private static readonly TimeSpan s_renewal = TimeSpan.FromDays(2);

    private static TokenExpiryStatus Evaluate(DateTimeOffset? expiry, bool invalid = false) =>
        TokenExpiryPolicy.Evaluate(expiry, invalid, s_now, s_warning, s_renewal);

    [Fact]
    public void Evaluate_ExpiryFarAway_Active()
    {
        TokenExpiryStatus status = Evaluate(s_now.AddDays(30));

        Assert.Equal(TokenExpiryState.Active, status.State);
        Assert.Equal(ConnectionState.Active, status.ConnectionState);
        Assert.True(status.IsPublishable);
        Assert.False(status.ShowsAdvanceWarning);
        Assert.Equal(30, status.DaysLeft);
    }

    [Fact]
    public void Evaluate_RemainingExactlyWarningWindow_ActiveWarningNamesExpiry()
    {
        DateTimeOffset expiry = s_now + s_warning;

        TokenExpiryStatus status = Evaluate(expiry);

        Assert.Equal(TokenExpiryState.ActiveWarning, status.State);
        Assert.True(status.IsPublishable);
        Assert.True(status.ShowsAdvanceWarning);
        Assert.Equal(expiry, status.ExpiresAtUtc);
        Assert.Equal(7, status.DaysLeft);
    }

    [Fact]
    public void Evaluate_OneSecondOutsideWarningWindow_Active()
    {
        TokenExpiryStatus status = Evaluate(s_now + s_warning + TimeSpan.FromSeconds(1));

        Assert.Equal(TokenExpiryState.Active, status.State);
    }

    [Fact]
    public void Evaluate_RemainingExactlyRenewalWindow_NeedsRenewalAndNotPublishable()
    {
        TokenExpiryStatus status = Evaluate(s_now + s_renewal);

        Assert.Equal(TokenExpiryState.RenewalWindow, status.State);
        Assert.Equal(ConnectionState.NeedsRenewal, status.ConnectionState);
        Assert.False(status.IsPublishable);
    }

    [Fact]
    public void Evaluate_OneSecondOutsideRenewalWindow_ActiveWarning()
    {
        TokenExpiryStatus status = Evaluate(s_now + s_renewal + TimeSpan.FromSeconds(1));

        Assert.Equal(TokenExpiryState.ActiveWarning, status.State);
        Assert.Equal(ConnectionState.Active, status.ConnectionState);
    }

    [Fact]
    public void Evaluate_OneSecondBeforeExpiry_NeedsRenewalWithOneDayLeft()
    {
        TokenExpiryStatus status = Evaluate(s_now.AddSeconds(1), invalid: false);

        Assert.Equal(TokenExpiryState.RenewalWindow, status.State);
        Assert.Equal(1, status.DaysLeft);
    }

    [Fact]
    public void Evaluate_ExactlyAtExpiry_ExpiredAndNotPublishable()
    {
        TokenExpiryStatus status = Evaluate(s_now);

        Assert.Equal(TokenExpiryState.Expired, status.State);
        Assert.Equal(ConnectionState.NeedsRenewal, status.ConnectionState);
        Assert.False(status.IsPublishable);
        Assert.Null(status.DaysLeft);
    }

    [Fact]
    public void Evaluate_OneSecondAfterExpiry_Expired()
    {
        Assert.Equal(TokenExpiryState.Expired, Evaluate(s_now.AddSeconds(-1)).State);
    }

    [Fact]
    public void Evaluate_ZeroRenewalWindowOneSecondBeforeExpiry_StillActiveWarning()
    {
        TokenExpiryStatus status = TokenExpiryPolicy.Evaluate(s_now.AddSeconds(1), false, s_now, s_warning, TimeSpan.Zero);

        Assert.Equal(TokenExpiryState.ActiveWarning, status.State);
    }

    [Fact]
    public void Evaluate_ZeroWarningAndRenewalWindows_ActiveUntilExpiry()
    {
        TokenExpiryStatus status = TokenExpiryPolicy.Evaluate(s_now.AddSeconds(1), false, s_now, TimeSpan.Zero, TimeSpan.Zero);

        Assert.Equal(TokenExpiryState.Active, status.State);
    }

    [Fact]
    public void Evaluate_ExpiryUnknownAndValid_ActiveAndPublishable()
    {
        TokenExpiryStatus status = Evaluate(null);

        Assert.Equal(TokenExpiryState.ExpiryUnknown, status.State);
        Assert.True(status.IsPublishable);
        Assert.Null(status.ExpiresAtUtc);
        Assert.Null(status.DaysLeft);
    }

    [Fact]
    public void Evaluate_ExpiryUnknownAndKnownInvalid_NeedsRenewal()
    {
        TokenExpiryStatus status = Evaluate(null, invalid: true);

        Assert.Equal(TokenExpiryState.InvalidatedByMeta, status.State);
        Assert.False(status.IsPublishable);
    }

    [Fact]
    public void Evaluate_KnownInvalidDespiteFarExpiry_NeedsRenewal()
    {
        TokenExpiryStatus status = Evaluate(s_now.AddDays(50), invalid: true);

        Assert.Equal(TokenExpiryState.InvalidatedByMeta, status.State);
        Assert.Equal(ConnectionState.NeedsRenewal, status.ConnectionState);
        Assert.False(status.IsPublishable);
    }

    [Fact]
    public void Evaluate_NegativeWarningWindow_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TokenExpiryPolicy.Evaluate(s_now, false, s_now, TimeSpan.FromTicks(-1), TimeSpan.Zero));
    }

    [Fact]
    public void Evaluate_NegativeRenewalWindow_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TokenExpiryPolicy.Evaluate(s_now, false, s_now, s_warning, TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public void Evaluate_RenewalWindowLongerThanWarningWindow_Rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            TokenExpiryPolicy.Evaluate(s_now, false, s_now, s_renewal, s_warning));
    }

    private static readonly int[] s_certificateDays = [60, 30, 7];

    [Theory]
    [InlineData(5184001, null)]
    [InlineData(5184000, 60)]
    [InlineData(5183999, 60)]
    [InlineData(2592001, 60)]
    [InlineData(2592000, 30)]
    [InlineData(2591999, 30)]
    [InlineData(604801, 30)]
    [InlineData(604800, 7)]
    [InlineData(604799, 7)]
    public void Evaluate_Certificate_RemainingSeconds_CrossedThresholdIsSmallestReached(int remainingSeconds, int? expected)
    {
        CertificateExpiryStatus status = CertificateExpiryPolicy.Evaluate(s_now.AddSeconds(remainingSeconds), s_now, s_certificateDays);

        Assert.Equal(expected, status.CrossedThresholdDays);
        Assert.Equal(expected is null ? CertificateExpiryState.Valid : CertificateExpiryState.Warning, status.State);
    }

    [Fact]
    public void Evaluate_Certificate_AtExpiry_Expired()
    {
        CertificateExpiryStatus status = CertificateExpiryPolicy.Evaluate(s_now, s_now, s_certificateDays);

        Assert.Equal(CertificateExpiryState.Expired, status.State);
        Assert.Null(status.CrossedThresholdDays);
    }

    [Fact]
    public void Evaluate_Certificate_OneSecondBeforeExpiry_WarningAtSmallestThreshold()
    {
        CertificateExpiryStatus status = CertificateExpiryPolicy.Evaluate(s_now.AddSeconds(1), s_now, s_certificateDays);

        Assert.Equal(CertificateExpiryState.Warning, status.State);
        Assert.Equal(7, status.CrossedThresholdDays);
    }

    [Fact]
    public void Evaluate_Certificate_UnknownExpiry_Unknown()
    {
        Assert.Equal(CertificateExpiryState.Unknown, CertificateExpiryPolicy.Evaluate(null, s_now, s_certificateDays).State);
    }

    [Fact]
    public void Evaluate_Certificate_FarExpiry_Valid()
    {
        Assert.Equal(CertificateExpiryState.Valid, CertificateExpiryPolicy.Evaluate(s_now.AddDays(200), s_now, s_certificateDays).State);
    }

    [Fact]
    public void Evaluate_Certificate_EmptyThresholdsWithFutureExpiry_Valid()
    {
        Assert.Equal(CertificateExpiryState.Valid, CertificateExpiryPolicy.Evaluate(s_now.AddDays(1), s_now, []).State);
    }

    [Fact]
    public void Evaluate_Certificate_DuplicateAndUnorderedThresholds_SmallestCrossed()
    {
        CertificateExpiryStatus status = CertificateExpiryPolicy.Evaluate(s_now.AddDays(20), s_now, [7, 60, 30, 30, 60]);

        Assert.Equal(30, status.CrossedThresholdDays);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Evaluate_Certificate_NonPositiveThreshold_Rejected(int days)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CertificateExpiryPolicy.Evaluate(s_now.AddDays(5), s_now, [60, days]));
    }

    [Fact]
    public void Evaluate_Certificate_NullThresholds_Rejected()
    {
        Assert.Throws<ArgumentNullException>(() => CertificateExpiryPolicy.Evaluate(s_now, s_now, null!));
    }
}
