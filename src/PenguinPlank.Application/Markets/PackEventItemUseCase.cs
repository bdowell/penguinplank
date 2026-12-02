using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of a pack command.</summary>
/// <param name="ItemId">The product packing line to pack.</param>
/// <param name="Quantity">The whole-unit quantity to pack.</param>
/// <param name="PieceIds">The pieces to pack, required for a serialized variant and empty otherwise.</param>
public sealed record PackItemRequest(Guid ItemId, int Quantity, IReadOnlyList<Guid> PieceIds);

/// <summary>
/// Packs a product line by an explicit Workshop to Event Location transfer, records the packed quantity and draws the
/// matching allocation down exactly once (requirements 8.2, 8.3, 8.4, 8.12).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The idempotency key and the request shape come first and write nothing. The rest is
/// decided inside one transaction. The store takes the variant's update lock and reads the facts, so two pack
/// commands of the same variant queue and the later one sees the earlier one's committed quantities. The use case
/// then judges the Event, the line, the variant and the quantity with <see cref="PackQuantityPolicy"/> and plans the
/// allocation draw with <see cref="PackAllocationPlanner"/>. A refusal writes nothing, and it is recorded against the
/// key, so a retry replays it.
/// </para>
/// <para>
/// <b>One deduction.</b> The transfer is the only stock movement. It goes through <see cref="IStockCommandService"/>,
/// which joins the open transaction. The allocation is then drawn down in its own fields (fulfilled quantity, state)
/// without a second ledger entry or balance change. If any step fails, the transaction rolls back and the transfer,
/// the packed quantity and the allocations are all left unchanged.
/// </para>
/// </remarks>
public sealed class PackEventItemUseCase
{
    /// <summary>The idempotency operation name of a pack command.</summary>
    public const string PackOperation = "PackEventItem";

    private const string RejectedPrefix = "rejected:";

