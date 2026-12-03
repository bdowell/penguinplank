using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace UnitTests.Production;

/// <summary>
/// Property 21 (requirements 4.7, 4.8, 4.9): Wait_Until is the stage entry time plus the expected wait, a
/// transition before it is refused unless the Owner overrides with a non-empty reason, and a transition at or after
/// it is always allowed. The policy is checked with arbitrary instants and the use case with an arbitrary remaining
/// wait.
/// </summary>
public class WaitUntilPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_epoch = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Calculate_AnyEntryTimeAndWait_IsEntryPlusTheWaitHours()
    {
        Gen.Select(Gen.Int[0, 100000], Gen.Int[0, 24 * 365]).Sample(
            sample =>
            {
                DateTimeOffset entered = s_epoch.AddMinutes(sample.Item1);

                DateTimeOffset waitUntil = WaitUntilPolicy.Calculate(entered, sample.Item2);

                return waitUntil - entered == TimeSpan.FromHours(sample.Item2);
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateTransitionAllowed_AnyInstants_GatesUntilElapsedOrOwnerOverridesWithAReason()
    {
        Gen.Select(Gen.Int[-3000, 3000], Gen.Bool, Gen.String[Gen.Char[" \tab"], 0, 4]).Sample(
            sample =>
            {
                (int minutesRemaining, bool ownerOverride, string reason) = sample;
                DateTimeOffset waitUntil = s_epoch.AddHours(48);
                DateTimeOffset now = waitUntil.AddMinutes(-minutesRemaining);

                Result result = WaitUntilPolicy.ValidateTransitionAllowed(now, waitUntil, ownerOverride, reason);

                if (minutesRemaining <= 0)
                {
                    return result.IsSuccess;
                }

                if (!ownerOverride)
                {
                    return result.IsFailure && result.Error.Code == ErrorCode.WaitPeriodActive;
                }

                return string.IsNullOrWhiteSpace(reason)
                    ? result.IsFailure && result.Error.Code == ErrorCode.Validation
                    : result.IsSuccess;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateTransitionAllowed_NoWaitRecorded_AlwaysAllows()
    {
        Gen.Select(Gen.Int[-5000, 5000], Gen.Bool).Sample(
            sample => WaitUntilPolicy.ValidateTransitionAllowed(s_epoch.AddMinutes(sample.Item1), null, sample.Item2, null).IsSuccess,
            iter: Iterations);
    }

    [Fact]
    public async Task TransitionAsync_AnyRemainingWait_StaffPassOnlyOnceElapsedAndOwnerNeedsAReasonBeforeAsync()
    {
        await Gen.Select(Gen.Int[-600, 600], Gen.Bool).SampleAsync(
            async sample =>
            {
                (int minutesRemaining, bool ownerGivesReason) = sample;
                var staffHarness = new BatchLineProgressUseCaseTests.Harness();
                staffHarness.PutLineInWait(TimeSpan.FromMinutes(minutesRemaining));
                var ownerHarness = new BatchLineProgressUseCaseTests.Harness();
                ownerHarness.PutLineInWait(TimeSpan.FromMinutes(minutesRemaining));

                Result<LineProgressResult> asStaff = await staffHarness.UseCase.TransitionAsync(
                    staffHarness.TransitionTo(staffHarness.Sand),
                    s_staff,
                    CancellationToken.None);
                Result<LineProgressResult> asOwner = await ownerHarness.UseCase.TransitionAsync(
                    ownerHarness.TransitionTo(ownerHarness.Sand, overrideReason: ownerGivesReason ? "Glue is dry" : null),
                    s_owner,
                    CancellationToken.None);

                bool elapsed = minutesRemaining <= 0;
                Assert.Equal(elapsed, asStaff.IsSuccess);
                if (!elapsed)
                {
                    Assert.Equal(ErrorCode.WaitPeriodActive, asStaff.Error.Code);
                    Assert.Empty(staffHarness.Store.Changes);
                }

                Assert.Equal(elapsed || ownerGivesReason, asOwner.IsSuccess);
                if (!elapsed && !ownerGivesReason)
                {
                    Assert.Equal(ErrorCode.WaitPeriodActive, asOwner.Error.Code);
                    Assert.Empty(ownerHarness.Store.Changes);
                }

                if (!elapsed && ownerGivesReason)
                {
                    Assert.Equal("Glue is dry", Assert.Single(ownerHarness.Store.Changes).Reason);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public async Task TransitionAsync_IntoAStageWithExpectedWait_RecordsWaitUntilAsEntryTimePlusTheWaitAsync()
    {
        await Gen.Int[0, 60 * 24 * 14].SampleAsync(
            async minutesAfterStart =>
            {
                var harness = new BatchLineProgressUseCaseTests.Harness();
                harness.Clock.Advance(TimeSpan.FromMinutes(minutesAfterStart));

                Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
                    harness.TransitionTo(harness.Cure),
                    s_staff,
                    CancellationToken.None);

                Assert.True(result.IsSuccess);
                Assert.Equal(harness.Clock.GetUtcNow().AddHours(24), result.Value.WaitUntilUtc);
                Assert.Equal(harness.Clock.GetUtcNow(), Assert.Single(harness.Store.Changes).OccurredAtUtc);
            },
            iter: Iterations);
    }
}
