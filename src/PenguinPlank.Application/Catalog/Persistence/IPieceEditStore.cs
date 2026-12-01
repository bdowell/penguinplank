using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Catalog.Persistence;

/// <summary>
/// The narrow persistence boundary the update-piece use case depends on to <b>load the facts</b>
/// its pure policies decide against and to <b>commit the accepted edit</b> under optimistic
/// concurrency.
/// </summary>
/// <remarks>
/// It is separate from <see cref="ICatalogPieceStore"/>, which serves piece creation, so each
/// boundary keeps one responsibility (coding-standards §2). No EF entity, <c>IQueryable</c>, or
/// <c>DbContext</c> crosses it.
/// </remarks>
public interface IPieceEditStore
{
    /// <summary>Loads the facts about a piece, or <see langword="null"/> when no piece matches.</summary>
    /// <param name="pieceId">The piece identifier.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The facts, or <see langword="null"/> when no piece matches.</returns>
    Task<PieceEditFacts?> GetPieceEditFactsAsync(Guid pieceId, CancellationToken cancellationToken);

    /// <summary>
    /// Applies an accepted edit, requiring the stored row version to equal
    /// <paramref name="expectedRowVersion"/>.
    /// </summary>
    /// <param name="request">The decided edit values.</param>
    /// <param name="expectedRowVersion">The decoded <c>If-Match</c> row version.</param>
    /// <param name="updatedAtUtc">The instant to stamp as the update time.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A success, or a failure carrying <see cref="ErrorCode.StaleVersion"/> when the piece changed
    /// since it was read, or <see cref="ErrorCode.Validation"/> when it no longer exists.
    /// </returns>
    Task<Result> SaveEditAsync(
        UpdatePieceRequest request,
        byte[] expectedRowVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken);
}
