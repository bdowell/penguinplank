using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Typed client for editing a piece through <c>PATCH /api/v1/pieces/{id}</c>.
/// </summary>
/// <remarks>
/// It is a narrow boundary beside <see cref="ICatalogApiClient"/>, which serves the catalog reads
/// and the other edits. Like those, the edit takes the <c>ETag</c> from the record last read and
/// surfaces a changed record as <see cref="ApiErrorKind.StaleVersion"/>. Pass the same idempotency
/// key when resubmitting after a <see cref="ApiErrorKind.Connectivity"/> failure. No operation is
/// queued for later replay.
/// </remarks>
public interface IPieceEditApiClient
{
    /// <summary>Edits a piece.</summary>
    /// <param name="pieceId">The piece id.</param>
    /// <param name="request">The new values.</param>
    /// <param name="eTag">The <c>ETag</c> of the version being edited.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success, or <see cref="ApiErrorKind.StaleVersion"/> when the piece changed.</returns>
    Task<ApiResult> UpdatePieceAsync(Guid pieceId, UpdatePieceContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);
}
