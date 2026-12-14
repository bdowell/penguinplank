using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing;

/// <summary>The kind of decision point the simulated world is asked to answer.</summary>
internal enum SimulationStage
{
    Prepare,
    Send,
    Read,
}

/// <summary>What the simulated world does at a decision point.</summary>
public enum SimulationStep
{
    PrepOk,
    PrepTransient,
    PrepRateLimited,
    SendSucceeded,
    SendTransient,
    SendRateLimited,
    SendRejected,
    SendInvalidToken,
    SendTimeout,
    SendConnectionLost,
    SendUnknown,
    ReadMatched,
    ReadNoMatch,
    ReadAmbiguous,
}

/// <summary>Supplies the world's answer for each decision point, or <see langword="null"/> when the script ends.</summary>
internal interface ISimulationWorld
{
    SimulationStep? Next(SimulationStage stage);
}

/// <summary>A fixed script; a step of the wrong stage is a test-authoring error.</summary>
internal sealed class ScriptedWorld : ISimulationWorld
{
    private readonly Queue<SimulationStep> _steps;

    public ScriptedWorld(params SimulationStep[] steps)
    {
        _steps = new Queue<SimulationStep>(steps);
    }

    public SimulationStep? Next(SimulationStage stage)
    {
        if (_steps.Count == 0)
        {
            return null;
        }

        SimulationStep step = _steps.Dequeue();
        string name = step.ToString();
        bool matches = stage switch
        {
            SimulationStage.Prepare => name.StartsWith("Prep", StringComparison.Ordinal),
            SimulationStage.Send => name.StartsWith("Send", StringComparison.Ordinal),
            _ => name.StartsWith("Read", StringComparison.Ordinal),
        };

        return matches ? step : throw new InvalidOperationException($"Step {step} given at stage {stage}.");
    }
}

/// <summary>An adversarial world: every raw value picks one of the stage's options, whatever the history.</summary>
internal sealed class RandomWorld : ISimulationWorld
{
    private static readonly SimulationStep[] s_prepare =
    [
        SimulationStep.PrepOk,
        SimulationStep.PrepOk,
        SimulationStep.PrepTransient,
        SimulationStep.PrepRateLimited,
    ];

    private static readonly SimulationStep[] s_send =
    [
        SimulationStep.SendSucceeded,
        SimulationStep.SendTransient,
        SimulationStep.SendTransient,
        SimulationStep.SendRateLimited,
        SimulationStep.SendRateLimited,
        SimulationStep.SendRejected,
        SimulationStep.SendInvalidToken,
        SimulationStep.SendTimeout,
        SimulationStep.SendTimeout,
        SimulationStep.SendConnectionLost,
        SimulationStep.SendUnknown,
    ];

    private static readonly SimulationStep[] s_read =
    [
        SimulationStep.ReadMatched,
        SimulationStep.ReadNoMatch,
        SimulationStep.ReadNoMatch,
        SimulationStep.ReadNoMatch,
        SimulationStep.ReadAmbiguous,
    ];

    // The shape that could restore the repeat if any policy were wrong: preparation always works, every send is
    // uncertain or a confirmed refusal, and every read finds no match.
    private static readonly SimulationStep[] s_prepareHeavy = [SimulationStep.PrepOk];

    private static readonly SimulationStep[] s_sendHeavy =
    [
        SimulationStep.SendTimeout,
        SimulationStep.SendUnknown,
        SimulationStep.SendConnectionLost,
        SimulationStep.SendTransient,
        SimulationStep.SendRateLimited,
    ];

    private static readonly SimulationStep[] s_readHeavy = [SimulationStep.ReadNoMatch];

    private readonly IReadOnlyList<int> _raw;
    private readonly bool _uncertainHeavy;
    private int _index;

    public RandomWorld(IReadOnlyList<int> raw, bool uncertainHeavy = false)
    {
        _raw = raw;
        _uncertainHeavy = uncertainHeavy;
    }

    public SimulationStep? Next(SimulationStage stage)
    {
        if (_index >= _raw.Count)
        {
            return null;
        }

        int value = _raw[_index++];
        SimulationStep[] options = stage switch
        {
            SimulationStage.Prepare => _uncertainHeavy ? s_prepareHeavy : s_prepare,
            SimulationStage.Send => _uncertainHeavy ? s_sendHeavy : s_send,
            _ => _uncertainHeavy ? s_readHeavy : s_read,
        };

        return options[value % options.Length];
    }
}

