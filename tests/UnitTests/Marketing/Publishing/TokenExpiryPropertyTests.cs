using CsCheck;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>
/// **Feature: social-publishing-g2, Property 8: Token expiry evaluation**
/// <para>
/// For any expiry time, current time, warning window and last-known validity, <see cref="TokenExpiryPolicy"/> reports
/// NeedsRenewal if and only if the current time is at or after the expiry or the token is known invalid. It reports an
/// Active warning if and only if it is not NeedsRenewal and the expiry is within the warning window. Meta's data-access
/// expiry is not an input and never changes the result. <see cref="CertificateExpiryPolicy"/> is evaluated against its own
/// thresholds, independently of the token windows.
/// </para>
/// Validates: Requirements 5.1, 5.2, 5.3, 5.10
/// </summary>
public sealed class TokenExpiryPropertyTests
{
    private const int Iterations = 1000;
    private const int MaximumWindowDays = 30;
    private const int MaximumThresholdDays = 400;

    private static readonly long s_minimumTicks = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
    private static readonly long s_maximumTicks = new DateTime(2100, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    private static readonly Gen<long> s_genExpiryTicks = Gen.Long[s_minimumTicks, s_maximumTicks];

    // Two raw window lengths; the caller orders them so the renewal window never exceeds the warning window.
    private static readonly Gen<long> s_genWindowTicks = Gen.Frequency(
        (1, Gen.Const(0L)),
        (6, Gen.Long[0L, MaximumWindowDays * TimeSpan.TicksPerDay]));

    private static readonly Gen<bool> s_genBool = Gen.Bool;

    // Remaining time (expiry minus now) in ticks, spanning past expiry, the window edges and far-future values.
    private static readonly Gen<long> s_genRemainingTicks = Gen.Frequency(
        (1, Gen.OneOfConst(0L, 1L, -1L, TimeSpan.TicksPerSecond, -TimeSpan.TicksPerSecond)),
        (4, Gen.Long[-3 * TimeSpan.TicksPerDay, (MaximumWindowDays + 30) * TimeSpan.TicksPerDay]));

    private static readonly Gen<int> s_genThresholdDays = Gen.Int[1, MaximumThresholdDays];

    private static DateTimeOffset Utc(long ticks) => new(ticks, TimeSpan.Zero);

    private static (TimeSpan Warning, TimeSpan Renewal) Windows(long first, long second)
    {
        return (TimeSpan.FromTicks(Math.Max(first, second)), TimeSpan.FromTicks(Math.Min(first, second)));
    }

    private static int Severity(TokenExpiryState state)
    {
        return state switch
        {
            TokenExpiryState.Active => 0,
            TokenExpiryState.ActiveWarning => 1,
            TokenExpiryState.RenewalWindow => 2,
            TokenExpiryState.Expired => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Not a time-derived state."),
        };
    }

    [Fact]
    public void Evaluate_ExpiryReached_IsNeverPublishableAndNeedsRenewal()
    {
        Gen.Select(s_genExpiryTicks, s_genRemainingTicks, s_genWindowTicks, s_genWindowTicks).Sample(
            sample =>
            {
                (long expiryTicks, long remainingTicks, long first, long second) = sample;
                (TimeSpan warning, TimeSpan renewal) = Windows(first, second);
                DateTimeOffset expiry = Utc(expiryTicks);
                DateTimeOffset now = Utc(expiryTicks - Math.Min(remainingTicks, 0L));

                TokenExpiryStatus result = TokenExpiryPolicy.Evaluate(expiry, false, now, warning, renewal);

                return now >= expiry
                    && !result.IsPublishable
                    && result.ConnectionState == ConnectionState.NeedsRenewal
                    && result.State == TokenExpiryState.Expired
                    && result.DaysLeft is null
                    && !result.ShowsAdvanceWarning;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_KnownExpiry_NeedsRenewalExactlyWhenExpiredInvalidOrWithinRenewalWindow()
    {
        Gen.Select(s_genExpiryTicks, s_genRemainingTicks, s_genWindowTicks, s_genWindowTicks, s_genBool).Sample(
            sample =>
            {
                (long expiryTicks, long remainingTicks, long first, long second, bool invalid) = sample;
                (TimeSpan warning, TimeSpan renewal) = Windows(first, second);
                DateTimeOffset now = Utc(expiryTicks - remainingTicks);

                TokenExpiryStatus result = TokenExpiryPolicy.Evaluate(Utc(expiryTicks), invalid, now, warning, renewal);

                TimeSpan remaining = TimeSpan.FromTicks(remainingTicks);
                bool needsRenewal = invalid || remaining <= renewal;
                bool warns = !needsRenewal && remaining <= warning;
                return (result.ConnectionState == ConnectionState.NeedsRenewal) == needsRenewal
                    && result.IsPublishable == !needsRenewal
                    && result.ShowsAdvanceWarning == warns
                    && (!invalid || !result.IsPublishable);
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_IncreasingNow_SeverityNeverDecreases()
    {
        Gen<List<long>> genSteps = Gen.Long[0L, 20 * TimeSpan.TicksPerDay].List[1, 12];
        Gen.Select(s_genExpiryTicks, s_genWindowTicks, s_genWindowTicks, Gen.Long[0L, (MaximumWindowDays + 10) * TimeSpan.TicksPerDay], genSteps).Sample(
            sample =>
            {
                (long expiryTicks, long first, long second, long startLead, List<long> steps) = sample;
                (TimeSpan warning, TimeSpan renewal) = Windows(first, second);
                DateTimeOffset expiry = Utc(expiryTicks);
                long nowTicks = expiryTicks - startLead;
                int previous = -1;
                foreach (long step in steps.Prepend(0L))
                {
                    nowTicks += step;
                    TokenExpiryStatus result = TokenExpiryPolicy.Evaluate(expiry, false, Utc(nowTicks), warning, renewal);
                    int severity = Severity(result.State);
                    if (severity < previous)
                    {
                        return false;
                    }

                    previous = severity;
                }

                return true;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_ExactlyAtWindowEdges_ClassifiedPerDocumentedRule()
    {
        Gen.Select(s_genExpiryTicks, s_genWindowTicks, s_genWindowTicks).Sample(
            sample =>
            {
                (long expiryTicks, long first, long second) = sample;
                (TimeSpan warning, TimeSpan renewal) = Windows(first, second);
                DateTimeOffset expiry = Utc(expiryTicks);

                TokenExpiryStatus Evaluate(TimeSpan remaining) =>
                    TokenExpiryPolicy.Evaluate(expiry, false, expiry - remaining, warning, renewal);

                bool expiryInstantIsExpired = Evaluate(TimeSpan.Zero).State == TokenExpiryState.Expired
                    && Evaluate(TimeSpan.FromTicks(-1)).State == TokenExpiryState.Expired;
                bool oneTickLeftIsNotExpired = Evaluate(TimeSpan.FromTicks(1)).State != TokenExpiryState.Expired;

                // The renewal edge is inclusive; one tick further out leaves NeedsRenewal unless the windows coincide.
                bool renewalEdge = renewal == TimeSpan.Zero
                    || (Evaluate(renewal).State == TokenExpiryState.RenewalWindow
                        && Evaluate(renewal).ConnectionState == ConnectionState.NeedsRenewal);
                bool pastRenewalEdge = Evaluate(renewal + TimeSpan.FromTicks(1)).ConnectionState == ConnectionState.Active;
                bool justOutsideRenewal = renewal >= warning
                    || Evaluate(renewal + TimeSpan.FromTicks(1)).State == TokenExpiryState.ActiveWarning;

                // The warning edge is inclusive; one tick further out is plain Active.
                bool warningEdge = warning == TimeSpan.Zero
                    || warning == renewal
                    || Evaluate(warning).State == TokenExpiryState.ActiveWarning;
                bool pastWarningEdge = Evaluate(warning + TimeSpan.FromTicks(1)).State == TokenExpiryState.Active;

                return expiryInstantIsExpired
                    && oneTickLeftIsNotExpired
                    && renewalEdge
                    && pastRenewalEdge
                    && justOutsideRenewal
                    && warningEdge
                    && pastWarningEdge;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_UnknownExpiry_IsExpiredNeverAndInvalidIsNeverPublishable()
    {
        Gen.Select(s_genExpiryTicks, s_genWindowTicks, s_genWindowTicks, s_genBool).Sample(
            sample =>
            {
                (long nowTicks, long first, long second, bool invalid) = sample;
                (TimeSpan warning, TimeSpan renewal) = Windows(first, second);

                TokenExpiryStatus result = TokenExpiryPolicy.Evaluate(null, invalid, Utc(nowTicks), warning, renewal);

                bool neverExpired = result.State != TokenExpiryState.Expired;
                bool invalidRule = invalid
                    ? result.State == TokenExpiryState.InvalidatedByMeta
                        && !result.IsPublishable
                        && result.ConnectionState == ConnectionState.NeedsRenewal
                    : result.State == TokenExpiryState.ExpiryUnknown
                        && result.IsPublishable
                        && result.ConnectionState == ConnectionState.Active;
                return neverExpired && invalidRule && result.ExpiresAtUtc is null && result.DaysLeft is null && !result.ShowsAdvanceWarning;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_KnownExpiryAndInvalid_IsNeverPublishableWhateverTheTime()
    {
        Gen.Select(s_genExpiryTicks, s_genRemainingTicks, s_genWindowTicks, s_genWindowTicks).Sample(
            sample =>
            {
                (long expiryTicks, long remainingTicks, long first, long second) = sample;
                (TimeSpan warning, TimeSpan renewal) = Windows(first, second);

                TokenExpiryStatus result = TokenExpiryPolicy.Evaluate(Utc(expiryTicks), true, Utc(expiryTicks - remainingTicks), warning, renewal);

                return !result.IsPublishable
                    && result.State == TokenExpiryState.InvalidatedByMeta
                    && result.ConnectionState == ConnectionState.NeedsRenewal;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_RenewalWindowLongerThanWarning_IsRejected()
    {
        Gen.Select(s_genExpiryTicks, s_genWindowTicks, Gen.Long[1L, TimeSpan.TicksPerDay], s_genBool, s_genBool).Sample(
            sample =>
            {
                (long nowTicks, long warningTicks, long excessTicks, bool hasExpiry, bool invalid) = sample;
                TimeSpan warning = TimeSpan.FromTicks(warningTicks);
                TimeSpan renewal = warning + TimeSpan.FromTicks(excessTicks);
                DateTimeOffset? expiry = hasExpiry ? Utc(nowTicks + TimeSpan.TicksPerDay) : null;

                Exception? thrown = Record.Exception(
                    () => TokenExpiryPolicy.Evaluate(expiry, invalid, Utc(nowTicks), warning, renewal));

                return thrown is ArgumentException and not ArgumentOutOfRangeException;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_NegativeWindow_IsRejected()
    {
        Gen.Select(s_genExpiryTicks, Gen.Long[1L, TimeSpan.TicksPerDay], s_genWindowTicks, s_genBool).Sample(
            sample =>
            {
                (long nowTicks, long negativeTicks, long otherTicks, bool negativeWarning) = sample;
                TimeSpan negative = TimeSpan.FromTicks(-negativeTicks);
                TimeSpan other = TimeSpan.FromTicks(otherTicks);
                TimeSpan warning = negativeWarning ? negative : other;
                TimeSpan renewal = negativeWarning ? TimeSpan.Zero : negative;

                Exception? thrown = Record.Exception(
                    () => TokenExpiryPolicy.Evaluate(Utc(nowTicks + TimeSpan.TicksPerDay), false, Utc(nowTicks), warning, renewal));

                return thrown is ArgumentOutOfRangeException;
            },
            iter: Iterations);
    }

    [Fact]
    public void Evaluate_SameInputs_ReturnsSameResultRegardlessOfWallClock()
    {
        Gen.Select(s_genExpiryTicks, s_genRemainingTicks, s_genWindowTicks, s_genWindowTicks, s_genBool).Sample(
            sample =>
            {
                (long expiryTicks, long remainingTicks, long first, long second, bool invalid) = sample;
                (TimeSpan warning, TimeSpan renewal) = Windows(first, second);
                DateTimeOffset now = Utc(expiryTicks - remainingTicks);

                TokenExpiryStatus one = TokenExpiryPolicy.Evaluate(Utc(expiryTicks), invalid, now, warning, renewal);
                TokenExpiryStatus two = TokenExpiryPolicy.Evaluate(Utc(expiryTicks), invalid, now, warning, renewal);

                // A different offset representation of the same instant must not change the outcome.
                DateTimeOffset sameInstantOtherOffset = now.ToOffset(TimeSpan.FromHours(-7));
                TokenExpiryStatus three = TokenExpiryPolicy.Evaluate(Utc(expiryTicks), invalid, sameInstantOtherOffset, warning, renewal);

                return one == two && one.State == three.State && one.ConnectionState == three.ConnectionState && one.DaysLeft == three.DaysLeft;
            },
            iter: Iterations);
    }

    [Fact]
    public void CertificateEvaluate_AnyThresholds_ReportsSmallestReachedThresholdIndependentOfOrderAndDuplicates()
    {
        Gen<List<int>> genThresholds = s_genThresholdDays.List[0, 6];
        Gen.Select(s_genExpiryTicks, s_genRemainingTicks, genThresholds, Gen.Int[0, 100], Gen.Int[0, 3]).Sample(
            sample =>
            {
                (long expiryTicks, long randomRemainingTicks, List<int> thresholds, int pick, int edge) = sample;

                // Half of the time, aim exactly at (or one tick around) a configured threshold.
                long remainingTicks = randomRemainingTicks;
                if (thresholds.Count > 0 && pick % 2 == 0)
                {
                    long thresholdTicks = thresholds[pick % thresholds.Count] * TimeSpan.TicksPerDay;
                    remainingTicks = thresholdTicks + (edge - 1);
                }

                DateTimeOffset expiry = Utc(expiryTicks);
                DateTimeOffset now = Utc(expiryTicks - remainingTicks);
                TimeSpan remaining = TimeSpan.FromTicks(remainingTicks);

                CertificateExpiryStatus result = CertificateExpiryPolicy.Evaluate(expiry, now, thresholds);

                List<int> reversed = [.. thresholds];
                reversed.Reverse();
                List<int> sortedDoubled = [.. thresholds.Order(), .. thresholds];
                CertificateExpiryStatus fromReversed = CertificateExpiryPolicy.Evaluate(expiry, now, reversed);
                CertificateExpiryStatus fromDoubled = CertificateExpiryPolicy.Evaluate(expiry, now, sortedDoubled);

                int? expectedCrossed = remaining > TimeSpan.Zero
                    ? thresholds.Where(days => remaining <= TimeSpan.FromDays(days)).Select(days => (int?)days).Min()
                    : null;
                CertificateExpiryState expectedState = remaining <= TimeSpan.Zero
                    ? CertificateExpiryState.Expired
                    : expectedCrossed is null ? CertificateExpiryState.Valid : CertificateExpiryState.Warning;

                return result.State == expectedState
                    && result.CrossedThresholdDays == expectedCrossed
                    && (result.State == CertificateExpiryState.Expired) == (expiry <= now)
                    && fromReversed == result
                    && fromDoubled == result;
            },
            iter: Iterations);
    }

    [Fact]
    public void CertificateEvaluate_UnknownExpiry_IsUnknown()
    {
        Gen.Select(s_genExpiryTicks, s_genThresholdDays.List[0, 6]).Sample(
            sample =>
            {
                (long nowTicks, List<int> thresholds) = sample;

                CertificateExpiryStatus result = CertificateExpiryPolicy.Evaluate(null, Utc(nowTicks), thresholds);

                return result == new CertificateExpiryStatus(CertificateExpiryState.Unknown, null, null);
            },
            iter: Iterations);
    }

    [Fact]
    public void CertificateEvaluate_NonPositiveThreshold_IsRejected()
    {
        Gen.Select(s_genExpiryTicks, s_genThresholdDays.List[0, 4], Gen.Int[-MaximumThresholdDays, 0]).Sample(
            sample =>
            {
                (long nowTicks, List<int> thresholds, int invalidDays) = sample;
                List<int> withInvalid = [.. thresholds, invalidDays];

                Exception? thrown = Record.Exception(
                    () => CertificateExpiryPolicy.Evaluate(Utc(nowTicks + TimeSpan.TicksPerDay), Utc(nowTicks), withInvalid));

                return thrown is ArgumentOutOfRangeException;
            },
            iter: Iterations);
    }
}
