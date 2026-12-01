using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.Catalog.Persistence;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Persistence;

/// <summary>
/// The EF Core implementation of <see cref="IPieceEditStore"/> over the
/// <see cref="PenguinPlankDbContext"/>.
/// </summary>
/// <remarks>
/// The adapter makes no business decision: the update-piece use case applies the dimension and
/// archived rules. It commits through <see cref="IConcurrentUpdateExecutor"/> so a stale
/// <c>If-Match</c> token is refused instead of overwriting newer state (requirements 6.5, 6.6). It
/// captures the scoped context and executor, so it is registered scoped (coding-standards §2).
/// </remarks>
public sealed class EfPieceEditStore : IPieceEditStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store over the scoped context and the concurrency executor.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="concurrentUpdateExecutor">The optimistic-concurrency executor.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfPieceEditStore(PenguinPlankDbContext dbContext, IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);

        _dbContext = dbContext;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public async Task<PieceEditFacts?> GetPieceEditFactsAsync(Guid pieceId, CancellationToken cancellationToken)
    {
        bool? isActive = await _dbContext.ProductPieces
            .AsNoTracking()
            .Where(piece => piece.Id == pieceId)
            .Select(piece => (bool?)piece.ActiveFlag)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return isActive is { } active ? new PieceEditFacts { IsActive = active } : null;
    }

    /// <inheritdoc />
    public async Task<Result> SaveEditAsync(
        UpdatePieceRequest request,
        byte[] expectedRowVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        ProductPiece? piece = await _dbContext.ProductPieces
            .SingleOrDefaultAsync(candidate => candidate.Id == request.PieceId, cancellationToken)
            .ConfigureAwait(false);

        if (piece is null)
        {
            return Result.Failure(ErrorCode.Validation, "The piece does not exist.");
        }

        piece.Length = request.Dimensions?.Length;
        piece.Width = request.Dimensions?.Width;
        piece.Thickness = request.Dimensions?.Thickness;
        piece.Diameter = request.Dimensions?.Diameter;
        piece.DimensionUnit = request.Dimensions?.Unit;
        piece.Finish = request.Finish;
        piece.Story = request.Story;
        piece.Status = request.Status;
        piece.UpdatedAtUtc = updatedAtUtc;

        return await _concurrentUpdateExecutor
            .ExecuteAsync(piece, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
    }
}
