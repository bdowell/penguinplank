using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace UnitTests.Production;

/// <summary>
/// Unit tests for <see cref="BatchLineProgressUseCase"/> with a hand-written <see cref="IBatchLineProgressStore"/>
/// (requirements 4.1 to 4.10).
/// </summary>
public sealed class BatchLineProgressUseCaseTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);

    [Fact]
    public async Task TransitionAsync_ValidStage_AppendsHistoryAndMovesLineAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand, note: "  ready  "),
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(harness.Sand, result.Value.CurrentStageId);
        Assert.Null(result.Value.WaitUntilUtc);
        StageChangeRecord entry = Assert.Single(harness.Store.Changes);
        Assert.Equal(harness.GlueUp, entry.PriorStageId);
        Assert.Equal(harness.Sand, entry.NewStageId);
        Assert.Equal(s_staff.UserId, entry.ActorUserId);
        Assert.Equal(harness.Clock.GetUtcNow(), entry.OccurredAtUtc);
        Assert.Equal("ready", entry.Note);
        Assert.Equal(StageHistoryEntryTypes.Transition, entry.EntryType);
        Assert.Null(entry.Reason);
        Assert.Equal(harness.Sand, harness.Store.Line.CurrentStageId);
    }

    [Fact]
    public async Task TransitionAsync_StageWithExpectedWait_RecordsWaitUntilAsEntryPlusWaitAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Cure),
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(harness.Clock.GetUtcNow().AddHours(24), result.Value.WaitUntilUtc);
        Assert.Equal(harness.Clock.GetUtcNow().AddHours(24), harness.Store.Line.WaitUntilUtc);
    }

    [Fact]
    public async Task TransitionAsync_StageOutsideSnapshot_RejectsAndLeavesLineUnchangedAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(Guid.NewGuid()),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
        Assert.Equal(harness.GlueUp, harness.Store.Line.CurrentStageId);
    }

    [Fact]
    public async Task TransitionAsync_MissingTarget_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand) with { TargetStageId = null },
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Fact]
    public async Task TransitionAsync_SameStage_ReturnsIllegalStateTransitionAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.GlueUp),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransitionAsync_StaleOrUnreadableToken_ReturnsStaleVersionAsync(bool unreadable)
    {
        var harness = new Harness();
        string token = unreadable ? "not-an-etag" : ETag.Encode(BitConverter.GetBytes(99L));

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand) with { ExpectedVersion = token },
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Fact]
    public async Task TransitionAsync_StoreReportsStale_ReturnsStaleVersionAsync()
    {
        var harness = new Harness();
        harness.Store.FailNextSaveAsStale = true;

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
    }

    [Fact]
    public async Task TransitionAsync_LineInOtherBatch_ReturnsNotFoundAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand) with { BatchId = Guid.NewGuid() },
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task TransitionAsync_SplitParent_ReturnsIllegalStateTransitionAsync()
    {
        var harness = new Harness();
        harness.Store.Line = harness.Store.Line with { Disposition = LineDispositions.Split };

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
    }

    [Fact]
    public async Task TransitionAsync_TooLongNote_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand, note: new string('n', StageHistory.MaximumTextLength + 1)),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Fact]
    public async Task TransitionAsync_WaitActiveAsStaff_ReturnsWaitPeriodActiveEvenWithReasonAsync()
    {
        var harness = new Harness();
        harness.PutLineInWait(TimeSpan.FromHours(5));

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand, overrideReason: "I need it now"),
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.WaitPeriodActive, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Fact]
    public async Task TransitionAsync_WaitActiveOwnerWithoutReason_ReturnsWaitPeriodActiveAsync()
    {
        var harness = new Harness();
        harness.PutLineInWait(TimeSpan.FromHours(5));

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.WaitPeriodActive, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TransitionAsync_WaitActiveOwnerBlankReason_ReturnsValidationAsync(string reason)
    {
        var harness = new Harness();
        harness.PutLineInWait(TimeSpan.FromHours(5));

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand, overrideReason: reason),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Fact]
    public async Task TransitionAsync_WaitActiveOwnerWithReason_ProceedsAndRecordsReasonAsync()
    {
        var harness = new Harness();
        harness.PutLineInWait(TimeSpan.FromHours(5));

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand, overrideReason: " glue is dry "),
            s_owner,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        StageChangeRecord entry = Assert.Single(harness.Store.Changes);
        Assert.Equal("glue is dry", entry.Reason);
        Assert.Equal(s_owner.UserId, entry.ActorUserId);
    }

    [Fact]
    public async Task TransitionAsync_WaitElapsed_ProceedsWithoutRecordingReasonAsync()
    {
        var harness = new Harness();
        harness.PutLineInWait(TimeSpan.FromHours(5));
        harness.Clock.Advance(TimeSpan.FromHours(5));

        Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
            harness.TransitionTo(harness.Sand, overrideReason: "unneeded"),
            s_owner,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(Assert.Single(harness.Store.Changes).Reason);
    }

    [Fact]
    public async Task SplitAsync_QuantitiesSumToParent_CreatesSublotsAndKeepsParentQuantityAsync()
    {
        var harness = new Harness();
        harness.PutLineInWait(TimeSpan.FromHours(5));

        Result<SplitLineResult> result = await harness.UseCase.SplitAsync(
            harness.Split(3, 7),
            s_staff,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([3, 7], result.Value.Sublots.Select(sublot => sublot.PlannedQuantity));
        SplitRecord split = Assert.Single(harness.Store.Splits);
        Assert.Equal(harness.Store.Line.LineId, split.ParentLineId);
        Assert.Equal(harness.GlueUp, split.CurrentStageId);
        Assert.Equal(harness.Store.Line.WaitUntilUtc, split.WaitUntilUtc);
        Assert.Equal(10, harness.Store.Line.PlannedQuantity);
        Assert.Equal(LineDispositions.Split, harness.Store.Line.Disposition);
    }

    [Theory]
    [InlineData(3, 6)]
    [InlineData(5, 6)]
    [InlineData(0, 10)]
    [InlineData(-1, 11)]
    public async Task SplitAsync_QuantitiesDoNotSumOrNotPositive_RejectsAndLeavesLineUnchangedAsync(int first, int second)
    {
        var harness = new Harness();

        Result<SplitLineResult> result = await harness.UseCase.SplitAsync(
            harness.Split(first, second),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Splits);
        Assert.Equal(BatchCreationPolicy.InitialLineDisposition, harness.Store.Line.Disposition);
    }

    [Fact]
    public async Task SplitAsync_NullQuantity_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<SplitLineResult> result = await harness.UseCase.SplitAsync(
            harness.Split(10) with { Quantities = [5, null] },
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task SplitAsync_AlreadySplit_ReturnsIllegalStateTransitionAsync()
    {
        var harness = new Harness();
        harness.Store.Line = harness.Store.Line with { Disposition = LineDispositions.Split };

        Result<SplitLineResult> result = await harness.UseCase.SplitAsync(
            harness.Split(4, 6),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.IllegalStateTransition, result.Error.Code);
    }

    [Fact]
    public async Task SplitAsync_StaleToken_ReturnsStaleVersionAsync()
    {
        var harness = new Harness();

        Result<SplitLineResult> result = await harness.UseCase.SplitAsync(
            harness.Split(4, 6) with { ExpectedVersion = ETag.Encode(BitConverter.GetBytes(99L)) },
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(harness.Store.Splits);
    }

    [Fact]
    public async Task CorrectAsync_StaffActor_ReturnsForbiddenAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.CorrectAsync(
            harness.Correction(harness.Sand, "typo"),
            s_staff,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task CorrectAsync_BlankReason_ReturnsValidationAsync(string? reason)
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.CorrectAsync(
            harness.Correction(harness.Sand, reason),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    [Fact]
    public async Task CorrectAsync_ValidReason_AppendsCorrectionEntryIgnoringActiveWaitAsync()
    {
        var harness = new Harness();
        harness.PutLineInWait(TimeSpan.FromHours(5));

        Result<LineProgressResult> result = await harness.UseCase.CorrectAsync(
            harness.Correction(harness.Cure, "  logged wrong stage "),
            s_owner,
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        StageChangeRecord entry = Assert.Single(harness.Store.Changes);
        Assert.Equal(StageHistoryEntryTypes.Correction, entry.EntryType);
        Assert.Equal("logged wrong stage", entry.Reason);
        Assert.Equal(harness.GlueUp, entry.PriorStageId);
        Assert.Equal(harness.Cure, entry.NewStageId);
        Assert.Equal(harness.Clock.GetUtcNow().AddHours(24), entry.WaitUntilUtc);
    }

    [Fact]
    public async Task CorrectAsync_StageOutsideSnapshot_ReturnsValidationAsync()
    {
        var harness = new Harness();

        Result<LineProgressResult> result = await harness.UseCase.CorrectAsync(
            harness.Correction(Guid.NewGuid(), "typo"),
            s_owner,
            CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(harness.Store.Changes);
    }

    internal sealed class Harness
    {
        public Harness()
        {
            GlueUp = Guid.NewGuid();
            Cure = Guid.NewGuid();
            Sand = Guid.NewGuid();
            Clock = new FakeTimeProvider(new DateTimeOffset(2026, 5, 1, 9, 0, 0, TimeSpan.Zero));
            var snapshot = new WorkflowSnapshot(
                Guid.NewGuid(),
                "Boards",
                [
                    new WorkflowSnapshotStage(GlueUp, "Glue-up", 0, 0),
                    new WorkflowSnapshotStage(Cure, "Cure", 1, 24),
                    new WorkflowSnapshotStage(Sand, "Sand", 2, 0),
                ]);
            Store = new FakeStore(
                BatchId,
                new BatchLineForProgress
                {
                    LineId = LineId,
                    PlannedQuantity = 10,
                    VariantId = Guid.NewGuid(),
                    CurrentStageId = GlueUp,
                    Disposition = BatchCreationPolicy.InitialLineDisposition,
                    WaitUntilUtc = null,
                    RowVersion = BitConverter.GetBytes(1L),
                    WorkflowSnapshot = WorkflowSnapshotJson.Serialize(snapshot),
                });
            UseCase = new BatchLineProgressUseCase(Store, new GuidGenerator(), Clock);
        }

        public Guid BatchId { get; } = Guid.NewGuid();

        public Guid LineId { get; } = Guid.NewGuid();

        public Guid GlueUp { get; }

        public Guid Cure { get; }

        public Guid Sand { get; }

        public FakeTimeProvider Clock { get; }

        public FakeStore Store { get; }

        public BatchLineProgressUseCase UseCase { get; }

        public void PutLineInWait(TimeSpan remaining) =>
            Store.Line = Store.Line with { WaitUntilUtc = Clock.GetUtcNow() + remaining };

        public StageTransitionRequest TransitionTo(Guid stageId, string? note = null, string? overrideReason = null) =>
            new()
            {
                BatchId = BatchId,
                LineId = LineId,
                ExpectedVersion = ETag.Encode(Store.Line.RowVersion),
                TargetStageId = stageId,
                Note = note,
                WaitOverrideReason = overrideReason,
            };

        public StageCorrectionRequest Correction(Guid stageId, string? reason) =>
            new()
            {
                BatchId = BatchId,
                LineId = LineId,
                ExpectedVersion = ETag.Encode(Store.Line.RowVersion),
                TargetStageId = stageId,
                Reason = reason,
            };

        public SplitLineRequest Split(params int?[] quantities) =>
            new()
            {
                BatchId = BatchId,
                LineId = LineId,
                ExpectedVersion = ETag.Encode(Store.Line.RowVersion),
                Quantities = quantities,
            };
    }

    internal sealed class FakeStore : IBatchLineProgressStore
    {
        private readonly Guid _batchId;
        private long _version = 1;

        public FakeStore(Guid batchId, BatchLineForProgress line)
        {
            _batchId = batchId;
            Line = line;
        }

        public BatchLineForProgress Line { get; set; }

        public bool FailNextSaveAsStale { get; set; }

        public List<StageChangeRecord> Changes { get; } = [];

        public List<SplitRecord> Splits { get; } = [];

        public Task<BatchLineForProgress?> GetLineAsync(Guid batchId, Guid lineId, CancellationToken cancellationToken) =>
            Task.FromResult<BatchLineForProgress?>(batchId == _batchId && lineId == Line.LineId ? Line : null);

        public Task<Result<byte[]>> SaveStageChangeAsync(
            StageChangeRecord record,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            if (FailNextSaveAsStale)
            {
                return Task.FromResult(Result.Failure<byte[]>(ErrorCode.StaleVersion, "stale"));
            }

            Changes.Add(record);
            Line = Line with
            {
                CurrentStageId = record.NewStageId,
                WaitUntilUtc = record.WaitUntilUtc,
                RowVersion = BitConverter.GetBytes(++_version),
            };
            return Task.FromResult(Result.Success(Line.RowVersion));
        }

        public Task<Result<SavedSplit>> SaveSplitAsync(
            SplitRecord record,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            Splits.Add(record);
            Line = Line with { Disposition = LineDispositions.Split, RowVersion = BitConverter.GetBytes(++_version) };
            return Task.FromResult(Result.Success(new SavedSplit(
                Line.RowVersion,
                record.Sublots.ToDictionary(sublot => sublot.LineId, _ => BitConverter.GetBytes(1L)))));
        }
    }

    internal sealed class GuidGenerator : IIdentifierGenerator
    {
        public Guid NewId() => Guid.NewGuid();
    }
}
