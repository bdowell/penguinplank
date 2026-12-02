using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>
/// Unit tests for <see cref="WorkflowTemplateUseCase"/> with a hand-written <see cref="IWorkflowStore"/> and an
/// in-memory <see cref="IIdempotencyStore"/> (requirements 3.1, 3.2).
/// </summary>
public sealed class WorkflowTemplateUseCaseTests
{
    private const string Key = "key-1";

    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly DateTimeOffset s_now = new(2026, 5, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task CreateAsync_StaffActor_ReturnsForbiddenAndWritesNothingAsync()
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(NewRequest(), Key, s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(harness.Store.Inserted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task CreateAsync_MissingKey_ReturnsValidationAsync(string? key)
    {
        var harness = new Harness();

        Result<Guid> result = await harness.UseCase.CreateAsync(NewRequest(), key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Inserted);
    }

    [Fact]
    public async Task CreateAsync_NoStages_ReturnsValidationAsync()
    {
        var harness = new Harness();
        CreateWorkflowRequest request = NewRequest() with { Stages = [] };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Inserted);
    }

    [Fact]
    public async Task CreateAsync_ValidRequest_InsertsTrimmedStagesInOrderWithTimestampAsync()
    {
        var harness = new Harness();
        CreateWorkflowRequest request = NewRequest() with { Name = "  Boards  ", Description = "   " };

        Result<Guid> result = await harness.UseCase.CreateAsync(request, Key, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        NewWorkflowRecord record = Assert.Single(harness.Store.Inserted);
        Assert.Equal(result.Value, record.WorkflowId);
        Assert.Equal("Boards", record.Name);
        Assert.Null(record.Description);
        Assert.Equal(s_now, record.CreatedAtUtc);
        Assert.Equal(["Glue-up", "Cure"], record.Stages.Select(stage => stage.Name));
        Assert.Equal([0, 1], record.Stages.Select(stage => stage.SequenceOrder));
        Assert.Equal([0, 24], record.Stages.Select(stage => stage.ExpectedWaitHours));
        Assert.Equal(record.Stages.Count, record.Stages.Select(stage => stage.StageId).Distinct().Count());
    }

    [Fact]
    public async Task CreateAsync_RetryWithSameKeyAndPayload_InsertsOnceAndReplaysIdAsync()
    {
        var harness = new Harness();

        Result<Guid> first = await harness.UseCase.CreateAsync(NewRequest(), Key, s_owner, CancellationToken.None);
        Result<Guid> retry = await harness.UseCase.CreateAsync(NewRequest(), Key, s_owner, CancellationToken.None);

        Assert.Equal(first.Value, retry.Value);
        Assert.Single(harness.Store.Inserted);
    }

    [Fact]
    public async Task CreateAsync_SameKeyChangedPayload_ReturnsIdempotencyConflictAsync()
    {
        var harness = new Harness();
        await harness.UseCase.CreateAsync(NewRequest(), Key, s_owner, CancellationToken.None);

        Result<Guid> conflict = await harness.UseCase.CreateAsync(
            NewRequest() with { Name = "Other" },
            Key,
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, conflict.Error.Code);
        Assert.Single(harness.Store.Inserted);
    }

    [Fact]
    public async Task UpdateAsync_StaffActor_ReturnsForbiddenAsync()
    {
        var harness = new Harness();

        Result result = await harness.UseCase.UpdateAsync(EditRequest(Guid.NewGuid(), []), s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(harness.Store.Edits);
    }

    [Fact]
    public async Task UpdateAsync_UnreadableVersionToken_ReturnsStaleVersionAsync()
    {
        var harness = new Harness();
        UpdateWorkflowRequest request = EditRequest(Guid.NewGuid(), []) with { ExpectedVersion = "not-a-token" };

        Result result = await harness.UseCase.UpdateAsync(request, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.Edits);
    }

    [Fact]
    public async Task UpdateAsync_UnknownWorkflow_ReturnsNotFoundAsync()
    {
        var harness = new Harness();

        Result result = await harness.UseCase.UpdateAsync(EditRequest(Guid.NewGuid(), []), s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task UpdateAsync_StageFromAnotherWorkflow_ReturnsValidationAsync()
    {
        var harness = new Harness();
        Guid workflowId = harness.Store.AddWorkflow([Guid.NewGuid()]);
        UpdateWorkflowRequest request = EditRequest(workflowId, [new WorkflowStageDraft(Guid.NewGuid(), "Other", null)]);

        Result result = await harness.UseCase.UpdateAsync(request, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Edits);
    }

    [Fact]
    public async Task UpdateAsync_ReorderOmitAndAdd_SendsPlanWithIdentitiesPreservedAsync()
    {
        var harness = new Harness();
        Guid glue = Guid.NewGuid();
        Guid sand = Guid.NewGuid();
        Guid oil = Guid.NewGuid();
        Guid workflowId = harness.Store.AddWorkflow([glue, sand, oil]);
        UpdateWorkflowRequest request = EditRequest(
            workflowId,
            [new(oil, "Oiling", 8), new(null, " Cure ", 48), new(glue, "Glue-up", null)]);

        Result result = await harness.UseCase.UpdateAsync(request, s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        WorkflowEditRecord edit = Assert.Single(harness.Store.Edits);
        Assert.Equal(workflowId, edit.WorkflowId);
        Assert.Equal(s_now, edit.UpdatedAtUtc);
        Assert.Equal([oil, glue], edit.Stages.Where(stage => !stage.IsNew).Select(stage => stage.StageId));
        WorkflowStageWrite added = Assert.Single(edit.Stages, stage => stage.IsNew);
        Assert.Equal("Cure", added.Name);
        Assert.Equal(1, added.SequenceOrder);
        Assert.Equal([sand], edit.RetiredStageIds);
        Assert.True(ETag.TryParse(request.ExpectedVersion, out byte[] expectedVersion));
        Assert.Equal(expectedVersion, harness.Store.LastExpectedVersion);
    }

    [Fact]
    public async Task UpdateAsync_StoreReportsStale_ReturnsStaleVersionAsync()
    {
        var harness = new Harness();
        Guid glue = Guid.NewGuid();
        Guid workflowId = harness.Store.AddWorkflow([glue]);
        harness.Store.SaveOutcome = Result.Failure(ErrorCode.StaleVersion, "stale");

        Result result = await harness.UseCase.UpdateAsync(
            EditRequest(workflowId, [new WorkflowStageDraft(glue, "Glue-up", null)]),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
    }

    private static CreateWorkflowRequest NewRequest() =>
        new()
        {
            Name = "Boards",
            Stages = [new WorkflowStageDraft(null, "Glue-up", null), new WorkflowStageDraft(null, " Cure ", 24)],
        };

    private static UpdateWorkflowRequest EditRequest(Guid workflowId, IReadOnlyList<WorkflowStageDraft?> stages) =>
        new()
        {
            WorkflowId = workflowId,
            ExpectedVersion = ETag.Encode([0, 0, 0, 0, 0, 0, 0, 7]),
            Name = "Boards",
            Stages = stages.Count == 0 ? [new WorkflowStageDraft(null, "Only", null)] : stages,
        };

    private sealed class Harness
    {
        public Harness()
        {
            UseCase = new WorkflowTemplateUseCase(
                Store,
                new IdempotencyPipeline(IdempotencyStore),
                new SequentialIdentifierGenerator(),
                new FixedTimeProvider(s_now));
        }

        public FakeWorkflowStore Store { get; } = new();

        public InMemoryIdempotencyStore IdempotencyStore { get; } = new();

        public WorkflowTemplateUseCase UseCase { get; }
    }

    private sealed class FakeWorkflowStore : IWorkflowStore
    {
        private readonly Dictionary<Guid, IReadOnlyCollection<Guid>> _workflows = [];

        public List<NewWorkflowRecord> Inserted { get; } = [];

        public List<WorkflowEditRecord> Edits { get; } = [];

        public byte[]? LastExpectedVersion { get; private set; }

        public Result SaveOutcome { get; set; } = Result.Success();

        public Guid AddWorkflow(IReadOnlyCollection<Guid> stageIds)
        {
            Guid id = Guid.NewGuid();
            _workflows[id] = stageIds;
            return id;
        }

        public Task<IReadOnlyCollection<Guid>?> GetActiveStageIdsAsync(Guid workflowId, CancellationToken cancellationToken) =>
            Task.FromResult(_workflows.TryGetValue(workflowId, out IReadOnlyCollection<Guid>? ids) ? ids : null);

        public Task InsertAsync(NewWorkflowRecord record, CancellationToken cancellationToken)
        {
            Inserted.Add(record);
            return Task.CompletedTask;
        }

        public Task<Result> SaveEditAsync(WorkflowEditRecord record, byte[] expectedRowVersion, CancellationToken cancellationToken)
        {
            LastExpectedVersion = expectedRowVersion;
            if (SaveOutcome.IsSuccess)
            {
                Edits.Add(record);
            }

            return Task.FromResult(SaveOutcome);
        }
    }

    private sealed class SequentialIdentifierGenerator : IIdentifierGenerator
    {
        public Guid NewId() => Guid.NewGuid();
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
