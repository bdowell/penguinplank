using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Property 27 (requirement 6.4): creating an Event writes exactly one linked Event Location, in the same store
/// call, with a code derived from the Event. A rejected request writes neither. Drives <see cref="CreateEventUseCase"/>
/// over the <see cref="EventUseCaseTests.FakeEventStore"/> fake.
/// </summary>
public class EventCreationPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);

    private static readonly Gen<EventDetailsDraft> s_genValidDraft = Gen.Select(
        Gen.Int[0, 300],
        Gen.Int[0, 600],
        Gen.Int[1, 50],
        (dayOffset, startMinute, nameSuffix) =>
        {
            DateTime start = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Unspecified).AddDays(dayOffset).AddMinutes(startMinute % 60);
            return new EventDetailsDraft(
                "Market " + nameSuffix,
                "Pier 39",
                null,
                "America/Los_Angeles",
                start,
                start.AddHours(8),
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null);
        });

    [Fact]
    public async Task CreateAsync_AnyValidEvents_StoresExactlyOneLinkedLocationPerEventAsync()
    {
        await s_genValidDraft.List[1, 6].SampleAsync(
            async drafts =>
            {
                var store = new EventUseCaseTests.FakeEventStore();
                var useCase = new CreateEventUseCase(
                    store,
                    new IdempotencyPipeline(new StockTestIdempotencyStore()),
                    new GuidIdentifierGenerator(),
                    new StockTestClock(s_now));

                var created = new List<Guid>();
                for (int index = 0; index < drafts.Count; index++)
                {
                    Result<Guid> result = await useCase.CreateAsync(drafts[index], "key-" + index, s_owner, CancellationToken.None);
                    Assert.True(result.IsSuccess);
                    created.Add(result.Value);
                }

                Assert.Equal(drafts.Count, store.Created.Count);
                Assert.Equal(created, store.Created.Select(record => record.EventId));
                Assert.All(
                    store.Created,
                    record =>
                    {
                        Assert.NotEqual(Guid.Empty, record.LocationId);
                        Assert.NotEqual(record.EventId, record.LocationId);
                        Assert.Equal(EventLocationCodePolicy.ForEvent(record.EventId), record.LocationCode);
                        Assert.StartsWith(EventLocationCodePolicy.Prefix, record.LocationCode, StringComparison.Ordinal);
                    });
                Assert.Equal(drafts.Count, store.Created.Select(record => record.LocationId).Distinct().Count());
                Assert.Equal(drafts.Count, store.Created.Select(record => record.LocationCode).Distinct().Count());
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_RetryOfAnyEventWithTheSameKey_StillStoresOneEventAndOneLocationAsync()
    {
        await s_genValidDraft.SampleAsync(
            async draft =>
            {
                var store = new EventUseCaseTests.FakeEventStore();
                var useCase = new CreateEventUseCase(
                    store,
                    new IdempotencyPipeline(new StockTestIdempotencyStore()),
                    new GuidIdentifierGenerator(),
                    new StockTestClock(s_now));

                Result<Guid> first = await useCase.CreateAsync(draft, "key-1", s_owner, CancellationToken.None);
                Result<Guid> retry = await useCase.CreateAsync(draft, "key-1", s_owner, CancellationToken.None);

                Assert.Equal(first.Value, retry.Value);
                NewEventRecord record = Assert.Single(store.Created);
                Assert.Equal(EventLocationCodePolicy.ForEvent(first.Value), record.LocationCode);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CreateAsync_AnyInvalidDateRange_StoresNeitherAnEventNorALocationAsync()
    {
        await Gen.Select(s_genValidDraft, Gen.Int[1, 600]).SampleAsync(
            async sample =>
            {
                (EventDetailsDraft valid, int minutesBeforeStart) = sample;
                EventDetailsDraft invalid = valid with { End = valid.Start!.Value.AddMinutes(-minutesBeforeStart) };
                var store = new EventUseCaseTests.FakeEventStore();
                var useCase = new CreateEventUseCase(
                    store,
                    new IdempotencyPipeline(new StockTestIdempotencyStore()),
                    new GuidIdentifierGenerator(),
                    new StockTestClock(s_now));

                Result<Guid> result = await useCase.CreateAsync(invalid, "key-1", s_owner, CancellationToken.None);

                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Empty(store.Created);
            },
            iter: Iterations);
    }

    [Fact]
    public void ForEvent_AnyTwoEventIdentifiers_YieldTheSameCodeOnlyForTheSameIdentifier()
    {
        Gen.Guid.Select(Gen.Guid).Sample(
            pair =>
            {
                (Guid first, Guid second) = pair;
                string firstCode = EventLocationCodePolicy.ForEvent(first);
                return firstCode == EventLocationCodePolicy.ForEvent(first)
                    && (first == second || firstCode != EventLocationCodePolicy.ForEvent(second));
            },
            iter: Iterations);
    }
}
