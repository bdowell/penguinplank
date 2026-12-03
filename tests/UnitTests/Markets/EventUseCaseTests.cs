using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Markets;

/// <summary>
/// Unit tests for <see cref="CreateEventUseCase"/>, <see cref="EditEventUseCase"/> and
/// <see cref="ChangeEventStatusUseCase"/> with a hand-written <see cref="IEventStore"/> and an in-memory
/// <see cref="IIdempotencyStore"/> (requirements 6.1 to 6.7, 15.4).
/// </summary>
public sealed class EventUseCaseTests
{
    private const string Key = "key-1";

    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);

    private static EventDetailsDraft ValidDraft() => new(
        "Spring Market",
        "Pier 39",
        null,
        "America/Los_Angeles",
        new DateTime(2026, 5, 2, 9, 0, 0),
        new DateTime(2026, 5, 2, 17, 0, 0),
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        "public text");

    [Fact]
    public async Task CreateAsync_StaffActor_ReturnsForbiddenAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.Create.CreateAsync(ValidDraft(), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CreateAsync_MissingKey_ReturnsValidationAsync(string? key)
    {
        var harness = new Harness();

        Result<Guid> result = await harness.Create.CreateAsync(ValidDraft(), key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_EndBeforeStart_ReturnsValidationAndWritesNothingAsync()
    {
        var harness = new Harness();
        EventDetailsDraft draft = ValidDraft() with { End = new DateTime(2026, 5, 2, 8, 0, 0) };

        Result<Guid> result = await harness.Create.CreateAsync(draft, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_ValidDraft_CreatesPlannedEventWithDerivedLocationCodeAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.Create.CreateAsync(ValidDraft(), Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewEventRecord record = Assert.Single(harness.Store.Created);
        Assert.Equal(result.Value, record.EventId);
        Assert.Equal(EventStatus.Planned, record.Status);
        Assert.Equal(EventLocationCodePolicy.ForEvent(result.Value), record.LocationCode);
        Assert.NotEqual(record.EventId, record.LocationId);
        Assert.Equal(s_now, record.CreatedAtUtc);
        Assert.Equal("public text", record.Details.PublicDescription);
        Assert.Null(record.Details.InternalDescription);
    }

    [Fact]
    public async Task CreateAsync_RetryWithSameKeyAndBody_ReturnsSameIdAndCreatesOneAsync()
    {
        var harness = new Harness();

        Result<Guid> first = await harness.Create.CreateAsync(ValidDraft(), Key, s_owner, CancellationToken.None);
        Result<Guid> retry = await harness.Create.CreateAsync(ValidDraft(), Key, s_owner, CancellationToken.None);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_SameKeyDifferentBody_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        await harness.Create.CreateAsync(ValidDraft(), Key, s_owner, CancellationToken.None);

        Result<Guid> result = await harness.Create.CreateAsync(
            ValidDraft() with { Name = "Other" },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, result.Error.Code);
        Assert.Single(harness.Store.Created);
    }

    [Fact]
    public async Task EditAsync_StaffActor_ReturnsForbiddenAsync()
    {
        var harness = new Harness();

        Result<byte[]> result = await harness.Edit.EditAsync(
            new EditEventRequest(Guid.NewGuid(), ETag.Encode([1]), ValidDraft()),
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(harness.Store.Edits);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not base64 !!")]
    [InlineData("*")]
    public async Task EditAsync_UnreadableVersion_ReturnsStaleVersionAsync(string? ifMatch)
    {
        var harness = new Harness();

        Result<byte[]> result = await harness.Edit.EditAsync(
            new EditEventRequest(Guid.NewGuid(), ifMatch, ValidDraft()),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.Edits);
    }

    [Fact]
    public async Task EditAsync_InvalidDates_ReturnsValidationAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<byte[]> result = await harness.Edit.EditAsync(
            new EditEventRequest(Guid.NewGuid(), ETag.Encode([1]), ValidDraft() with { LoadOut = new DateTime(2026, 5, 2, 10, 0, 0) }),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Edits);
    }

    [Fact]
    public async Task EditAsync_ValidRequest_PassesExpectedVersionToStoreAsync()
    {
        var harness = new Harness();
        var eventId = Guid.NewGuid();
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];

        Result<byte[]> result = await harness.Edit.EditAsync(
            new EditEventRequest(eventId, ETag.Encode(version), ValidDraft()),
            s_owner,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        (EventEditRecord record, byte[] expected) = Assert.Single(harness.Store.Edits);
        Assert.Equal(eventId, record.EventId);
        Assert.Equal(version, expected);
        Assert.Equal(s_now, record.UpdatedAtUtc);
    }

    [Fact]
    public async Task EditAsync_StoreReportsStale_ReturnsStaleVersionAsync()
    {
        var harness = new Harness { Store = { SaveFailure = ErrorCode.StaleVersion } };

        Result<byte[]> result = await harness.Edit.EditAsync(
            new EditEventRequest(Guid.NewGuid(), ETag.Encode([1]), ValidDraft()),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
    }

    [Fact]
    public async Task ChangeAsync_LegalTransition_SavesNewStatusAsync()
    {
        var harness = new Harness();
        var eventId = Guid.NewGuid();
        byte[] version = [9, 9, 9, 9, 9, 9, 9, 9];
        harness.Store.Snapshot = new EventStatusSnapshot(EventStatus.Planned, version);

        Result<byte[]> result = await harness.Status.ChangeAsync(
            new ChangeEventStatusRequest(eventId, ETag.Encode(version), "Applied"),
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        (EventStatusChangeRecord record, _) = Assert.Single(harness.Store.StatusChanges);
        Assert.Equal(EventStatus.Applied, record.Status);
        Assert.Equal(eventId, record.EventId);
    }

    [Theory]
    [InlineData(EventStatus.Planned, "InProgress")]
    [InlineData(EventStatus.Planned, "Planned")]
    [InlineData(EventStatus.Closed, "Planned")]
    [InlineData(EventStatus.Canceled, "Accepted")]
    [InlineData(EventStatus.Accepted, "Closed")]
    public async Task ChangeAsync_IllegalTransition_ReturnsIllegalStateTransitionAndSavesNothingAsync(
        EventStatus current,
        string requested)
    {
        var harness = new Harness();
        byte[] version = [1, 1, 1, 1, 1, 1, 1, 1];
        harness.Store.Snapshot = new EventStatusSnapshot(current, version);

        Result<byte[]> result = await harness.Status.ChangeAsync(
            new ChangeEventStatusRequest(Guid.NewGuid(), ETag.Encode(version), requested),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
        Assert.Empty(harness.Store.StatusChanges);
    }

    [Fact]
    public async Task ChangeAsync_StaleVersionOnIllegalTransition_ReturnsStaleVersionFirstAsync()
    {
        var harness = new Harness();
        harness.Store.Snapshot = new EventStatusSnapshot(EventStatus.Closed, [2, 2, 2, 2, 2, 2, 2, 2]);

        Result<byte[]> result = await harness.Status.ChangeAsync(
            new ChangeEventStatusRequest(Guid.NewGuid(), ETag.Encode([1, 1, 1, 1, 1, 1, 1, 1]), "Planned"),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.StatusChanges);
    }

    [Fact]
    public async Task ChangeAsync_UnknownStatusName_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<byte[]> result = await harness.Status.ChangeAsync(
            new ChangeEventStatusRequest(Guid.NewGuid(), ETag.Encode([1]), "Archived"),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task ChangeAsync_UnknownEvent_ReturnsNotFoundAsync()
    {
        var harness = new Harness();

        Result<byte[]> result = await harness.Status.ChangeAsync(
            new ChangeEventStatusRequest(Guid.NewGuid(), ETag.Encode([1]), "Applied"),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    private sealed class Harness
    {
        public Harness()
        {
            var timeProvider = new FixedTimeProvider(s_now);
            var identifiers = new GuidIdentifierGenerator();
            Create = new CreateEventUseCase(Store, new IdempotencyPipeline(new InMemoryIdempotencyStore()), identifiers, timeProvider);
            Edit = new EditEventUseCase(Store, timeProvider);
            var cancel = new CancelEventUseCase(
                Store,
                new NoStockStore(),
                new PassThroughRunner(),
                new IdempotencyPipeline(new InMemoryIdempotencyStore()),
                timeProvider);
            Status = new ChangeEventStatusUseCase(Store, cancel, timeProvider);
        }

        public FakeEventStore Store { get; } = new();

        public CreateEventUseCase Create { get; }

        public EditEventUseCase Edit { get; }

        public ChangeEventStatusUseCase Status { get; }
    }

    internal sealed class FakeEventStore : IEventStore
    {
        public List<NewEventRecord> Created { get; } = [];

        public List<(EventEditRecord Record, byte[] Expected)> Edits { get; } = [];

        public List<(EventStatusChangeRecord Record, byte[] Expected)> StatusChanges { get; } = [];

        public EventStatusSnapshot? Snapshot { get; set; }

        public ErrorCode? SaveFailure { get; set; }

        public Task CreateEventAsync(NewEventRecord record, CancellationToken cancellationToken)
        {
            Created.Add(record);
            return Task.CompletedTask;
        }

        public Task<EventStatusSnapshot?> GetStatusSnapshotAsync(Guid eventId, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot);

        public Task<Result<byte[]>> SaveEditAsync(EventEditRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
        {
            if (SaveFailure is { } code)
            {
                return Task.FromResult(Result.Failure<byte[]>(code, "failed"));
            }

            Edits.Add((record, expectedRowVersion));
            return Task.FromResult(Result.Success<byte[]>([8, 7, 6, 5, 4, 3, 2, 1]));
        }

        public Task<Result<byte[]>> SaveStatusAsync(EventStatusChangeRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
        {
            StatusChanges.Add((record, expectedRowVersion));
            return Task.FromResult(Result.Success<byte[]>([8, 7, 6, 5, 4, 3, 2, 1]));
        }
    }

    // The status tests never request Canceled, so the cancel path is wired but holds no stock and no Event.
    private sealed class NoStockStore : IEventStockStore
    {
        public Task<EventStockContext?> GetContextAsync(Guid eventId, CancellationToken cancellationToken) =>
            Task.FromResult<EventStockContext?>(null);

        public Task<IReadOnlyList<EventStockLine>> ListStockAsync(Guid eventLocationId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EventStockLine>>([]);

        public Task<Result<int>> ReleaseUnfulfilledAllocationsAsync(
            Guid eventId,
            DateTimeOffset releasedAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success(0));
    }

    private sealed class PassThroughRunner : ITransactionRunner
    {
        public Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken) =>
            work(cancellationToken);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now)
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class InMemoryIdempotencyStore : IIdempotencyStore
    {
        private readonly Dictionary<string, (PayloadHash Hash, ResultRef? Result)> _records = new(StringComparer.Ordinal);

        public Task<IdempotencyOutcome> BeginAsync(
            IdempotencyKey key,
            Caller caller,
            Operation operation,
            PayloadHash payloadHash,
            CancellationToken cancellationToken)
        {
            if (_records.TryGetValue(key.Value, out (PayloadHash Hash, ResultRef? Result) existing))
            {
                return Task.FromResult(IdempotencyDecision.ForExisting(existing.Hash, payloadHash, existing.Result));
            }

            _records[key.Value] = (payloadHash, null);
            return Task.FromResult(IdempotencyOutcome.New);
        }

        public Task CompleteAsync(IdempotencyKey key, ResultRef result, CancellationToken cancellationToken)
        {
            _records[key.Value] = (_records[key.Value].Hash, result);
            return Task.CompletedTask;
        }
    }
}