/// <summary>The observable outcome of one simulated job run.</summary>
internal sealed record SimulationResult(
    PublishStatus Status,
    IReadOnlyList<PublishAttemptRecord> History,
    int PublicationCalls,
    IReadOnlyList<(PublishStatus From, PublishEvent Event, PublishStatus To)> Transitions,
    IReadOnlyList<string> Violations,
    HoldReason? HoldReason,
    bool OwnerResolutionRequired)
{
    public int CountDecided(RetryDecisionKind kind) => Decisions.Count(decision => decision == kind);

    public IReadOnlyList<RetryDecisionKind> Decisions { get; init; } = [];

    public IEnumerable<PublishEvent> Events => Transitions.Select(transition => transition.Event);
}

/// <summary>
/// A small pure simulation of one job and destination that drives ONLY <see cref="PublishRetryPolicy"/>,
/// <see cref="RepeatAttemptPolicy"/>, <see cref="ReconciliationMatcher"/> and <see cref="PublishStatusMachine"/>, in the
/// order the Application is obliged to use them. It stops when the job is Held, Failed, Published, Cancelled, needs
/// the Owner to resolve an unknown outcome, or the world's script ends. Rule breaches are collected as violations.
/// </summary>
internal sealed class PublishFlowSimulation
{
    private const string Caption = "Come see us!";
    private static readonly DateTimeOffset s_base = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_window = TimeSpan.FromMinutes(10);

    private readonly Guid _jobId;
    private readonly PublishingPlatform _platform;
    private readonly string _destination;
    private readonly RetryLimits _limits;

    public PublishFlowSimulation(Guid jobId, PublishingPlatform platform, string destination, RetryLimits limits)
    {
        _jobId = jobId;
        _platform = platform;
        _destination = destination;
        _limits = limits;
    }

    public SimulationResult Run(ISimulationWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);

        var history = new List<PublishAttemptRecord>();
        var transitions = new List<(PublishStatus, PublishEvent, PublishStatus)>();
        var decisions = new List<RetryDecisionKind>();
        var violations = new List<string>();
        PublishStatus status = PublishStatus.Scheduled;
        HoldReason? hold = null;
        bool ownerRequired = false;
        int publicationCalls = 0;

        PublishStatus Apply(PublishStatus from, PublishEvent publishEvent)
        {
            PublishTransitionResult result = PublishStatusMachine.Apply(from, publishEvent);
            if (result.NewStatus is not { } to)
            {
                violations.Add($"The machine rejected {publishEvent} from {from}.");
                return from;
            }

            transitions.Add((from, publishEvent, to));
            return to;
        }

        PublishStatus Decide(PublishStatus from, AttemptOutcome outcome)
        {
            RetryDecision decision = PublishRetryPolicy.Decide(_platform, history, outcome, _limits);
            decisions.Add(decision.Kind);
            PublishEvent? publishEvent = PublishRetryPolicy.ToEvent(from, decision);
            if (publishEvent is not { } mapped)
            {
                violations.Add($"No event for {decision.Kind} from {from}.");
                return from;
            }

            hold = PublishStatusMachine.ImpliedHoldReason(mapped) ?? hold;
            return Apply(from, mapped);
        }

