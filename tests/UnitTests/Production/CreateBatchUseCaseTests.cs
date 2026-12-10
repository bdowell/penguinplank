using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>
/// Unit tests for <see cref="CreateBatchUseCase"/> with a hand-written <see cref="IProductionBatchStore"/> and an
/// in-memory <see cref="IIdempotencyStore"/> (requirements 3.3 to 3.8, 15.4).
/// </summary>
public sealed class CreateBatchUseCaseTests
{
    private const string Key = "key-1";
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly s_today = new(2026, 5, 1);

    [Fact]
    public async Task CreateAsync_StaffActor_ReturnsForbiddenAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CreateAsync_MissingKey_ReturnsValidationAsync(string? key)
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest(), key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_TargetEarlierThanExplicitPlannedStart_ReturnsValidationAsync()
    {
        var harness = new Harness();
        CreateBatchRequest request = harness.ValidRequest() with
        {
            PlannedStartDate = s_today.AddDays(10),
            TargetDate = s_today.AddDays(9),
        };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_NoPlannedStartAndTargetBeforeToday_ReturnsValidationAsync()
    {
        var harness = new Harness();
        CreateBatchRequest request = harness.ValidRequest() with { TargetDate = s_today.AddDays(-1) };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_NoLines_ReturnsValidationAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { Lines = [] },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_UnknownWorkflow_ReturnsNotFoundAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { WorkflowId = Guid.NewGuid() },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_InactiveWorkflow_ReturnsValidationAsync()
    {
        var harness = new Harness();
        harness.Workflow.ActiveFlag = false;

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_WorkflowWithOnlyRetiredStages_ReturnsValidationAsync()
    {
        var harness = new Harness();
        foreach (WorkflowStage stage in harness.Stages)
        {
            stage.SequenceOrder = WorkflowStage.RetiredSequenceOrder;
        }

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_ArchivedVariant_ReturnsArchivedRecordAndWritesNothingAsync()
    {
        var harness = new Harness();
        Guid archived = harness.AddVariant(isActive: false);

        Result<Guid> result = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { Lines = [new BatchLineDraft(harness.ActiveVariantId, 1), new BatchLineDraft(archived, 2)] },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.ArchivedRecord, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_UnknownVariant_ReturnsNotFoundAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { Lines = [new BatchLineDraft(Guid.NewGuid(), 1)] },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_SourceOrder_IsNormalizedAndStoredOnTheBatchAsync()
    {
        var harness = new Harness();
        Guid orderId = Guid.NewGuid();
        CreateBatchRequest request = harness.ValidRequest() with { SourceOrder = new BatchSourceOrder(" faire ", orderId, " PVS5XPKGAX ") };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(new BatchSourceOrder("Faire", orderId, "PVS5XPKGAX"), Assert.Single(harness.Store.Created).SourceOrder);
    }

    [Fact]
    public async Task CreateAsync_UnknownSourceChannel_ReturnsValidationAndWritesNothingAsync()
    {
        var harness = new Harness();
        CreateBatchRequest request = harness.ValidRequest() with { SourceOrder = new BatchSourceOrder("Amazon", null, "123") };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_ItemAlreadyInProgressForOrder_RejectsAndWritesNothingAsync()
    {
        var harness = new Harness();
        Guid orderId = Guid.NewGuid();
        harness.Store.InProgressByOrder[orderId] = [harness.ActiveVariantId];
        CreateBatchRequest request = harness.ValidRequest() with { SourceOrder = new BatchSourceOrder("Faire", orderId, "FA-1") };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.OrderItemInProduction, result.Error.Code);
        Assert.Contains("Faire order FA-1", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(harness.Store.Created);
        Assert.Equal([orderId], harness.Store.LockedOrders);
    }

    [Fact]
    public async Task CreateAsync_OtherItemInProgressForOrder_CreatesTheBatchAsync()
    {
        var harness = new Harness();
        Guid orderId = Guid.NewGuid();
        harness.Store.InProgressByOrder[orderId] = [Guid.NewGuid()];
        CreateBatchRequest request = harness.ValidRequest() with { SourceOrder = new BatchSourceOrder("Faire", orderId, "FA-1") };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Single(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_EventWithoutTargetDate_UsesTheEventDateAndMarksItAsync()
    {
        var harness = new Harness();
        Guid eventId = Guid.NewGuid();
        DateOnly eventDate = s_today.AddDays(20);
        harness.Store.Events[eventId] = new BatchEventFacts(eventId, "Spring Market", eventDate, "Accepted");
        CreateBatchRequest request = harness.ValidRequest() with { TargetDate = null, EventId = eventId };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewBatchRecord record = Assert.Single(harness.Store.Created);
        Assert.Equal((eventId, true), (record.EventId, record.TargetDateFromEvent));
        Assert.Equal(eventDate, LocalDateConverter.ToLocalDate(record.TargetDate, TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId)));
    }

    [Fact]
    public async Task CreateAsync_EventWithAnEnteredTargetDate_KeepsTheEnteredDeadlineAsync()
    {
        var harness = new Harness();
        Guid eventId = Guid.NewGuid();
        harness.Store.Events[eventId] = new BatchEventFacts(eventId, "Spring Market", s_today.AddDays(20), "Planned");

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest() with { EventId = eventId }, Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(Assert.Single(harness.Store.Created).TargetDateFromEvent);
    }

    [Theory]
    [InlineData("Canceled")]
    [InlineData("Closed")]
    public async Task CreateAsync_ClosedOrCanceledEvent_IsRefusedAsync(string status)
    {
        var harness = new Harness();
        Guid eventId = Guid.NewGuid();
        harness.Store.Events[eventId] = new BatchEventFacts(eventId, "Old Market", s_today, status);

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest() with { EventId = eventId }, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_EventAndCustomerOrder_IsRefusedAsync()
    {
        var harness = new Harness();
        Guid eventId = Guid.NewGuid();
        harness.Store.Events[eventId] = new BatchEventFacts(eventId, "Spring Market", s_today.AddDays(5), "Accepted");
        CreateBatchRequest request = harness.ValidRequest() with { EventId = eventId, SourceOrder = new BatchSourceOrder("Faire", Guid.NewGuid(), "FA-1") };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_NoSourceOrder_TakesNoOrderLockAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(harness.Store.LockedOrders);
    }

    [Fact]
    public async Task CreateAsync_ValidRequest_CapturesSnapshotAndStartsEveryLineAtFirstStageAsync()
    {
        var harness = new Harness();
        Guid secondVariant = harness.AddVariant(isActive: true);
        CreateBatchRequest request = harness.ValidRequest() with
        {
            TargetDate = s_today.AddDays(14),
            Priority = 5,
            Lines = [new BatchLineDraft(harness.ActiveVariantId, 3), new BatchLineDraft(secondVariant, 4)],
        };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewBatchRecord record = Assert.Single(harness.Store.Created);
        Assert.Equal(result.Value, record.BatchId);
        Assert.Equal(harness.Workflow.Id, record.WorkflowId);
        Assert.Equal(5, record.Priority);
        Assert.Equal(7, record.PlannedQuantity);
        Assert.Equal(harness.ActiveVariantId, record.RepresentativeVariantId);
        Assert.Equal(s_now, record.CreatedAtUtc);
        Assert.Equal(BatchCreationPolicy.InitialBatchStatus, record.Status);
        Assert.Equal(s_today.AddDays(14), DateOnly.FromDateTime(record.TargetDate.DateTime));

        WorkflowSnapshot snapshot = WorkflowSnapshotJson.Deserialize(record.WorkflowSnapshot);
        Guid firstStageId = harness.Stages.Single(stage => stage.SequenceOrder == 0).Id;
        Assert.Equal(["Glue-up", "Cure"], snapshot.Stages.Select(stage => stage.Name));
        Assert.Equal(firstStageId, snapshot.Stages[0].StageId);
        Assert.Equal(2, record.Lines.Count);
        Assert.All(record.Lines, line => Assert.Equal(firstStageId, line.InitialStageId));
        Assert.Equal([3, 4], record.Lines.Select(line => line.PlannedQuantity));
        Assert.Equal(record.Lines.Count, record.Lines.Select(line => line.LineId).Distinct().Count());
    }

    [Fact]
    public async Task CreateAsync_RetiredStageSkipped_FirstSnapshotStageIsFirstActiveStageAsync()
    {
        var harness = new Harness();
        harness.Stages[0].SequenceOrder = WorkflowStage.RetiredSequenceOrder;

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewBatchRecord record = Assert.Single(harness.Store.Created);
        Assert.Equal(harness.Stages[1].Id, record.Lines[0].InitialStageId);
    }

    [Fact]
    public async Task CreateAsync_SkippedOptionalFirstStage_LeavesItOutAndStartsAtTheNextStageAsync()
    {
        var harness = new Harness();
        harness.Stages[0].IsOptional = true;

        Result<Guid> result = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { SkippedStageIds = [harness.Stages[0].Id] },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewBatchRecord record = Assert.Single(harness.Store.Created);
        WorkflowSnapshot snapshot = WorkflowSnapshotJson.Deserialize(record.WorkflowSnapshot);
        Assert.Equal(["Cure"], snapshot.Stages.Select(stage => stage.Name));
        Assert.All(record.Lines, line => Assert.Equal(harness.Stages[1].Id, line.InitialStageId));
    }

    [Fact]
    public async Task CreateAsync_SkippedRequiredStage_ReturnsValidationAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { SkippedStageIds = [harness.Stages[1].Id] },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Contains("Cure", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_SameKeyDifferentSkippedStages_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        harness.Stages[0].IsOptional = true;
        await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_owner, CancellationToken.None);

        Result<Guid> conflict = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { SkippedStageIds = [harness.Stages[0].Id] },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, conflict.Error.Code);
        Assert.Single(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_OversizedSnapshot_ReturnsValidationAsync()
    {
        var harness = new Harness();
        harness.Stages[0].Name = new string('x', WorkflowSnapshotJson.MaximumLength);

        Result<Guid> result = await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_RetryWithSameKeyAndPayload_CreatesOnceAndReplaysIdAsync()
    {
        var harness = new Harness();
        CreateBatchRequest request = harness.ValidRequest();

        Result<Guid> first = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);
        Result<Guid> retry = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_RetryAfterVariantArchived_StillReplaysOriginalBatchAsync()
    {
        var harness = new Harness();
        CreateBatchRequest request = harness.ValidRequest();
        Result<Guid> first = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);
        harness.VariantFlags[harness.ActiveVariantId] = false;

        Result<Guid> retry = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_SameKeyChangedPayload_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        await harness.UseCase.CreateAsync(harness.ValidRequest(), Key, s_owner, CancellationToken.None);

        Result<Guid> conflict = await harness.UseCase.CreateAsync(
            harness.ValidRequest() with { Priority = 9 },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, conflict.Error.Code);
        Assert.Single(harness.Store.Created);
    }

    [Fact]
    public async Task CreateAsync_RetryOfRejectedRequest_ReplaysSameFailureAsync()
    {
        var harness = new Harness();
        harness.VariantFlags[harness.ActiveVariantId] = false;
        CreateBatchRequest request = harness.ValidRequest();

        Result<Guid> first = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);
        Result<Guid> retry = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.ArchivedRecord, first.Error.Code);
        Assert.Equal(ErrorCode.ArchivedRecord, retry.Error.Code);
        Assert.Empty(harness.Store.Created);
    }

    internal sealed class Harness
    {
        public Harness()
        {
            Workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = "Boards", ActiveFlag = true };
            Stages =
            [
                new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = Workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
                new WorkflowStage { Id = Guid.NewGuid(), ProductionWorkflowId = Workflow.Id, Name = "Cure", SequenceOrder = 1, ExpectedWaitHours = 24 },
            ];
            ActiveVariantId = AddVariant(isActive: true);
            Store = new FakeBatchStore(this);
            UseCase = new CreateBatchUseCase(
                Store,
                new IdempotencyPipeline(IdempotencyStore),
                new PassThroughRunner(),
                new SequentialIdentifierGenerator(),
                new FixedTimeProvider(s_now),
                TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId));
        }

        public ProductionWorkflow Workflow { get; }

        public List<WorkflowStage> Stages { get; }

        public Dictionary<Guid, bool> VariantFlags { get; } = [];

        public Guid ActiveVariantId { get; }

        public FakeBatchStore Store { get; }

        public InMemoryIdempotencyStore IdempotencyStore { get; } = new();

        public CreateBatchUseCase UseCase { get; }

        public Guid AddVariant(bool isActive)
        {
            Guid id = Guid.NewGuid();
            VariantFlags[id] = isActive;
            return id;
        }

        public CreateBatchRequest ValidRequest() =>
            new()
            {
                WorkflowId = Workflow.Id,
                TargetDate = s_today.AddDays(7),
                Priority = 2,
                Lines = [new BatchLineDraft(ActiveVariantId, 3)],
            };
    }

    internal sealed class FakeBatchStore : IProductionBatchStore
    {
        private readonly Harness _harness;

        public FakeBatchStore(Harness harness)
        {
            _harness = harness;
        }

        public List<NewBatchRecord> Created { get; } = [];

        public Task<WorkflowForStart?> GetWorkflowForStartAsync(Guid workflowId, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowForStart?>(
                workflowId == _harness.Workflow.Id ? new WorkflowForStart(_harness.Workflow, _harness.Stages) : null);

        public Task<IReadOnlyDictionary<Guid, bool>> GetVariantActiveFlagsAsync(
            IReadOnlyCollection<Guid> variantIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, bool>>(
                _harness.VariantFlags.Where(pair => variantIds.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value));

        public Task CreateBatchAsync(NewBatchRecord record, CancellationToken cancellationToken)
        {
            Created.Add(record);
            return Task.CompletedTask;
        }

        public Dictionary<Guid, BatchEventFacts> Events { get; } = [];

        public Task<BatchEventFacts?> GetEventAsync(Guid eventId, CancellationToken cancellationToken) =>
            Task.FromResult(Events.GetValueOrDefault(eventId));

        public Dictionary<Guid, HashSet<Guid>> InProgressByOrder { get; } = [];

        public List<Guid> LockedOrders { get; } = [];

        public Task<IReadOnlySet<Guid>> LockAndReadInProgressOrderVariantsAsync(Guid orderId, CancellationToken cancellationToken)
        {
            LockedOrders.Add(orderId);
            return Task.FromResult<IReadOnlySet<Guid>>(InProgressByOrder.TryGetValue(orderId, out HashSet<Guid>? variants) ? variants : []);
        }
    }

    internal sealed class PassThroughRunner : ITransactionRunner
    {
        public Task<Result<T>> RunAsync<T>(Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken) =>
            work(cancellationToken);
    }

    internal sealed class SequentialIdentifierGenerator : IIdentifierGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }

    internal sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _now;

        public FixedTimeProvider(DateTimeOffset now)
        {
            _now = now;
        }

        public override DateTimeOffset GetUtcNow() => _now;
    }

    internal sealed class InMemoryIdempotencyStore : IIdempotencyStore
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
