using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Inventory;

/// <summary>
/// The EF Core implementation of <see cref="IInventoryReader"/>: parameterized, no-tracking queries that
/// materialize into Application read models, so no <c>IQueryable</c> or EF entity leaves the boundary
/// (requirements 1.9, 2.12, 15.2).
/// </summary>
/// <remarks>
/// <para>
/// Lists apply the normalized <see cref="PageRequest"/> (default 50, maximum 200) and return the total
/// matching count. Balances sort by variant, then Location, then identifier. Movements sort by movement date
/// then identifier, in the requested <see cref="SortDirection"/> (oldest first by default). Each ordering ends in the identifier so pages never overlap.
/// </para>
/// <para>
/// Cost fields (<see cref="InventoryBalanceView.UnitCost"/>, <see cref="InventoryBalanceView.TotalCost"/>,
/// <see cref="InventoryMovementLineView.CarriedCost"/>) are populated only for an Owner and are left
/// <see langword="null"/> for Staff.
/// </para>
/// <para>
/// A ledger line adds to a Location when the movement's destination is that Location and removes from it when
/// the movement's source is that Location. <see cref="ReplayBalanceAsync"/> feeds those signed lines to
/// <see cref="BalanceProjectionPolicy"/>.
/// </para>
/// </remarks>
public sealed class EfInventoryReader : IInventoryReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfInventoryReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public Task<Guid?> GetWorkshopLocationIdAsync(CancellationToken cancellationToken) =>
        WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken);

    /// <inheritdoc />
    public async Task<Result<Page<InventoryBalanceView>>> ListBalancesAsync(
        InventoryBalanceQuery query,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(actor);

        PageRequest page = query.Page.Normalize();
        bool includeCosts = StaffFieldExclusionPolicy.CanViewOwnerFields(actor.Role);

        IQueryable<InventoryBalance> filtered = _dbContext.InventoryBalances.AsNoTracking();
        if (query.VariantId is Guid variantId)
        {
            filtered = filtered.Where(balance => balance.VariantId == variantId);
        }

        if (query.LocationId is Guid locationId)
        {
            filtered = filtered.Where(balance => balance.LocationId == locationId);
        }

        long totalCount = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        List<InventoryBalance> balances = await filtered
            .OrderBy(balance => balance.VariantId)
            .ThenBy(balance => balance.LocationId)
            .ThenBy(balance => balance.Id)
            .Skip(page.Skip)
            .Take(page.Take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        InventoryBalanceView[] items = [.. balances.Select(balance => new InventoryBalanceView
        {
            BalanceId = balance.Id,
            VariantId = balance.VariantId,
            LocationId = balance.LocationId,
            Quantity = balance.Quantity,
            UnitCost = includeCosts ? balance.UnitCost : null,
            TotalCost = includeCosts ? balance.TotalCost : null,
            ETagToken = ETag.Encode(balance.RowVersion),
        })];

        return Result.Success(Page.Create(items, totalCount, page));
    }

    /// <inheritdoc />
    public async Task<Result<int>> GetAvailableQuantityAsync(Guid variantId, CancellationToken cancellationToken)
    {
        if (variantId == Guid.Empty)
        {
            return Result.Failure<int>(ErrorCode.Validation, "A variant is required.");
        }

        Guid? workshopLocationId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        if (workshopLocationId is not Guid locationId)
        {
            return Result.Success(0);
        }

        int workshopQuantity = await _dbContext.InventoryBalances
            .AsNoTracking()
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        long activeAllocatedQuantity = await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(allocation => allocation.VariantId == variantId && allocation.State == AllocationState.Reserved)
            .SumAsync(allocation => (long)(allocation.AllocatedQuantity - allocation.FulfilledQuantity), cancellationToken)
            .ConfigureAwait(false);

        int boundedAllocatedQuantity = (int)Math.Min(int.MaxValue, Math.Max(0L, activeAllocatedQuantity));
        return Result.Success(AvailableStockPolicy.CalculateAvailable(
            Math.Max(0, workshopQuantity),
            boundedAllocatedQuantity));
    }

    /// <inheritdoc />
    public async Task<Result<Page<InventoryMovementView>>> ListMovementsAsync(
        InventoryMovementQuery query,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(actor);

        PageRequest page = query.Page.Normalize();
        bool includeCosts = StaffFieldExclusionPolicy.CanViewOwnerFields(actor.Role);

        IQueryable<InventoryMovement> filtered = _dbContext.InventoryMovements.AsNoTracking();
        if (query.VariantId is Guid variantId)
        {
            filtered = filtered.Where(movement => _dbContext.InventoryMovementLines
                .Any(line => line.InventoryMovementId == movement.Id && line.VariantId == variantId));
        }

        if (query.LocationId is Guid locationId)
        {
            filtered = filtered.Where(movement =>
                movement.SourceLocationId == locationId || movement.DestinationLocationId == locationId);
        }

        if (query.MovementType is MovementType movementType)
        {
            string stored = movementType.ToString();
            filtered = filtered.Where(movement => movement.MovementType == stored);
        }

        if (query.FromDate is DateTimeOffset fromDate)
        {
            filtered = filtered.Where(movement => movement.MovementDate >= fromDate);
        }

        if (query.ToDate is DateTimeOffset toDate)
        {
            filtered = filtered.Where(movement => movement.MovementDate < toDate);
        }

        long totalCount = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        IOrderedQueryable<InventoryMovement> ordered = page.SortDirection == SortDirection.Descending
            ? filtered.OrderByDescending(movement => movement.MovementDate)
            : filtered.OrderBy(movement => movement.MovementDate);

        List<InventoryMovement> movements = await ordered
            .ThenBy(movement => movement.Id)
            .Skip(page.Skip)
            .Take(page.Take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Guid[] movementIds = [.. movements.Select(movement => movement.Id)];
        List<InventoryMovementLine> lines = await _dbContext.InventoryMovementLines
            .AsNoTracking()
            .Where(line => movementIds.Contains(line.InventoryMovementId))
            .OrderBy(line => line.CreatedAtUtc)
            .ThenBy(line => line.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        ILookup<Guid, InventoryMovementLine> linesByMovement = lines.ToLookup(line => line.InventoryMovementId);

        InventoryMovementView[] items = [.. movements.Select(movement => new InventoryMovementView
        {
            MovementId = movement.Id,
            MovementType = Enum.Parse<MovementType>(movement.MovementType),
            MovementDate = movement.MovementDate,
            ActorId = movement.ActorId,
            Reason = movement.Reason,
            RelatedSaleId = movement.RelatedSaleId,
            SourceLocationId = movement.SourceLocationId,
            DestinationLocationId = movement.DestinationLocationId,
            Lines = [.. linesByMovement[movement.Id].Select(line => new InventoryMovementLineView
            {
                LineId = line.Id,
                VariantId = line.VariantId,
                PieceId = line.PieceId,
                Quantity = line.Quantity,
                CarriedCost = includeCosts ? line.CarriedCost : null,
            })],
        })];

        return Result.Success(Page.Create(items, totalCount, page));
    }

    /// <inheritdoc />
    public async Task<Result<int>> ReplayBalanceAsync(
        Guid variantId,
        Guid locationId,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (variantId == Guid.Empty || locationId == Guid.Empty)
        {
            return Result.Failure<int>(ErrorCode.Validation, "A variant and a location are required.");
        }

        var rows = await _dbContext.InventoryMovementLines
            .AsNoTracking()
            .Where(line => line.VariantId == variantId)
            .Join(
                _dbContext.InventoryMovements.Where(movement =>
                    movement.SourceLocationId == locationId || movement.DestinationLocationId == locationId),
                line => line.InventoryMovementId,
                movement => movement.Id,
                (line, movement) => new
                {
                    movement.MovementType,
                    movement.SourceLocationId,
                    movement.DestinationLocationId,
                    line.Quantity,
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        SignedMovementLine[] signed = [.. rows.Select(row => new SignedMovementLine(
            Enum.Parse<MovementType>(row.MovementType),
            SignedQuantityAt(locationId, row.SourceLocationId, row.DestinationLocationId, row.Quantity)))];

        try
        {
            return Result.Success(BalanceProjectionPolicy.Replay(signed));
        }
        catch (OverflowException)
        {
            return Result.Failure<int>(ErrorCode.Validation, "The ledger total exceeds the supported quantity range.");
        }
    }

    // A movement adds to its destination and removes from its source. Transfers never share the two.
    private static int SignedQuantityAt(Guid locationId, Guid? sourceLocationId, Guid? destinationLocationId, int quantity) =>
        destinationLocationId == locationId ? quantity : sourceLocationId == locationId ? -quantity : 0;
}
