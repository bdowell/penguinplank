using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>The inputs of an allocation.</summary>
/// <param name="EventId">The Event that receives the allocation.</param>
/// <param name="VariantId">The variant to allocate.</param>
/// <param name="PieceId">The serialized piece to allocate, if any.</param>
/// <param name="Quantity">The whole-unit quantity to allocate.</param>
public sealed record CreateAllocationRequest(Guid EventId, Guid VariantId, Guid? PieceId, int Quantity);

/// <summary>
/// Reserves stock for an Event without moving it (requirements 7.1 to 7.6, 7.9).
/// </summary>
/// <remarks>
/// <para>
/// <b>Order of checks.</b> The idempotency key and the request shape come first and write nothing. The rest is
/// decided inside one transaction. The store first takes the variant's update lock and reads the facts, so two
/// allocations of the same variant queue and the later one sees the earlier one's committed quantity. The use case
/// then judges the Event, the variant, the piece and the quantity from those facts with
/// <see cref="PieceAllocationPolicy"/> and
/// <see cref="AllocationAvailabilityPolicy"/> (Available_Stock is the Workshop quantity less the active allocations), and the store writes the allocation. A refusal is recorded against the
/// key, so a retry replays it.
/// </para>
/// <para>
/// <b>No stock movement.</b> The use case never calls the stock command service. It writes an allocation row only, so
/// no ledger entry is created and no balance changes.
/// </para>
/// </remarks>
public sealed class CreateAllocationUseCase
{
    /// <summary>The idempotency operation name of an allocation.</summary>
    public const string CreateOperation = "CreateAllocation";

    private const string RejectedPrefix = "rejected:";

    private readonly IAllocationStore _allocationStore;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="allocationStore">The persistence boundary.</param>
    /// <param name="transactionRunner">Owns the transaction around the decision and the write.</param>
    /// <param name="idempotencyPipeline">Runs the command under its idempotency key.</param>
    /// <param name="identifierGenerator">Assigns the new allocation identifier.</param>
    /// <param name="timeProvider">The injected clock.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CreateAllocationUseCase(
        IAllocationStore allocationStore,
        ITransactionRunner transactionRunner,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(allocationStore);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _allocationStore = allocationStore;
        _transactionRunner = transactionRunner;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Allocates stock to an Event.</summary>
    /// <param name="request">The Event, variant, optional piece and quantity.</param>
    /// <param name="idempotencyKey">The caller-supplied idempotency key.</param>
    /// <param name="actor">The authenticated actor.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The new allocation identifier, or a typed failure: <see cref="ErrorCode.Validation"/>,
    /// <see cref="ErrorCode.NotFound"/>, <see cref="ErrorCode.ArchivedRecord"/>, <see cref="ErrorCode.EventClosed"/>,
    /// <see cref="ErrorCode.IllegalStateTransition"/> for a canceled Event,
    /// <see cref="ErrorCode.SerializedPieceUnavailable"/>, <see cref="ErrorCode.AllocationExceedsAvailability"/>, or
    /// <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> CreateAsync(
        CreateAllocationRequest request,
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
                new Operation(CreateOperation),
                PayloadHasher.Compute(BuildPayload(request)),
                async token =>
                {
                    Result<Guid> result = await _transactionRunner
                        .RunAsync(workToken => AllocateAsync(request, workToken), token)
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

    private static Result ValidateShape(CreateAllocationRequest request)
    {
        if (request.EventId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "An event is required.");
        }

        if (request.VariantId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "A product variant is required.");
        }

        if (request.PieceId == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "The piece identifier is not valid.");
        }

        return request.Quantity <= 0
            ? Result.Failure(ErrorCode.Validation, "The allocated quantity must be a positive whole number.")
            : Result.Success();
    }

    private static Result Decide(CreateAllocationRequest request, AllocationFacts facts)
    {
        if (facts.EventStatus is not EventStatus eventStatus)
        {
            return Result.Failure(ErrorCode.NotFound, "The event does not exist.");
        }

        if (eventStatus == EventStatus.Closed)
        {
            return Result.Failure(ErrorCode.EventClosed, "The event is closed, so it cannot receive an allocation.");
        }

        if (eventStatus == EventStatus.Canceled)
        {
            return Result.Failure(ErrorCode.IllegalStateTransition, "The event is canceled, so it cannot receive an allocation.");
        }

        if (facts.Variant is not AllocationVariantFacts variant)
        {
            return Result.Failure(ErrorCode.NotFound, "The product variant does not exist.");
        }

        Result variantActive = ArchivedMasterDataPolicy.CanTransact(variant.IsActive);
        if (variantActive.IsFailure)
        {
            return variantActive;
        }

        if (request.PieceId is not null)
        {
            Result piece = DecidePiece(request, variant, facts.Piece);
            if (piece.IsFailure)
            {
                return piece;
            }
        }

        return AllocationAvailabilityPolicy.ValidateWithinAvailableStock(
            request.Quantity,
            facts.WorkshopQuantity,
            facts.ActiveAllocatedQuantity);
    }

    private static Result DecidePiece(CreateAllocationRequest request, AllocationVariantFacts variant, AllocationPieceFacts? piece)
    {
        if (variant.TrackingMode != TrackingMode.Serialized)
        {
            return Result.Failure(ErrorCode.Validation, "A piece can only be allocated for a serialized variant.");
        }

        if (piece is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The piece does not exist.");
        }

        if (piece.VariantId != request.VariantId)
        {
            return Result.Failure(ErrorCode.Validation, "The piece does not belong to the variant.");
        }

        Result active = ArchivedMasterDataPolicy.CanTransact(piece.IsActive);
        return active.IsFailure
            ? active
            : PieceAllocationPolicy.ValidateAllocatable(request.Quantity, piece.IsSold, piece.HasActiveAllocation);
    }

    private static string BuildPayload(CreateAllocationRequest request) =>
        JsonSerializer.Serialize(new
        {
            eventId = request.EventId,
            variantId = request.VariantId,
            pieceId = request.PieceId,
            quantity = request.Quantity,
        });

    private async Task<Result<Guid>> AllocateAsync(CreateAllocationRequest request, CancellationToken cancellationToken)
    {
        AllocationFacts facts = await _allocationStore
            .LockAndReadFactsAsync(request.EventId, request.VariantId, request.PieceId, cancellationToken)
            .ConfigureAwait(false);

        Result decision = Decide(request, facts);
        if (decision.IsFailure)
        {
            return Result.Failure<Guid>(decision.Error);
        }

        var record = new NewAllocationRecord
        {
            AllocationId = _identifierGenerator.NewId(),
            EventId = request.EventId,
            VariantId = request.VariantId,
            PieceId = request.PieceId,
            Quantity = request.Quantity,
            CreatedAtUtc = _timeProvider.GetUtcNow(),
        };

        await _allocationStore.AddAsync(record, cancellationToken).ConfigureAwait(false);
        return Result.Success(record.AllocationId);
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

        return Guid.TryParse(text, out Guid allocationId)
            ? Result.Success(allocationId)
            : Result.Failure<Guid>(
                ErrorCode.Validation,
                "The stored result of the original request cannot be replayed.");
    }
}
