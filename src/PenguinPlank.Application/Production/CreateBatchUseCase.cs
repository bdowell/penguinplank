using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Application.Production;

/// <summary>
/// Creates a production batch for an Owner: it validates the request, captures the workflow snapshot, and
/// places every line on the first stage of that snapshot (requirements 3.3 to 3.8, 15.4).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> Authorization (Owner only), the idempotency key, and the request shape come first
/// and write nothing. Inside the idempotency pipeline the use case then checks the stored data: the workflow
/// exists, is active, and has a stage, and every variant exists and is not archived. A stored-data failure is
/// recorded under the key, so a retry of that request returns the same failure and a corrected request needs a
/// new key. A repeat of a successful request returns the original batch identifier without a second insert and
/// without re-checking variants that may have been archived since.
/// </para>
/// <para>
/// <b>Snapshot.</b> <see cref="WorkflowSnapshotPolicy.Capture"/> copies the active stages at this moment, so a
/// later template edit never changes the batch (requirement 3.5). The snapshot is stored as JSON on the batch.
/// </para>
/// <para>
/// <b>Work in progress.</b> The use case writes only <c>ProductionBatches</c> and <c>ProductionBatchLines</c>. It
/// never touches the stock ledger or any <c>InventoryBalance</c>; stock appears only when accepted output is
/// received at completion (requirement 3.8).
/// </para>
/// <para>
/// <b>Order link.</b> A batch made for a stored order is refused with <see cref="ErrorCode.OrderItemInProduction"/>
/// when one of its products already has a batch in progress for that order. The check and the insert run in one
/// transaction under the order's lock, so two simultaneous requests cannot both create a batch for the same item.
/// </para>
/// <para>
/// <b>Actor and time.</b> The creation instant comes from <see cref="TimeProvider"/>. The audit interceptor
/// records the current actor against the inserted batch and lines in the same transaction (requirement 15.4).
/// </para>
/// </remarks>
public sealed class CreateBatchUseCase
{
    /// <summary>The idempotency operation name of a batch creation.</summary>
    public const string CreateOperation = "CreateProductionBatch";

    private const string RejectedPrefix = "rejected:";

