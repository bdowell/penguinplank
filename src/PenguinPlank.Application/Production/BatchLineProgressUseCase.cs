using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Moves batch lines and sublots through the stages of their batch's workflow snapshot, splits a line into
/// sublots, and lets an Owner correct a stage (requirements 4.1 to 4.10).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The request shape and the actor's role come first and read nothing. The use case
/// then loads the line, compares the caller's <c>If-Match</c> token with the stored row version (a stale token
/// is refused before any other rule, requirement 4.3), checks the stage against the snapshot (requirement 4.2),
/// and finally the wait rule. The save repeats the version check under the database's own condition, so a write
/// that races this one is also refused. A refused request changes nothing.
/// </para>
/// <para>
/// <b>Waits.</b> Entering a stage with an expected wait records <c>WaitUntilUtc</c> as the entry instant plus
/// that wait (requirement 4.7). A transition before that instant is refused with
/// <see cref="ErrorCode.WaitPeriodActive"/> unless an Owner supplies a non-blank override reason, which is stored
/// with the history entry (requirements 4.8, 4.9). A correction is an Owner fix of a recording error and is not
/// held by the wait; it restarts the wait of the stage it names.
/// </para>
/// <para>
/// <b>Splits.</b> The sublots take the parent's stage, wait and variant, and link to the parent. The parent keeps
/// its planned quantity (requirement 4.6) and is marked <see cref="LineDispositions.Split"/>, so only the sublots
/// move on and the quantity is never counted twice.
/// </para>
/// <para>
/// <b>History.</b> Every change appends a <see cref="StageHistory"/> row. Rows are never updated, so a correction
/// leaves every earlier entry unchanged (requirement 4.10). The use case writes no stock.
/// </para>
/// </remarks>
public sealed class BatchLineProgressUseCase
{
    private readonly IBatchLineProgressStore _store;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">The persistence boundary.</param>
    /// <param name="identifierGenerator">Assigns identifiers to new history entries and sublots.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public BatchLineProgressUseCase(
        IBatchLineProgressStore store,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Moves a line or sublot to another stage of its batch's snapshot.</summary>
    /// <param name="request">The transition inputs and the version they must match.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The line's new state, or a typed failure: <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>,
    /// <see cref="ErrorCode.StaleVersion"/>, <see cref="ErrorCode.IllegalStateTransition"/>, or
    /// <see cref="ErrorCode.WaitPeriodActive"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<LineProgressResult>> TransitionAsync(
        StageTransitionRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result shape = ValidateTarget(request.TargetStageId);
        if (shape.IsSuccess && request.Note is { Length: > StageHistory.MaximumTextLength })
        {
            shape = TextTooLong("The note");
        }

        if (shape.IsSuccess && request.WaitOverrideReason is { Length: > StageHistory.MaximumTextLength })
        {
            shape = TextTooLong("The override reason");
        }

        if (shape.IsFailure)
        {
            return Result.Failure<LineProgressResult>(shape.Error);
        }

        Result<LoadedLine> loaded = await LoadAsync(
            request.BatchId,
            request.LineId,
            request.ExpectedVersion,
            // ValidateTarget succeeded above, so the target stage is present.
            request.TargetStageId!.Value,
            cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<LineProgressResult>(loaded.Error);
        }

        BatchLineForProgress line = loaded.Value.Line;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool ownerOverride = actor.Role == Role.Owner && request.WaitOverrideReason is not null;
        Result waitDecision = WaitUntilPolicy.ValidateTransitionAllowed(
            now,
            line.WaitUntilUtc,
            ownerOverride,
            request.WaitOverrideReason);
        if (waitDecision.IsFailure)
        {
            return Result.Failure<LineProgressResult>(waitDecision.Error);
        }

        bool waitWasActive = line.WaitUntilUtc is { } waitUntil && now < waitUntil;
        var record = new StageChangeRecord
        {
            LineId = line.LineId,
            HistoryId = _identifierGenerator.NewId(),
            PriorStageId = line.CurrentStageId,
            NewStageId = loaded.Value.Target.StageId,
            OccurredAtUtc = now,
            WaitUntilUtc = CalculateWaitUntil(now, loaded.Value.Target),
            ActorUserId = actor.UserId,
            EntryType = StageHistoryEntryTypes.Transition,
            Note = NormalizeText(request.Note),
            // WaitUntilPolicy allows a move during an active wait only with an override reason.
            Reason = waitWasActive ? request.WaitOverrideReason!.Trim() : null,
        };

