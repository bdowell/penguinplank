using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Completes a production batch: it dispositions every unit as Accepted, Rework or Scrap, turns accepted output
/// into pieces and a Receipt at the Workshop Location, and does so exactly once (requirements 5.1 to 5.14).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The idempotency key and the request shape come first and write nothing. Inside the
/// idempotency pipeline the use case loads the batch and refuses a batch that is already completed with
/// <see cref="ErrorCode.BatchAlreadyCompleted"/>, whatever key the earlier completion used (requirement 5.11).
/// It then validates the dispositions with <see cref="BatchCompletionPolicy"/>: every line and sublot carries a
/// disposition, the quantities add up (requirements 5.1, 5.2), a rework stage belongs to the snapshot, and scrap
/// has a reason. A rejected completion changes nothing. A failure is recorded under the key, so a retry of that
/// request returns the same failure and a corrected request needs a new key.
/// </para>
/// <para>
/// <b>Atomicity.</b> The work runs in one <see cref="ITransactionRunner"/> transaction. The batch and line
/// changes, the stage history of returned rework, and the new pieces are saved first. Then
/// <see cref="IStockCommandService.ReceiveAsync"/> joins the open transaction and records one Receipt movement
/// with one line per piece (serialized variants) or one line per variant and batch line (quantity-tracked
/// variants). Any failure rolls the whole attempt back, including the pieces (requirements 5.12, 5.13).
/// </para>
/// <para>
/// <b>Retries.</b> A repeat of a successful request with the same key and payload returns the recorded outcome
/// without a second piece, movement or balance change (requirements 5.9, 5.10). The batch completion token is set
/// once, by the first completion, and the batch row version it is saved under makes two simultaneous completions
/// under different keys resolve to one success.
/// </para>
/// <para>
/// <b>Rework and Scrap.</b> They create no piece, movement or balance (requirement 5.6). Rework units return to
/// the stage the actor selected, with a stage history entry, and the line keeps its rework quantity so the
/// completed record shows it (requirements 5.7, 5.14). Scrap records its quantity, reason, actor and instant on
/// the line (requirement 5.8). No earlier history row is changed.
/// </para>
/// <para>
/// The use case names no persistence type. The audit interceptor records the current actor against every row
/// the transaction changes.
/// </para>
/// </remarks>
public sealed class CompleteBatchUseCase
{
    /// <summary>The idempotency operation name of a batch completion.</summary>
    public const string CompleteOperation = "CompleteProductionBatch";

    private const string RejectedPrefix = "rejected:";

    private readonly IBatchCompletionStore _store;
    private readonly IStockCommandService _stockCommandService;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="store">The persistence boundary.</param>
    /// <param name="stockCommandService">The seam that receives accepted output into stock.</param>
    /// <param name="transactionRunner">Owns the transaction around the whole completion.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="identifierGenerator">Assigns identifiers to new pieces, history entries and the completion token.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CompleteBatchUseCase(
        IBatchCompletionStore store,
        IStockCommandService stockCommandService,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _store = store;
        _stockCommandService = stockCommandService;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Completes a batch.</summary>
    /// <param name="request">The batch and its dispositions.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The recorded outcome, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.DispositionIncomplete"/>, <see cref="ErrorCode.NotFound"/>,
    /// <see cref="ErrorCode.BatchAlreadyCompleted"/>, <see cref="ErrorCode.IdempotencyConflict"/>,
    /// <see cref="ErrorCode.ArchivedRecord"/>, <see cref="ErrorCode.StaleVersion"/>, or a stock failure.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<BatchCompletionResult>> CompleteAsync(
        CompleteBatchRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<BatchCompletionResult>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        Result<IReadOnlyList<LineDisposition>> dispositions = ToDispositions(request);
        if (dispositions.IsFailure)
        {
            return Result.Failure<BatchCompletionResult>(dispositions.Error);
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CompleteOperation),
                PayloadHasher.Compute(BuildPayload(request.BatchId, dispositions.Value)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(
                            workToken => CompleteInTransactionAsync(request.BatchId, dispositions.Value, actor, workToken),
                            token)
                        .ConfigureAwait(false);
                    ResultRef reference = result.IsSuccess
                        ? new ResultRef(result.Value.ToString("D", CultureInfo.InvariantCulture))
                        : new ResultRef(RejectedPrefix + result.Error.Code);
                    return new CommandExecution<Result<Guid>>(result, reference);
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<BatchCompletionResult>(conflict);
        }

