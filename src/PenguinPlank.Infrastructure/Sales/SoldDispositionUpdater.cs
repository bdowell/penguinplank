using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The one conditional update that ends a piece's Sold disposition. A return and a reversal both use it, so the rule
/// that only a piece that is still Sold can be released lives in one place.
/// </summary>
internal static class SoldDispositionUpdater
{
    /// <summary>
    /// Sets the piece to Returned with <c>UPDATE ... WHERE SaleDisposition = 'Sold'</c>. Only one command can match the
    /// row. The piece is never tracked first, so the stock command that follows loads it with the row version the update
    /// produced.
    /// </summary>
    /// <param name="dbContext">The scoped context, inside the caller's transaction.</param>
    /// <param name="pieceId">The piece identifier.</param>
    /// <param name="now">The instant recorded as the update time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or <see cref="ErrorCode.SerializedPieceUnavailable"/> when the piece was no longer Sold.</returns>
    public static async Task<Result> EndAsync(
        PenguinPlankDbContext dbContext,
        Guid pieceId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string sold = SaleDisposition.Sold.ToString();
        string returned = SaleDisposition.Returned.ToString();

        int rows = await dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE [ProductPieces]
                SET [SaleDisposition] = {returned}, [UpdatedAtUtc] = {now}
                WHERE [Id] = {pieceId} AND [SaleDisposition] = {sold}
                """,
                cancellationToken)
            .ConfigureAwait(false);
        return rows == 1
            ? Result.Success()
            : Result.Failure(ErrorCode.SerializedPieceUnavailable, "The serialized piece is not currently sold.");
    }
}