    private readonly IPackingStore _packingStore;
    private readonly IStockCommandService _stockCommandService;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="packingStore">The persistence boundary.</param>
    /// <param name="stockCommandService">The seam that writes the transfer movement and balances.</param>
    /// <param name="transactionRunner">Owns the transaction around the transfer and the pack record.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public PackEventItemUseCase(
        IPackingStore packingStore,
        IStockCommandService stockCommandService,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(packingStore);
        ArgumentNullException.ThrowIfNull(stockCommandService);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _packingStore = packingStore;
        _stockCommandService = stockCommandService;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _timeProvider = timeProvider;
    }

    /// <summary>Packs a quantity of a product line.</summary>
    /// <param name="request">The line, quantity and pieces.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The transfer movement identifier, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.ArchivedRecord"/>, <see cref="ErrorCode.EventClosed"/>,
    /// <see cref="ErrorCode.IllegalStateTransition"/> for a canceled Event,
    /// <see cref="ErrorCode.AllocationExceedsAvailability"/>, <see cref="ErrorCode.InsufficientStock"/>,
    /// <see cref="ErrorCode.SerializedPieceUnavailable"/>, <see cref="ErrorCode.StaleVersion"/>, or
    /// <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> PackAsync(
        PackItemRequest request,
        string? idempotencyKey,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<Guid>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        Result shape = ValidateShape(request);
        if (shape.IsFailure)
        {
            return Result.Failure<Guid>(shape.Error);
        }

        IdempotencyPipelineResult<Result<Guid>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(idempotencyKey),
                Caller.FromActor(actor),
                new Operation(PackOperation),
                PayloadHasher.Compute(BuildPayload(request)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => ApplyAsync(request, actor, workToken), token)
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

    private static Result ValidateShape(PackItemRequest request)
    {
        if (request.ItemId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "A packing item is required.");
        }

        if (request.Quantity <= 0)
        {
            return Result.Failure(ErrorCode.Validation, "The pack quantity must be a positive whole number.");
        }

        IReadOnlyList<Guid> pieceIds = request.PieceIds ?? [];
        if (pieceIds.Any(pieceId => pieceId == Guid.Empty) || pieceIds.Distinct().Count() != pieceIds.Count)
        {
            return Result.Failure(ErrorCode.Validation, "Each piece must be named once, with a valid identifier.");
        }

        return pieceIds.Count > 0 && pieceIds.Count != request.Quantity
            ? Result.Failure(ErrorCode.Validation, "A pack command must name exactly one piece for each unit packed.")
            : Result.Success();
    }

    private static Result<PackPlan> Decide(PackItemRequest request, PackFacts? facts)
    {
        if (facts is null)
        {
            return Result.Failure<PackPlan>(ErrorCode.NotFound, "The packing item does not exist.");
        }

        if (facts.EventStatus == EventStatus.Closed)
        {
            return Result.Failure<PackPlan>(ErrorCode.EventClosed, "The event is closed, so nothing more can be packed.");
        }

        if (facts.EventStatus == EventStatus.Canceled)
        {
            return Result.Failure<PackPlan>(ErrorCode.IllegalStateTransition, "The event is canceled, so nothing can be packed.");
        }

        if (facts.Kind != PackingItemKind.Product || facts.VariantId is not Guid variantId)
        {
            return Result.Failure<PackPlan>(
                ErrorCode.Validation,
                "Only a product line is packed by a stock transfer. Use the check command for equipment and consumables.");
        }

        if (facts.Variant is not PackVariantFacts variant)
        {
            return Result.Failure<PackPlan>(ErrorCode.NotFound, "The product variant does not exist.");
        }

        Result active = ArchivedMasterDataPolicy.CanTransact(variant.IsActive);
        if (active.IsFailure)
        {
            return Result.Failure<PackPlan>(active.Error);
        }

        IReadOnlyList<Guid> pieceIds = request.PieceIds ?? [];
        Result tracking = ValidatePieces(variant.TrackingMode, pieceIds);
        if (tracking.IsFailure)
        {
            return Result.Failure<PackPlan>(tracking.Error);
        }

        Result packable = PackQuantityPolicy.ValidatePackable(
            request.Quantity,
            PackAllocationPlanner.CalculateCoverable(facts.ReservedAllocations, pieceIds, request.Quantity),
            facts.WorkshopQuantity,
            facts.PlannedQuantity - facts.PackedQuantity);
        if (packable.IsFailure)
        {
            return Result.Failure<PackPlan>(packable.Error);
        }

        if (facts.WorkshopLocationId is not Guid workshopLocationId || facts.EventLocationId is not Guid eventLocationId)
        {
            return Result.Failure<PackPlan>(ErrorCode.NotFound, "The workshop or event location does not exist.");
        }

        Result<IReadOnlyList<AllocationDraw>> draws = PackAllocationPlanner.Plan(facts.ReservedAllocations, pieceIds, request.Quantity);
        if (draws.IsFailure)
        {
            return Result.Failure<PackPlan>(draws.Error);
        }

        return Result.Success(new PackPlan(
            workshopLocationId,
            eventLocationId,
            facts.EventId,
            ToLines(variantId, variant.TrackingMode, request, pieceIds),
            draws.Value));
    }

    private static Result ValidatePieces(TrackingMode trackingMode, IReadOnlyList<Guid> pieceIds)
    {
        if (trackingMode == TrackingMode.Serialized)
        {
            return pieceIds.Count == 0
                ? Result.Failure(ErrorCode.Validation, "A serialized variant requires the pieces to be named.")
                : Result.Success();
        }

        return pieceIds.Count == 0
            ? Result.Success()
            : Result.Failure(ErrorCode.Validation, "A quantity-tracked variant cannot name pieces.");
    }

    private static IReadOnlyList<StockLineRequest> ToLines(
        Guid variantId,
        TrackingMode trackingMode,
        PackItemRequest request,
        IReadOnlyList<Guid> pieceIds) =>
        trackingMode == TrackingMode.Serialized
            ? [.. pieceIds.Select(pieceId => new StockLineRequest { VariantId = variantId, PieceId = pieceId, Quantity = 1 })]
            : [new StockLineRequest { VariantId = variantId, Quantity = request.Quantity }];

    private static string BuildPayload(PackItemRequest request) =>
        JsonSerializer.Serialize(new
        {
            itemId = request.ItemId,
            quantity = request.Quantity,
            pieceIds = request.PieceIds ?? [],
        });

    private async Task<Result<Guid>> ApplyAsync(PackItemRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        PackFacts? facts = await _packingStore.LockAndReadFactsAsync(request.ItemId, cancellationToken).ConfigureAwait(false);

        Result<PackPlan> decision = Decide(request, facts);
        if (decision.IsFailure)
        {
            return Result.Failure<Guid>(decision.Error);
        }

        PackPlan plan = decision.Value;
        var transfer = new TransferStockRequest
        {
            SourceLocationId = plan.WorkshopLocationId,
            DestinationLocationId = plan.EventLocationId,
            Lines = plan.Lines,
            Reason = $"Packed for event {plan.EventId:D}",
        };

        Result<Guid> moved = await _stockCommandService.TransferAsync(transfer, actor, cancellationToken).ConfigureAwait(false);
        if (moved.IsFailure)
        {
            return moved;
        }

        var record = new PackRecord
        {
            ItemId = request.ItemId,
            Quantity = request.Quantity,
            Draws = plan.Draws,
            UpdatedAtUtc = _timeProvider.GetUtcNow(),
        };

        Result saved = await _packingStore.SavePackAsync(record, cancellationToken).ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<Guid>(saved.Error) : moved;
    }

    private static Result<Guid> Replay(ResultRef? stored)
    {
        string text = stored?.Value ?? string.Empty;
        if (text.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(text[RejectedPrefix.Length..], out ErrorCode parsed) && parsed != ErrorCode.None
                ? parsed
                : ErrorCode.Validation;
            return Result.Failure<Guid>(code, "The original request was refused.");
        }

        return Guid.TryParse(text, out Guid movementId)
            ? Result.Success(movementId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }

    private sealed record PackPlan(
        Guid WorkshopLocationId,
        Guid EventLocationId,
        Guid EventId,
        IReadOnlyList<StockLineRequest> Lines,
        IReadOnlyList<AllocationDraw> Draws);
}