        Result<Guid> completed = outcome.WasExecuted ? outcome.Value : Replay(outcome.StoredResult);
        if (completed.IsFailure)
        {
            return Result.Failure<BatchCompletionResult>(completed.Error);
        }

        BatchCompletionResult? recorded = await _store
            .GetCompletionAsync(completed.Value, cancellationToken)
            .ConfigureAwait(false);
        return recorded is null
            ? Result.Failure<BatchCompletionResult>(ErrorCode.NotFound, "The completed batch does not exist.")
            : Result.Success(recorded);
    }

    private static Result<IReadOnlyList<LineDisposition>> ToDispositions(CompleteBatchRequest request)
    {
        if (request.BatchId == Guid.Empty)
        {
            return Result.Failure<IReadOnlyList<LineDisposition>>(ErrorCode.Validation, "The batch is required.");
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            return Result.Failure<IReadOnlyList<LineDisposition>>(
                ErrorCode.DispositionIncomplete,
                "A quality disposition is required for every line.");
        }

        if (request.Lines.Count > BatchCreationPolicy.MaximumLineCount * 2)
        {
            return Result.Failure<IReadOnlyList<LineDisposition>>(
                ErrorCode.Validation,
                "The completion names more lines than a batch can hold.");
        }

        var dispositions = new List<LineDisposition>(request.Lines.Count);
        foreach (LineDispositionRequest? line in request.Lines)
        {
            if (line is null || line.LineId is not Guid lineId || lineId == Guid.Empty)
            {
                return Result.Failure<IReadOnlyList<LineDisposition>>(ErrorCode.Validation, "Every disposition needs a line.");
            }

            string? reason = string.IsNullOrWhiteSpace(line.ScrapReason) ? null : line.ScrapReason.Trim();
            dispositions.Add(new LineDisposition(
                lineId,
                line.Accepted ?? 0,
                line.Rework ?? 0,
                line.Scrap ?? 0,
                line.ReworkStageId,
                reason));
        }

        return Result.Success<IReadOnlyList<LineDisposition>>(dispositions);
    }

    // The lines are ordered so the same dispositions in another order hash the same.
    private static string BuildPayload(Guid batchId, IReadOnlyList<LineDisposition> dispositions) =>
        JsonSerializer.Serialize(new
        {
            batchId,
            lines = dispositions
                .OrderBy(line => line.LineId)
                .Select(line => new
                {
                    lineId = line.LineId,
                    accepted = line.Accepted,
                    rework = line.Rework,
                    scrap = line.Scrap,
                    reworkStageId = line.Rework > 0 ? line.ReworkStageId : null,
                    scrapReason = line.Scrap > 0 ? line.ScrapReason : null,
                }),
        });

    private async Task<Result<Guid>> CompleteInTransactionAsync(
        Guid batchId,
        IReadOnlyList<LineDisposition> dispositions,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        BatchForCompletion? batch = await _store.GetBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The production batch does not exist.");
        }

        if (batch.IdempotencyCompletionToken is not null
            || string.Equals(batch.Status, BatchCompletionPolicy.CompletedBatchStatus, StringComparison.Ordinal))
        {
            return Result.Failure<Guid>(ErrorCode.BatchAlreadyCompleted, "The production batch is already completed.");
        }

        if (BatchRemovalPolicy.IsCanceled(batch.Status))
        {
            return Result.Failure<Guid>(ErrorCode.IllegalStateTransition, "The production batch was canceled, so it cannot be completed.");
        }

        if (string.IsNullOrWhiteSpace(batch.WorkflowSnapshot))
        {
            return Result.Failure<Guid>(
                ErrorCode.IllegalStateTransition,
                "The batch has no workflow snapshot, so it cannot be completed.");
        }

        // A split line is a container: its sublots carry the quantity, so only they are dispositioned.
        LineForCompletion[] carrying =
        [
            .. batch.Lines.Where(line => !string.Equals(line.Disposition, LineDispositions.Split, StringComparison.Ordinal)),
        ];
        if (carrying.Length == 0)
        {
            return Result.Failure<Guid>(ErrorCode.IllegalStateTransition, "The batch has no line to complete.");
        }

        WorkflowSnapshot snapshot = WorkflowSnapshotJson.Deserialize(batch.WorkflowSnapshot);
        Result validation = BatchCompletionPolicy.Validate(
            [.. carrying.Select(line => new CompletableLine(line.LineId, line.Quantity))],
            dispositions,
            snapshot);
        if (validation.IsFailure)
        {
            return Result.Failure<Guid>(validation.Error);
        }

        Dictionary<Guid, LineDisposition> dispositionByLine = dispositions.ToDictionary(disposition => disposition.LineId);
        Guid[] acceptedVariantIds =
        [
            .. carrying
                .Where(line => dispositionByLine[line.LineId].Accepted > 0)
                .Select(line => line.VariantId)
                .Distinct(),
        ];

        IReadOnlyDictionary<Guid, VariantForCompletion> variants = acceptedVariantIds.Length == 0
            ? new Dictionary<Guid, VariantForCompletion>()
            : await _store.GetVariantsAsync(acceptedVariantIds, cancellationToken).ConfigureAwait(false);
        Result variantCheck = CheckVariants(acceptedVariantIds, variants);
        if (variantCheck.IsFailure)
        {
            return Result.Failure<Guid>(variantCheck.Error);
        }

        Guid? workshopLocationId = null;
        if (acceptedVariantIds.Length > 0)
        {
            workshopLocationId = await _store.GetWorkshopLocationIdAsync(cancellationToken).ConfigureAwait(false);
            if (workshopLocationId is null)
            {
                return Result.Failure<Guid>(ErrorCode.NotFound, "There is no active Workshop Location to receive the output.");
            }
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        Result<BatchCompletionRecord> planned = Plan(batch, carrying, dispositionByLine, snapshot, variants, actor, now);
        if (planned.IsFailure)
        {
            return Result.Failure<Guid>(planned.Error);
        }

        Result saved = await _store.SaveCompletionAsync(planned.Value, cancellationToken).ConfigureAwait(false);
        if (saved.IsFailure)
        {
            return Result.Failure<Guid>(saved.Error);
        }

        StockLineRequest[] receiptLines = BuildReceiptLines(planned.Value, carrying, dispositionByLine, variants);
        if (receiptLines.Length > 0)
        {
            Result<Guid> receipt = await _stockCommandService
                .ReceiveAsync(
                    new ReceiveStockRequest
                    {
                        // Receipt lines exist only for accepted output, and the Workshop Location was required above when any output is accepted.
                        LocationId = workshopLocationId!.Value,
                        Lines = receiptLines,
                        Reason = $"Production batch {batchId:D} completed",
                    },
                    actor,
                    cancellationToken)
                .ConfigureAwait(false);
            if (receipt.IsFailure)
            {
                return Result.Failure<Guid>(receipt.Error);
            }
        }

        return Result.Success(batchId);
    }

    private static Result CheckVariants(
        IReadOnlyCollection<Guid> acceptedVariantIds,
        IReadOnlyDictionary<Guid, VariantForCompletion> variants)
    {
        foreach (Guid variantId in acceptedVariantIds)
        {
            if (!variants.TryGetValue(variantId, out VariantForCompletion? variant))
            {
                return Result.Failure(ErrorCode.NotFound, $"The product variant {variantId:D} does not exist.");
            }

            Result archived = ArchivedMasterDataPolicy.CanTransact(variant.IsActive);
            if (archived.IsFailure)
            {
                return archived;
            }
        }

        return Result.Success();
    }

    private Result<BatchCompletionRecord> Plan(
        BatchForCompletion batch,
        LineForCompletion[] carrying,
        Dictionary<Guid, LineDisposition> dispositionByLine,
        WorkflowSnapshot snapshot,
        IReadOnlyDictionary<Guid, VariantForCompletion> variants,
        ActorContext actor,
        DateTimeOffset now)
    {
        var lines = new List<CompletedLineRecord>(carrying.Length);
        var pieces = new List<NewCompletionPieceRecord>();

        foreach (LineForCompletion line in carrying)
        {
            LineDisposition disposition = dispositionByLine[line.LineId];
            lines.Add(new CompletedLineRecord
            {
                LineId = line.LineId,
                RowVersion = line.RowVersion,
                Accepted = disposition.Accepted,
                Rework = disposition.Rework,
                Scrap = disposition.Scrap,
                ScrapReason = disposition.Scrap > 0 ? disposition.ScrapReason : null,
                PriorStageId = line.CurrentStageId,
                // LineDispositionDraft requires a rework stage whenever Rework is above zero.
                ReworkReturn = disposition.Rework > 0 ? PlanReworkReturn(snapshot, disposition.ReworkStageId!.Value, now) : null,
            });

            if (disposition.Accepted == 0 || variants[line.VariantId].TrackingMode != TrackingMode.Serialized)
            {
                continue;
            }

            // The care version in effect at completion is resolved once per variant and kept by every piece.
            Result<Guid?> careVersion = ResolveCareProfileVersionId(variants[line.VariantId], now);
            if (careVersion.IsFailure)
            {
                return Result.Failure<BatchCompletionRecord>(careVersion.Error);
            }

            for (int unit = 0; unit < disposition.Accepted; unit++)
            {
                pieces.Add(new NewCompletionPieceRecord(
                    _identifierGenerator.NewId(),
                    line.VariantId,
                    line.LineId,
                    careVersion.Value));
            }
        }

        return Result.Success(new BatchCompletionRecord
        {
            BatchId = batch.BatchId,
            BatchRowVersion = batch.RowVersion,
            CompletionToken = _identifierGenerator.NewId(),
            CompletedAtUtc = now,
            ActorUserId = actor.UserId,
            Lines = lines,
            Pieces = pieces,
        });
    }

    private ReworkReturnRecord PlanReworkReturn(WorkflowSnapshot snapshot, Guid stageId, DateTimeOffset now)
    {
        WorkflowSnapshotStage stage = snapshot.Stages.Single(candidate => candidate.StageId == stageId);
        return new ReworkReturnRecord(
            stageId,
            _identifierGenerator.NewId(),
            stage.ExpectedWaitHours > 0 ? WaitUntilPolicy.Calculate(now, stage.ExpectedWaitHours) : null);
    }

    private static Result<Guid?> ResolveCareProfileVersionId(VariantForCompletion variant, DateTimeOffset completedAtUtc)
    {
        // A variant that references no care profile preserves no version: a legitimate absence.
        if (variant.CareProfileVersions.Count == 0)
        {
            return Result.Success<Guid?>(null);
        }

        Result<CareProfileVersion> resolved = CareVersionResolver.ResolveForProduction(variant.CareProfileVersions, completedAtUtc);
        return resolved.IsFailure
            ? Result.Failure<Guid?>(resolved.Error)
            : Result.Success<Guid?>(resolved.Value.Id);
    }

    private static StockLineRequest[] BuildReceiptLines(
        BatchCompletionRecord record,
        LineForCompletion[] carrying,
        Dictionary<Guid, LineDisposition> dispositionByLine,
        IReadOnlyDictionary<Guid, VariantForCompletion> variants)
    {
        var lines = new List<StockLineRequest>();

        // One line per piece for a serialized variant.
        lines.AddRange(record.Pieces.Select(piece => new StockLineRequest
        {
            VariantId = piece.VariantId,
            PieceId = piece.PieceId,
            Quantity = 1,
        }));

        // One line for the accepted quantity of a quantity-tracked variant's batch line.
        foreach (LineForCompletion line in carrying)
        {
            int accepted = dispositionByLine[line.LineId].Accepted;
            if (accepted > 0 && variants[line.VariantId].TrackingMode == TrackingMode.Quantity)
            {
                lines.Add(new StockLineRequest { VariantId = line.VariantId, Quantity = accepted });
            }
        }

        return [.. lines];
    }

    private static Result<Guid> Replay(ResultRef? stored)
    {
        string text = stored?.Value ?? string.Empty;

        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<Guid>(code, "The original request with this idempotency key was rejected.");
        }

        return Guid.TryParse(text, out Guid batchId)
            ? Result.Success(batchId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }
}