        return await SaveStageChangeAsync(record, loaded.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Corrects the stage of a line or sublot, as an Owner, keeping all earlier history.</summary>
    /// <param name="request">The correction inputs and the version they must match.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The line's new state, or a typed failure: <see cref="ErrorCode.Forbidden"/> for a non-Owner,
    /// <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.StaleVersion"/>, or
    /// <see cref="ErrorCode.IllegalStateTransition"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<LineProgressResult>> CorrectAsync(
        StageCorrectionRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<LineProgressResult>(ErrorCode.Forbidden, "Only an Owner can correct a stage.");
        }

        Result shape = ValidateTarget(request.TargetStageId);
        if (shape.IsSuccess && string.IsNullOrWhiteSpace(request.Reason))
        {
            shape = Result.Failure(ErrorCode.Validation, "A reason is required to correct a stage.");
        }

        // A blank reason already failed shape, so the reason is present when shape succeeds.
        if (shape.IsSuccess && request.Reason!.Length > StageHistory.MaximumTextLength)
        {
            shape = TextTooLong("The correction reason");
        }

        if (shape.IsFailure)
        {
            return Result.Failure<LineProgressResult>(shape.Error);
        }

        Result<LoadedLine> loaded = await LoadAsync(
            request.BatchId,
            request.LineId,
            request.ExpectedVersion,
            // ValidateTarget succeeded above, so the target stage is present.
            request.TargetStageId!.Value,
            cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<LineProgressResult>(loaded.Error);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        var record = new StageChangeRecord
        {
            LineId = loaded.Value.Line.LineId,
            HistoryId = _identifierGenerator.NewId(),
            PriorStageId = loaded.Value.Line.CurrentStageId,
            NewStageId = loaded.Value.Target.StageId,
            OccurredAtUtc = now,
            WaitUntilUtc = CalculateWaitUntil(now, loaded.Value.Target),
            ActorUserId = actor.UserId,
            EntryType = StageHistoryEntryTypes.Correction,
            Note = null,
            // The shape checks above rejected a blank reason.
            Reason = request.Reason!.Trim(),
        };

        return await SaveStageChangeAsync(record, loaded.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Splits a line into sublots whose quantities add up to the line's quantity.</summary>
    /// <param name="request">The split inputs and the version of the line being split.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The created sublots, or a typed failure: <see cref="ErrorCode.Validation"/>, <see cref="ErrorCode.NotFound"/>,
    /// <see cref="ErrorCode.StaleVersion"/>, or <see cref="ErrorCode.IllegalStateTransition"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<SplitLineResult>> SplitAsync(
        SplitLineRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (request.Quantities is null || request.Quantities.Any(static quantity => quantity is null))
        {
            return Result.Failure<SplitLineResult>(ErrorCode.Validation, "A split requires a whole quantity for every sublot.");
        }

        if (request.Quantities.Count > BatchCreationPolicy.MaximumLineCount)
        {
            return Result.Failure<SplitLineResult>(
                ErrorCode.Validation,
                $"A split can create at most {BatchCreationPolicy.MaximumLineCount} sublots.");
        }

        Result<(BatchLineForProgress Line, byte[] RowVersion)> loaded = await LoadOpenLineAsync(
            request.BatchId,
            request.LineId,
            request.ExpectedVersion,
            cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<SplitLineResult>(loaded.Error);
        }

        BatchLineForProgress line = loaded.Value.Line;
        // A null quantity was rejected at the start of this method.
        int[] quantities = [.. request.Quantities.Select(static quantity => quantity!.Value)];
        Result quantityCheck = SublotSplitPolicy.ValidateQuantitiesSumToParent(line.PlannedQuantity, quantities);
        if (quantityCheck.IsFailure)
        {
            return Result.Failure<SplitLineResult>(quantityCheck.Error);
        }

        var record = new SplitRecord
        {
            ParentLineId = line.LineId,
            BatchId = request.BatchId,
            VariantId = line.VariantId,
            CurrentStageId = line.CurrentStageId,
            WaitUntilUtc = line.WaitUntilUtc,
            OccurredAtUtc = _timeProvider.GetUtcNow(),
            Sublots = [.. quantities.Select(quantity => new NewSublotRecord(_identifierGenerator.NewId(), quantity))],
        };

        Result<SavedSplit> saved = await _store
            .SaveSplitAsync(record, loaded.Value.RowVersion, cancellationToken)
            .ConfigureAwait(false);
        if (saved.IsFailure)
        {
            return Result.Failure<SplitLineResult>(saved.Error);
        }

        return Result.Success(new SplitLineResult(
            line.LineId,
            ETag.Encode(saved.Value.ParentRowVersion),
            [.. record.Sublots.Select(sublot => new SublotResult(
                sublot.LineId,
                sublot.Quantity,
                ETag.Encode(saved.Value.SublotRowVersions[sublot.LineId])))]));
    }

    private static Result ValidateTarget(Guid? targetStageId) =>
        targetStageId is null || targetStageId.Value == Guid.Empty
            ? Result.Failure(ErrorCode.Validation, "The stage to move to is required.")
            : Result.Success();

    private static Result TextTooLong(string subject) =>
        Result.Failure(
            ErrorCode.Validation,
            $"{subject} must be at most {StageHistory.MaximumTextLength} characters.");

    private static string? NormalizeText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static DateTimeOffset? CalculateWaitUntil(DateTimeOffset enteredAtUtc, WorkflowSnapshotStage stage) =>
        stage.ExpectedWaitHours > 0 ? WaitUntilPolicy.Calculate(enteredAtUtc, stage.ExpectedWaitHours) : null;

    private async Task<Result<LineProgressResult>> SaveStageChangeAsync(
        StageChangeRecord record,
        LoadedLine loaded,
        CancellationToken cancellationToken)
    {
        Result<byte[]> saved = await _store
            .SaveStageChangeAsync(record, loaded.RowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure
            ? Result.Failure<LineProgressResult>(saved.Error)
            : Result.Success(new LineProgressResult(
                record.LineId,
                record.NewStageId,
                record.WaitUntilUtc,
                ETag.Encode(saved.Value)));
    }

    private async Task<Result<(BatchLineForProgress Line, byte[] RowVersion)>> LoadOpenLineAsync(
        Guid batchId,
        Guid lineId,
        string? expectedVersion,
        CancellationToken cancellationToken)
    {
        if (!ETag.TryParse(expectedVersion, out byte[] expectedRowVersion))
        {
            return Result.Failure<(BatchLineForProgress, byte[])>(ErrorCode.StaleVersion, StaleMessage);
        }

        BatchLineForProgress? line = await _store
            .GetLineAsync(batchId, lineId, cancellationToken)
            .ConfigureAwait(false);
        if (line is null)
        {
            return Result.Failure<(BatchLineForProgress, byte[])>(ErrorCode.NotFound, "The batch line does not exist.");
        }

        if (!ETag.Matches(line.RowVersion, expectedRowVersion))
        {
            return Result.Failure<(BatchLineForProgress, byte[])>(ErrorCode.StaleVersion, StaleMessage);
        }

        return string.Equals(line.Disposition, BatchCreationPolicy.InitialLineDisposition, StringComparison.Ordinal)
            ? Result.Success((line, expectedRowVersion))
            : Result.Failure<(BatchLineForProgress, byte[])>(
                ErrorCode.IllegalStateTransition,
                $"A line that is {line.Disposition ?? "not in progress"} cannot change stage or be split.");
    }

    private async Task<Result<LoadedLine>> LoadAsync(
        Guid batchId,
        Guid lineId,
        string? expectedVersion,
        Guid targetStageId,
        CancellationToken cancellationToken)
    {
        Result<(BatchLineForProgress Line, byte[] RowVersion)> open = await LoadOpenLineAsync(
            batchId,
            lineId,
            expectedVersion,
            cancellationToken).ConfigureAwait(false);
        if (open.IsFailure)
        {
            return Result.Failure<LoadedLine>(open.Error);
        }

        BatchLineForProgress line = open.Value.Line;
        if (string.IsNullOrWhiteSpace(line.WorkflowSnapshot))
        {
            return Result.Failure<LoadedLine>(
                ErrorCode.IllegalStateTransition,
                "The batch has no workflow snapshot, so its lines cannot change stage.");
        }

        WorkflowSnapshot snapshot = WorkflowSnapshotJson.Deserialize(line.WorkflowSnapshot);
        Result inSnapshot = WorkflowSnapshotPolicy.ValidateStageInSnapshot(snapshot, targetStageId);
        if (inSnapshot.IsFailure)
        {
            return Result.Failure<LoadedLine>(inSnapshot.Error);
        }

        if (line.CurrentStageId == targetStageId)
        {
            return Result.Failure<LoadedLine>(ErrorCode.IllegalStateTransition, "The line is already at that stage.");
        }

        WorkflowSnapshotStage target = snapshot.Stages.Single(stage => stage.StageId == targetStageId);
        return Result.Success(new LoadedLine(line, open.Value.RowVersion, target));
    }

    private const string StaleMessage =
        "The record was changed by someone else since you loaded it. Refresh to see the latest version and reapply your changes.";

    private sealed record LoadedLine(BatchLineForProgress Line, byte[] RowVersion, WorkflowSnapshotStage Target);
}
