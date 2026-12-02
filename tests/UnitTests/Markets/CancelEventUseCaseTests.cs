using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="CancelEventUseCase"/> and the Canceled path of <see cref="ChangeEventStatusUseCase"/>:
/// allocations are released, stock at the Event Location blocks the final status, and the status endpoint cannot
/// bypass those rules (requirements 8.9, 8.10).
/// </summary>
public sealed class CancelEventUseCaseTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly byte[] s_version = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly Guid s_eventId = Guid.NewGuid();

    private static EventStockLine Held(int quantity, string label = "Walnut tray") =>
        new()
        {
            VariantId = Guid.NewGuid(),
            Label = label,
            TrackingMode = TrackingMode.Quantity,
            Quantity = quantity,
            PieceIds = [],
        };

    [Fact]
    public async Task CancelAsync_NoStockAtTheEventLocation_ReleasesAllocationsAndSetsCanceledAsync()
    {
        var harness = new Harness(EventStatus.Accepted);

        Result<EventCancellationOutcome> result = await harness.Cancel("k1");

        Assert.True(result.Value.IsCanceled);
        Assert.Empty(result.Value.StockToReturn);
        Assert.Equal(1, harness.Stock.Released);
        (EventStatusChangeRecord change, byte[] expected) = Assert.Single(harness.Events.StatusChanges);
        Assert.Equal(EventStatus.Canceled, change.Status);
        Assert.Equal(s_version, expected);
    }

    [Fact]
    public async Task CancelAsync_StockRemainsAtTheEventLocation_ReleasesAllocationsListsTheStockAndKeepsTheStatusAsync()
    {
        var harness = new Harness(EventStatus.InProgress);
        harness.Stock.Stock.Add(Held(3));

        Result<EventCancellationOutcome> result = await harness.Cancel("k1");

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsCanceled);
        Assert.Equal(3, Assert.Single(result.Value.StockToReturn).Quantity);
        Assert.Equal(1, harness.Stock.Released);
        Assert.Empty(harness.Events.StatusChanges);
        Assert.Equal(1, harness.Runner.Committed);
    }

    [Fact]
    public async Task CancelAsync_AfterTheStockIsReturned_ReachesTheFinalStatusAsync()
    {
        var harness = new Harness(EventStatus.InProgress);
        harness.Stock.Stock.Add(Held(3));
        await harness.Cancel("k1");
        harness.Stock.Stock.Clear();

        Result<EventCancellationOutcome> second = await harness.Cancel("k2");

        Assert.True(second.Value.IsCanceled);
        Assert.Equal(EventStatus.Canceled, Assert.Single(harness.Events.StatusChanges).Record.Status);
    }

    [Theory]
    [InlineData(EventStatus.Closed)]
    [InlineData(EventStatus.Canceled)]
    public async Task CancelAsync_FinalEvent_IsRefusedWithoutReleasingAnythingAsync(EventStatus status)
    {
        var harness = new Harness(status);

        Result<EventCancellationOutcome> result = await harness.Cancel("k1");

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
        Assert.Equal(0, harness.Stock.Released);
        Assert.Empty(harness.Events.StatusChanges);
        Assert.Equal(1, harness.Runner.RolledBack);
    }

    [Fact]
    public async Task CancelAsync_ReleaseFailsBecauseAPackRanConcurrently_ReturnsStaleVersionAndKeepsTheStatusAsync()
    {
        var harness = new Harness(EventStatus.Accepted);
        harness.Stock.ReleaseFailure = ErrorCode.StaleVersion;

        Result<EventCancellationOutcome> result = await harness.Cancel("k1");

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Events.StatusChanges);
    }

    [Fact]
    public async Task CancelAsync_RetryOfACanceledEvent_ReplaysTheOriginalResultAsync()
    {
        var harness = new Harness(EventStatus.Accepted);
        await harness.Cancel("k1");

        Result<EventCancellationOutcome> retry = await harness.Cancel("k1");

        Assert.True(retry.Value.IsCanceled);
        Assert.Single(harness.Events.StatusChanges);
        Assert.Equal(1, harness.Stock.Released);
    }

    [Fact]
    public async Task CancelAsync_MissingKeyEmptyEventOrUnknownEvent_IsRefusedAsync()
    {
        var harness = new Harness(EventStatus.Accepted);

        Result<EventCancellationOutcome> noKey = await harness.Cancel(null);
        Result<EventCancellationOutcome> empty = await harness.UseCase.CancelAsync(
            new CancelEventRequest(Guid.Empty),
            "k1",
            s_owner,
            CancellationToken.None);
        harness.Stock.Context = null;
        Result<EventCancellationOutcome> unknown = await harness.Cancel("k2");

        Assert.Equal(ErrorCode.Validation, noKey.Error.Code);
        Assert.Equal(ErrorCode.Validation, empty.Error.Code);
        Assert.Equal(ErrorCode.NotFound, unknown.Error.Code);
    }

    [Fact]
    public async Task ChangeAsync_CanceledWithStockAtTheEventLocation_CannotBypassTheCancelRulesAsync()
    {
        var harness = new Harness(EventStatus.InProgress);
        harness.Stock.Stock.Add(Held(2, "Maple board"));

        Result<byte[]> result = await harness.ChangeStatus("Canceled", ETag.Encode(s_version));

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
        Assert.Contains("2 x Maple board", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(harness.Events.StatusChanges);
        Assert.Equal(1, harness.Stock.Released);
    }

    [Fact]
    public async Task ChangeAsync_CanceledWithNothingToReturn_ReleasesAllocationsAndCancelsAsync()
    {
        var harness = new Harness(EventStatus.Accepted);

        Result<byte[]> result = await harness.ChangeStatus("Canceled", ETag.Encode(s_version));

        Assert.True(result.IsSuccess);
        Assert.Equal(1, harness.Stock.Released);
        Assert.Equal(EventStatus.Canceled, Assert.Single(harness.Events.StatusChanges).Record.Status);
    }

    [Fact]
    public async Task ChangeAsync_CanceledWithAStaleVersion_ReturnsStaleVersionAndReleasesNothingAsync()
    {
        var harness = new Harness(EventStatus.Accepted);

        Result<byte[]> result = await harness.ChangeStatus("Canceled", ETag.Encode([9, 9, 9, 9, 9, 9, 9, 9]));

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Equal(0, harness.Stock.Released);
        Assert.Empty(harness.Events.StatusChanges);
    }

    private sealed class Harness
    {
        public Harness(EventStatus status)
        {
            Stock.Context = new EventStockContext(status, s_version, Guid.NewGuid(), Guid.NewGuid());
            var clock = new StockTestClock(s_now);
            UseCase = new CancelEventUseCase(
                Events,
                Stock,
                Runner,
                new IdempotencyPipeline(new StockTestIdempotencyStore()),
                clock);
            StatusUseCase = new ChangeEventStatusUseCase(Events, UseCase, clock);
        }

        public FakeEventStatusStore Events { get; } = new();

        public FakeEventStockStore Stock { get; } = new();

        public RollbackRecordingRunner Runner { get; } = new();

        public CancelEventUseCase UseCase { get; }

        public ChangeEventStatusUseCase StatusUseCase { get; }

        public Task<Result<EventCancellationOutcome>> Cancel(string? key) =>
            UseCase.CancelAsync(new CancelEventRequest(s_eventId), key, s_owner, CancellationToken.None);

        public Task<Result<byte[]>> ChangeStatus(string status, string version) =>
            StatusUseCase.ChangeAsync(new ChangeEventStatusRequest(s_eventId, version, status), s_owner, CancellationToken.None);
    }
}
