using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Catalog.Persistence;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Catalog.UseCases;

/// <summary>
/// Edits a <c>ProductPiece</c>'s actual dimensions, finish, story, and status under optimistic
/// concurrency, rejecting a stale <c>If-Match</c> token, an archived piece, and an invalid
/// dimension (requirements R01 §1.3, §1.6, §1.8; A4 §6.5, §6.6).
/// </summary>
/// <remarks>
/// The use case decides with the pure <see cref="DimensionPolicy"/> and
/// <see cref="ArchivedMasterDataPolicy"/>, commits through the narrow
/// <see cref="IPieceEditStore"/>, and audits only after the store confirms the write, so a stale or
/// failed edit records nothing (coding-standards §1, §6). Publication state, piece code, production
/// date, and care-profile version are not changed here.
/// </remarks>
public sealed class UpdatePieceUseCase
{
    private readonly IPieceEditStore _pieceEditStore;
    private readonly IAuditSink _auditSink;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="pieceEditStore">The piece persistence boundary used to load facts and commit the edit.</param>
    /// <param name="auditSink">The audit boundary a successful edit records a summary through.</param>
    /// <param name="timeProvider">The injected clock supplying the update instant.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public UpdatePieceUseCase(IPieceEditStore pieceEditStore, IAuditSink auditSink, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(pieceEditStore);
        ArgumentNullException.ThrowIfNull(auditSink);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _pieceEditStore = pieceEditStore;
        _auditSink = auditSink;
        _timeProvider = timeProvider;
    }

    /// <summary>Executes the update-piece orchestration.</summary>
    /// <param name="request">The edit and the version token it must match.</param>
    /// <param name="actor">The authenticated actor performing the mutation.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A success, or a typed failure: <see cref="ErrorCode.StaleVersion"/> for a stale or unreadable
    /// token, <see cref="ErrorCode.Validation"/> for an invalid dimension or unknown piece, or the
    /// archived-record failure.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is <see langword="null"/>.</exception>
    public async Task<Result> ExecuteAsync(
        UpdatePieceRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result dimensionResult = ValidateDimensions(request.Dimensions);
        if (dimensionResult.IsFailure)
        {
            return dimensionResult;
        }

        if (!ETag.TryParse(request.ExpectedVersion, out byte[] expectedRowVersion))
        {
            return StaleVersionFailure();
        }

        PieceEditFacts? facts = await _pieceEditStore
            .GetPieceEditFactsAsync(request.PieceId, cancellationToken)
            .ConfigureAwait(false);

        if (facts is null)
        {
            return Result.Failure(ErrorCode.Validation, "The piece does not exist.");
        }

        Result archivedResult = ArchivedMasterDataPolicy.CanTransact(facts.IsActive);
        if (archivedResult.IsFailure)
        {
            return archivedResult;
        }

        DateTimeOffset updatedAtUtc = _timeProvider.GetUtcNow();

        Result saveResult = await _pieceEditStore
            .SaveEditAsync(request, expectedRowVersion, updatedAtUtc, cancellationToken)
            .ConfigureAwait(false);

        if (saveResult.IsFailure)
        {
            return saveResult;
        }

        await _auditSink
            .RecordAsync(
                AuditEntryFactory.CreateEntry(
                    new AuditChange(nameof(ProductPiece), request.PieceId, AuditOperation.Updated),
                    actor,
                    updatedAtUtc),
                cancellationToken)
            .ConfigureAwait(false);

        return Result.Success();
    }

    private static Result ValidateDimensions(Dimensions? dimensions)
    {
        if (dimensions is null)
        {
            return Result.Success();
        }

        return DimensionPolicy.Validate(
            dimensions.Length,
            dimensions.Width,
            dimensions.Thickness,
            dimensions.Diameter,
            dimensions.Unit);
    }

    private static Result StaleVersionFailure() =>
        Result.Failure(
            ErrorCode.StaleVersion,
            "The record was changed by someone else since you loaded it. "
                + "Refresh to see the latest version and reapply your changes.");
}
