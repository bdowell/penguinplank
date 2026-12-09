using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.UnitTests.Production;

public sealed class UpdateBatchPlanUseCaseTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly Guid s_batch = Guid.NewGuid();
    private static readonly Guid s_event = Guid.NewGuid();
    private static readonly DateOnly s_eventDate = new(2026, 12, 19);

    [Fact]
    public async Task UpdateAsync_EventWithoutDeadline_SavesTheEventDateMarkedAsFromTheEventAsync()
    {
        var store = new Store();

        Result result = await new UpdateBatchPlanUseCase(store).UpdateAsync(s_batch, new UpdateBatchPlanRequest(s_event, null), "e", s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal((s_event, s_eventDate, true), store.Saved);
    }

    [Fact]
    public async Task UpdateAsync_EnteredDeadline_IsKeptSeparateFromTheEventDateAsync()
    {
        var store = new Store();
        DateOnly deadline = s_eventDate.AddDays(-3);

        await new UpdateBatchPlanUseCase(store).UpdateAsync(s_batch, new UpdateBatchPlanRequest(s_event, deadline), "e", s_owner, CancellationToken.None);

        Assert.Equal((s_event, deadline, false), store.Saved);
    }

    [Fact]
    public async Task UpdateAsync_UnlinkWithoutDeadline_AsksForADeadlineAsync()
    {
        var store = new Store();

        Result result = await new UpdateBatchPlanUseCase(store).UpdateAsync(s_batch, new UpdateBatchPlanRequest(null, null), "e", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task UpdateAsync_CustomerOrderBatch_CannotTakeAnEventAsync()
    {
        var store = new Store { Batch = new BatchPlanFacts(s_batch, "Planned", HasSourceOrder: true) };

        Result result = await new UpdateBatchPlanUseCase(store).UpdateAsync(s_batch, new UpdateBatchPlanRequest(s_event, null), "e", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Null(store.Saved);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Canceled")]
    public async Task UpdateAsync_ClosedBatch_IsRefusedAsync(string status)
    {
        var store = new Store { Batch = new BatchPlanFacts(s_batch, status, HasSourceOrder: false) };

        Result result = await new UpdateBatchPlanUseCase(store).UpdateAsync(s_batch, new UpdateBatchPlanRequest(null, s_eventDate), "e", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
    }

    [Fact]
    public async Task UpdateAsync_Staff_IsForbiddenAsync()
    {
        var store = new Store();

        Result result = await new UpdateBatchPlanUseCase(store).UpdateAsync(s_batch, new UpdateBatchPlanRequest(null, s_eventDate), "e", new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Null(store.Saved);
    }

    private sealed class Store : IBatchPlanStore
    {
        public BatchPlanFacts? Batch { get; init; } = new(s_batch, "Planned", HasSourceOrder: false);

        public (Guid? EventId, DateOnly Target, bool FromEvent)? Saved { get; private set; }

        public Task<BatchPlanFacts?> GetAsync(Guid batchId, CancellationToken cancellationToken) => Task.FromResult(Batch);

        public Task<BatchEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken) =>
            Task.FromResult<BatchEventFacts?>(eventId == s_event ? new BatchEventFacts(s_event, "Holiday Market", s_eventDate, "Accepted") : null);

        public Task<Result> SaveAsync(Guid batchId, string eTag, Guid? eventId, DateOnly targetDate, bool targetDateFromEvent, CancellationToken cancellationToken)
        {
            Saved = (eventId, targetDate, targetDateFromEvent);
            return Task.FromResult(Result.Success());
        }
    }
}