        for (int guard = 0; guard < 10_000; guard++)
        {
            switch (status)
            {
                case PublishStatus.Scheduled:
                    status = Apply(status, PublishEvent.ClaimForPublish);
                    history.Add(NewAttempt(history.Count + 1));
                    break;

                case PublishStatus.Preparing:
                    if (world.Next(SimulationStage.Prepare) is not { } prepare)
                    {
                        return Result();
                    }

                    if (prepare == SimulationStep.PrepOk)
                    {
                        if (history.Take(history.Count - 1).Any(attempt => IsUnresolvedUncertain(attempt.Outcome)))
                        {
                            violations.Add("A publication call was started while an uncertain outcome was unresolved.");
                        }

                        history[^1] = history[^1] with { PublishCallStartedAtUtc = history[^1].StartedAtUtc };
                        publicationCalls++;
                        status = Apply(status, PublishEvent.PublishStarted);
                    }
                    else
                    {
                        AttemptOutcome failure = prepare == SimulationStep.PrepTransient
                            ? AttemptOutcome.TransientFailure
                            : AttemptOutcome.RateLimited;
                        history[^1] = history[^1] with { Outcome = failure };
                        status = Decide(status, failure);
                    }

                    break;

                case PublishStatus.Publishing:
                    if (world.Next(SimulationStage.Send) is not { } send)
                    {
                        return Result();
                    }

                    AttemptOutcome outcome = OutcomeOf(send);
                    history[^1] = history[^1] with
                    {
                        Outcome = outcome,
                        RemotePostId = outcome == AttemptOutcome.Succeeded ? "post-" + history.Count : null,
                    };
                    status = outcome == AttemptOutcome.Succeeded
                        ? Apply(status, PublishEvent.RemoteIdConfirmed)
                        : Decide(status, outcome);
                    break;

                case PublishStatus.PublishingOutcomeUnknown:
                    if (world.Next(SimulationStage.Read) is not { } read)
                    {
                        return Result();
                    }

                    PublishAttemptRecord target = history[^1];
                    DateTimeOffset anchor = target.PublishCallStartedAtUtc ?? target.StartedAtUtc;
                    RemotePost[] posts = read switch
                    {
                        SimulationStep.ReadMatched => [new RemotePost("remote-" + history.Count, null, Caption, anchor)],
                        SimulationStep.ReadAmbiguous => [new RemotePost("remote-blank", null, null, anchor)],
                        _ => [],
                    };
                    ReconciliationResult matched = ReconciliationMatcher.Match(Snapshot(), history, posts, s_window);

                    if (matched.Kind == ReconciliationKind.Matched)
                    {
                        history[^1] = target with { Outcome = AttemptOutcome.Succeeded, RemotePostId = matched.RemoteId };
                        status = Apply(status, PublishEvent.ReconcileMatched);
                    }
                    else if (matched.Kind == ReconciliationKind.NoMatch
                        && RepeatAttemptPolicy.ToEvent(RepeatAttemptPolicy.Decide(_platform, history)) is { } repeatEvent)
                    {
                        history[^1] = target with { Outcome = AttemptOutcome.ReconciledNoMatch };
                        status = Apply(status, repeatEvent);
                    }
                    else
                    {
                        ownerRequired = true;
                        return Result();
                    }

                    break;

                default:
                    return Result();
            }
        }

        violations.Add("The simulation did not terminate.");
        return Result();

        SimulationResult Result() =>
            new(status, [.. history], publicationCalls, [.. transitions], [.. violations], hold, ownerRequired)
            {
                Decisions = [.. decisions],
            };
    }

    private static bool IsUnresolvedUncertain(AttemptOutcome outcome) =>
        outcome is AttemptOutcome.Pending
            or AttemptOutcome.TimeoutAfterSend
            or AttemptOutcome.ConnectionLostAfterSend
            or AttemptOutcome.OutcomeUnknown;

    private static AttemptOutcome OutcomeOf(SimulationStep send) =>
        send switch
        {
            SimulationStep.SendSucceeded => AttemptOutcome.Succeeded,
            SimulationStep.SendTransient => AttemptOutcome.TransientFailure,
            SimulationStep.SendRateLimited => AttemptOutcome.RateLimited,
            SimulationStep.SendRejected => AttemptOutcome.PlatformRejected,
            SimulationStep.SendInvalidToken => AttemptOutcome.InvalidToken,
            SimulationStep.SendTimeout => AttemptOutcome.TimeoutAfterSend,
            SimulationStep.SendConnectionLost => AttemptOutcome.ConnectionLostAfterSend,
            SimulationStep.SendUnknown => AttemptOutcome.OutcomeUnknown,
            _ => throw new ArgumentOutOfRangeException(nameof(send), send, "Not a send step."),
        };

    private PublishAttemptRecord NewAttempt(int number)
    {
        DateTimeOffset started = s_base.AddMinutes(number * 60);
        return new PublishAttemptRecord(
            Guid.NewGuid(),
            _jobId,
            _platform,
            _destination,
            number,
            number,
            started,
            null,
            null,
            null,
            AttemptOutcome.Pending,
            null,
            null);
    }

    private ApprovalSnapshot Snapshot()
    {
        var content = new ApprovalContent(
            _platform,
            Caption,
            new PreparedImageRef(Guid.Parse("11111111-1111-1111-1111-111111111111"), new string('a', 64)),
            s_base,
            SocialSourceType.Product,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            null,
            [],
            new ImageRemediation(null, string.Empty, s_base.AddDays(-1)));
        InvalidationFingerprint fingerprint = ApprovalInvalidationPolicyTests.Fingerprint(caption: Caption, planned: s_base, platform: _platform);
        return ApprovalSnapshot.Create(content, s_base.AddDays(-1), fingerprint);
    }
}