    private readonly IProductionBatchStore _batchStore;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _businessTimeZone;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="batchStore">The persistence boundary.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="transactionRunner">Runs the order check and the insert in one transaction.</param>
    /// <param name="identifierGenerator">Assigns identifiers to the new batch and lines.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <param name="businessTimeZone">The zone in which target and start dates are local calendar dates.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CreateBatchUseCase(
        IProductionBatchStore batchStore,
        IdempotencyPipeline idempotencyPipeline,
        ITransactionRunner transactionRunner,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider,
        TimeZoneInfo businessTimeZone)
    {
        ArgumentNullException.ThrowIfNull(batchStore);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(businessTimeZone);

        _batchStore = batchStore;
        _idempotencyPipeline = idempotencyPipeline;
        _transactionRunner = transactionRunner;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
        _businessTimeZone = businessTimeZone;
    }

    /// <summary>Creates a production batch.</summary>
    /// <param name="request">The batch inputs.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The batch identifier, or a typed failure.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> CreateAsync(
        CreateBatchRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only an Owner can create a production batch.");
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        bool targetFromEvent = false;
        if (request.EventId is Guid eventId)
        {
            // A stock batch prepared for an Event: without an entered deadline it takes the Event's date, marked as such.
            BatchEventFacts? facts = await _batchStore.GetEventAsync(eventId, cancellationToken).ConfigureAwait(false);
            Result link = BatchEventPolicy.CanLink(facts, request.SourceOrder is not null);
            if (link.IsFailure)
            {
                return Result.Failure<Guid>(link.Error);
            }

            if (BatchEventPolicy.ResolveTarget(request.TargetDate, facts) is { } resolved)
            {
                targetFromEvent = resolved.FromEvent;
                request = request with { TargetDate = resolved.Target, TargetDateFromEvent = resolved.FromEvent };
            }
        }

        DateOnly plannedStartDate = request.PlannedStartDate
            ?? LocalDateConverter.GetToday(_timeProvider, _businessTimeZone);
        Result validation = BatchCreationPolicy.Validate(
            request.WorkflowId,
            request.TargetDate,
            plannedStartDate,
            request.Priority,
            request.Lines);
        if (validation.IsFailure)
        {
            return Result.Failure<Guid>(validation.Error);
        }

        Result<BatchSourceOrder?> source = BatchSourceOrderPolicy.Normalize(request.SourceOrder);
        if (source.IsFailure)
        {
            return Result.Failure<Guid>(source.Error);
        }

        request = request with { SourceOrder = source.Value };

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(CreateOperation),
                PayloadHasher.Compute(BuildPayload(request)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => InsertAsync(request, actor.UserId, workToken), token)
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
            return Result.Failure<Guid>(conflict);
        }

        return outcome.WasExecuted ? outcome.Value : Replay(outcome.StoredResult);
    }

    private static string BuildPayload(CreateBatchRequest request) =>
        JsonSerializer.Serialize(new
        {
            workflowId = request.WorkflowId,
            targetDate = request.TargetDate?.ToString("O", CultureInfo.InvariantCulture),
            plannedStartDate = request.PlannedStartDate?.ToString("O", CultureInfo.InvariantCulture),
            priority = request.Priority,
            // Called only after BatchCreationPolicy.Validate, which requires the lines and each line.
            lines = request.Lines!.Select(line => new { variantId = line!.VariantId, quantity = line.Quantity }),
            skippedStageIds = (request.SkippedStageIds ?? []).Distinct().Order(),
            sourceOrder = request.SourceOrder is { } order ? new { order.Channel, order.OrderId, order.OrderNumber } : null,
            eventId = request.EventId,
            targetDateFromEvent = request.TargetDateFromEvent,
        });

    private async Task<Result<Guid>> InsertAsync(CreateBatchRequest request, Guid actorId, CancellationToken cancellationToken)
    {
        WorkflowForStart? workflow = await _batchStore
            // BatchCreationPolicy.Validate required the workflow, lines, variants, quantities, priority and target date before InsertAsync runs.
            .GetWorkflowForStartAsync(request.WorkflowId!.Value, cancellationToken)
            .ConfigureAwait(false);
        if (workflow is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The workflow does not exist.");
        }

        if (!workflow.Workflow.ActiveFlag)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The workflow is not active, so a batch cannot start from it.");
        }

        Result<WorkflowSnapshot> captured = WorkflowSnapshotPolicy.CaptureForBatch(
            workflow.Workflow,
            workflow.Stages,
            request.SkippedStageIds);
        if (captured.IsFailure)
        {
            return Result.Failure<Guid>(captured.Error);
        }

        WorkflowSnapshot snapshot = captured.Value;

        string snapshotJson = WorkflowSnapshotJson.Serialize(snapshot);
        if (snapshotJson.Length > WorkflowSnapshotJson.MaximumLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                "The workflow has too many or too long stage names to be recorded on a batch. Shorten them and try again.");
        }

        // Validated by BatchCreationPolicy (see above): the lines, each line and its variant and quantity are present.
        Result variantCheck = await CheckVariantsAsync(request.Lines!, cancellationToken).ConfigureAwait(false);
        if (variantCheck.IsFailure)
        {
            return Result.Failure<Guid>(variantCheck.Error);
        }

        if (request.SourceOrder is { OrderId: Guid orderId } source)
        {
            IReadOnlySet<Guid> inProgress = await _batchStore
                .LockAndReadInProgressOrderVariantsAsync(orderId, cancellationToken)
                .ConfigureAwait(false);
            Result orderCheck = BatchSourceOrderPolicy.CheckNotInProduction(
                source,
                // Validated lines: each line and its variant are present.
                request.Lines!.Select(line => line!.VariantId!.Value),
                inProgress);
            if (orderCheck.IsFailure)
            {
                return Result.Failure<Guid>(orderCheck.Error);
            }
        }

        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();
        Guid initialStageId = snapshot.Stages[0].StageId;
        NewBatchLineRecord[] lines =
        [
            // Validated lines: each line, variant and quantity are present.
            .. request.Lines!.Select(line => new NewBatchLineRecord(
                _identifierGenerator.NewId(),
                line!.VariantId!.Value,
                line.Quantity!.Value,
                initialStageId)),
        ];

        var record = new NewBatchRecord
        {
            BatchId = _identifierGenerator.NewId(),
            WorkflowId = workflow.Workflow.Id,
            RepresentativeVariantId = lines[0].VariantId,
            PlannedQuantity = lines.Sum(line => line.PlannedQuantity),
            // BatchCreationPolicy.Validate required the priority and target date.
            Priority = request.Priority!.Value,
            TargetDate = LocalDateConverter.ToStoredValue(request.TargetDate!.Value, _businessTimeZone),
            Status = BatchCreationPolicy.InitialBatchStatus,
            WorkflowSnapshot = snapshotJson,
            CreatedAtUtc = createdAtUtc,
            Lines = lines,
            SourceOrder = request.SourceOrder,
            CreatedByUserId = actorId,
            EventId = request.EventId,
            TargetDateFromEvent = request.TargetDateFromEvent,
        };

        await _batchStore.CreateBatchAsync(record, cancellationToken).ConfigureAwait(false);
        return Result.Success(record.BatchId);
    }

    private async Task<Result> CheckVariantsAsync(
        IReadOnlyList<BatchLineDraft?> lines,
        CancellationToken cancellationToken)
    {
        // The lines were validated by BatchCreationPolicy: each line and its variant are present.
        Guid[] variantIds = [.. lines.Select(line => line!.VariantId!.Value).Distinct()];
        IReadOnlyDictionary<Guid, bool> activeFlags = await _batchStore
            .GetVariantActiveFlagsAsync(variantIds, cancellationToken)
            .ConfigureAwait(false);

        foreach (Guid variantId in variantIds)
        {
            if (!activeFlags.TryGetValue(variantId, out bool isActive))
            {
                return Result.Failure(ErrorCode.NotFound, $"The product variant {variantId:D} does not exist.");
            }

            Result archived = ArchivedMasterDataPolicy.CanTransact(isActive);
            if (archived.IsFailure)
            {
                return archived;
            }
        }

        return Result.Success();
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
