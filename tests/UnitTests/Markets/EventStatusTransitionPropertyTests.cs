using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Property 29 (requirement 6.6): for any current and requested <see cref="EventStatus"/>, the transition is
/// accepted if and only if the pair is in the legal-transition set, and a rejected transition leaves the stored
/// status unchanged. The legal set is written out below independently of the policy's own table.
/// </summary>
public class EventStatusTransitionPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] s_version = [1, 2, 3, 4, 5, 6, 7, 8];

    private static readonly HashSet<(EventStatus Current, EventStatus Requested)> s_legalPairs =
    [
        (EventStatus.Planned, EventStatus.Applied),
        (EventStatus.Planned, EventStatus.Accepted),
        (EventStatus.Planned, EventStatus.Canceled),
        (EventStatus.Applied, EventStatus.Planned),
        (EventStatus.Applied, EventStatus.Accepted),
        (EventStatus.Applied, EventStatus.Canceled),
        (EventStatus.Accepted, EventStatus.InProgress),
        (EventStatus.Accepted, EventStatus.Canceled),
        (EventStatus.InProgress, EventStatus.Closed),
        (EventStatus.InProgress, EventStatus.Canceled),
    ];

    private static readonly Gen<(EventStatus Current, EventStatus Requested)> s_genPair =
        Gen.Select(Gen.Enum<EventStatus>(), Gen.Enum<EventStatus>(), (current, requested) => (current, requested));

    [Fact]
    public void ValidateTransition_AnyPairOfStatuses_AcceptsExactlyTheLegalSet()
    {
        s_genPair.Sample(
            pair =>
            {
                Result result = EventStatusTransitionPolicy.ValidateTransition(pair.Current, pair.Requested);

                bool legal = s_legalPairs.Contains(pair);
                return result.IsSuccess == legal
                    && (legal || result.Error.Code == ErrorCode.IllegalStateTransition);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ChangeAsync_AnyPairOfStatuses_StoresTheRequestedStatusOnlyWhenLegalAsync()
    {
        await s_genPair.SampleAsync(
            async pair =>
            {
                var events = new EventUseCaseTests.FakeEventStore
                {
                    Snapshot = new EventStatusSnapshot(pair.Current, s_version),
                };
                var stock = new FakeEventStockStore
                {
                    Context = new EventStockContext(pair.Current, s_version, Guid.NewGuid(), Guid.NewGuid()),
                };
                var clock = new StockTestClock(s_now);
                var cancel = new CancelEventUseCase(
                    events,
                    stock,
                    new RollbackRecordingRunner(),
                    new IdempotencyPipeline(new StockTestIdempotencyStore()),
                    clock);
                var useCase = new ChangeEventStatusUseCase(events, cancel, clock);

                Result<byte[]> result = await useCase.ChangeAsync(
                    new ChangeEventStatusRequest(Guid.NewGuid(), ETag.Encode(s_version), EventStatusNames.ToStored(pair.Requested)),
                    s_staff,
                    CancellationToken.None);

                if (s_legalPairs.Contains(pair))
                {
                    Assert.True(result.IsSuccess);
                    Assert.Equal(pair.Requested, Assert.Single(events.StatusChanges).Record.Status);
                }
                else
                {
                    Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
                    Assert.Empty(events.StatusChanges);
                    Assert.Equal(0, stock.Released);
                }
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateTransition_FromAFinalStatus_RejectsEveryRequest()
    {
        Gen.Select(Gen.OneOfConst(EventStatus.Closed, EventStatus.Canceled), Gen.Enum<EventStatus>()).Sample(
            pair => EventStatusTransitionPolicy.ValidateTransition(pair.Item1, pair.Item2).IsFailure,
            iter: Iterations);
    }
}
