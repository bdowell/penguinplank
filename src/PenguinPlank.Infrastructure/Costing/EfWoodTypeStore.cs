using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Costing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Costing;

/// <summary>Persists the wood type list as priced wood species in SQL Server.</summary>
public sealed class EfWoodTypeStore : IWoodTypeStore
{
    private const string DuplicateNameMessage = "A wood type with this name already exists.";

    private readonly PenguinPlankDbContext _context;
    private readonly IConcurrentUpdateExecutor _concurrency;
    private readonly IIdentifierGenerator _ids;
    private readonly TimeProvider _clock;

    /// <summary>Initializes the store.</summary>
    public EfWoodTypeStore(PenguinPlankDbContext context, IConcurrentUpdateExecutor concurrency, IIdentifierGenerator ids, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(concurrency);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(clock);
        _context = context;
        _concurrency = concurrency;
        _ids = ids;
        _clock = clock;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<WoodTypeRecord>> ListAsync(bool includeArchived, CancellationToken cancellationToken)
    {
        List<WoodSpecies> rows = await _context.WoodSpecies.AsNoTracking()
            .Where(wood => includeArchived || wood.ActiveFlag)
            .OrderBy(wood => wood.Name)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(wood => new WoodTypeRecord(
            wood.Id, wood.Name, wood.PricePerBoardFoot, wood.ActiveFlag, ETag.Encode(wood.RowVersion)))];
    }

    /// <inheritdoc />
    public async Task<Result> CreateAsync(WoodTypeDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (await _context.WoodSpecies.AnyAsync(wood => wood.Name == draft.Name, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure(ErrorCode.Validation, DuplicateNameMessage);
        }

        DateTimeOffset now = _clock.GetUtcNow();
        _context.WoodSpecies.Add(new WoodSpecies
        {
            Id = _ids.NewId(),
            Name = draft.Name,
            PricePerBoardFoot = draft.PricePerBoardFoot,
            ActiveFlag = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (IsDuplicate(exception))
        {
            _context.ChangeTracker.Clear();
            return Result.Failure(ErrorCode.Validation, DuplicateNameMessage);
        }
    }

    /// <inheritdoc />
    public async Task<Result> UpdateAsync(Guid id, WoodTypeDraft draft, byte[] expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(expectedVersion);
        WoodSpecies? wood = await _context.WoodSpecies
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken).ConfigureAwait(false);
        if (wood is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The wood type does not exist.");
        }

        if (await _context.WoodSpecies.AnyAsync(candidate => candidate.Id != id && candidate.Name == draft.Name, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure(ErrorCode.Validation, DuplicateNameMessage);
        }

        wood.Name = draft.Name;
        wood.PricePerBoardFoot = draft.PricePerBoardFoot;
        wood.ActiveFlag = draft.IsActive;
        wood.UpdatedAtUtc = _clock.GetUtcNow();
        _context.Entry(wood).Property(item => item.UpdatedAtUtc).IsModified = true;
        try
        {
            return await _concurrency.ExecuteAsync(wood, expectedVersion, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (IsDuplicate(exception))
        {
            _context.ChangeTracker.Clear();
            return Result.Failure(ErrorCode.Validation, DuplicateNameMessage);
        }
    }

    private static bool IsDuplicate(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
