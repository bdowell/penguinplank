using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Inventory;

/// <summary>
/// The EF Core implementation of <see cref="IStockCommandService"/>. Each command validates with the pure
/// policies, appends one ledger movement with its lines, applies the balance changes, and moves serialized
/// pieces, all inside one <see cref="ITransactionRunner"/> transaction (requirements 1.1, 1.3 to 1.8, 1.11 to
/// 1.13, 1.15, 2.1, 2.2, 2.3, 2.6, 2.10, 8.12).
/// </summary>
/// <remarks>
/// <para>
/// A decrease is one conditional <c>UPDATE ... WHERE Quantity &gt;= @quantity</c>, so two simultaneous commands
/// can never drive a balance below zero; a zero-row result is reported as
/// <see cref="ErrorCode.InsufficientStock"/>. An increase updates the balance row, or inserts it, under a
/// serializable key lock so two first receipts for the same variant and location cannot both insert.
/// </para>
/// <para>
/// The ledger is append-only: this service only inserts <see cref="InventoryMovement"/> and
/// <see cref="InventoryMovementLine"/> rows and never updates or deletes one. It calculates no cost. Ledger
/// lines carry a cost of zero, balance cost fields are never modified, and a balance created by a Transfer
/// copies the unit cost of the source balance unchanged.
/// </para>
/// <para>
/// When the caller already runs inside a transaction (the sales use case records Sale and Return movements in
/// its own), the work joins that transaction instead of starting one, and the caller's runner rolls it back on
/// a failed result.
/// </para>
/// </remarks>
public sealed class EfStockCommandService : IStockCommandService
{
    // SQL Server error 1205: the transaction was chosen as the victim of a deadlock and rolled back.
    private const int SqlServerDeadlockVictimErrorNumber = 1205;

    // Enough runs for several simultaneous commands on one balance to take turns; a persistent failure still surfaces.
    private const int MaximumDeadlockAttempts = 5;

    private readonly PenguinPlankDbContext _dbContext;
    private readonly ITransactionRunner _transactionRunner;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    /// <param name="dbContext">The scoped EF Core context shared with the transaction runner.</param>
    /// <param name="transactionRunner">Runs each command in one transaction.</param>
    /// <param name="identifierGenerator">Supplies identifiers for new ledger and balance rows.</param>
    /// <param name="timeProvider">Supplies the instant recorded on the movement.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EfStockCommandService(
        PenguinPlankDbContext dbContext,
        ITransactionRunner transactionRunner,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _transactionRunner = transactionRunner;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result valid = FirstFailure(
            StockCommandValidator.ValidateLocationId(request.LocationId, "The location"),
            StockCommandValidator.ValidateLines(request.Lines),
            StockCommandValidator.ValidateReasonLength(request.Reason));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<Guid>(valid.Error));
        }

        var plan = new MovementPlan(MovementType.Receipt, null, request.LocationId, request.Lines, request.Reason, null);
        return ExecuteAsync(plan, actor, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result valid = FirstFailure(
            StockCommandValidator.ValidateTransferLocations(request.SourceLocationId, request.DestinationLocationId),
            StockCommandValidator.ValidateLines(request.Lines),
            StockCommandValidator.ValidateReasonLength(request.Reason));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<Guid>(valid.Error));
        }

        var plan = new MovementPlan(
            MovementType.Transfer,
            request.SourceLocationId,
            request.DestinationLocationId,
            request.Lines,
            request.Reason,
            null);
        return ExecuteAsync(plan, actor, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        return RecordSignedCorrectionAsync(
            request.LocationId,
            request.VariantId,
            request.PieceId,
            request.SignedQuantity,
            request.Reason,
            actor,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result valid = FirstFailure(
            StockCommandValidator.ValidateRemovalType(request.MovementType),
            StockCommandValidator.ValidateLocationId(request.SourceLocationId, "The source location"),
            StockCommandValidator.ValidateLines(request.Lines),
            StockCommandValidator.ValidateReasonLength(request.Reason));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<Guid>(valid.Error));
        }

        var plan = new MovementPlan(request.MovementType, request.SourceLocationId, null, request.Lines, request.Reason, null);
        return ExecuteAsync(plan, actor, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result valid = FirstFailure(
            request.SaleId == Guid.Empty ? Result.Failure(ErrorCode.Validation, "A sale is required.") : Result.Success(),
            StockCommandValidator.ValidateLocationId(request.SourceLocationId, "The source location"),
            StockCommandValidator.ValidateLines(request.Lines));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<Guid>(valid.Error));
        }

        var plan = new MovementPlan(MovementType.Sale, request.SourceLocationId, null, request.Lines, null, request.SaleId);
        return ExecuteAsync(plan, actor, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        Result valid = FirstFailure(
            request.SaleId == Guid.Empty ? Result.Failure(ErrorCode.Validation, "A sale is required.") : Result.Success(),
            StockCommandValidator.ValidateLocationId(request.DestinationLocationId, "The destination location"),
            StockCommandValidator.ValidateLines(request.Lines),
            StockCommandValidator.ValidateReasonLength(request.Reason));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<Guid>(valid.Error));
        }

        var plan = new MovementPlan(MovementType.Return, null, request.DestinationLocationId, request.Lines, request.Reason, request.SaleId);
        return ExecuteAsync(plan, actor, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        return RecordSignedCorrectionAsync(
            request.LocationId,
            request.VariantId,
            request.PieceId,
            request.SignedQuantity,
            request.Reason,
            actor,
            cancellationToken);
    }

    private static Result FirstFailure(params Result[] results)
    {
        foreach (Result result in results)
        {
            if (result.IsFailure)
            {
                return result;
            }
        }

        return Result.Success();
    }

    private Task<Result<Guid>> RecordSignedCorrectionAsync(
        Guid locationId,
        Guid variantId,
        Guid? pieceId,
        int signedQuantity,
        string? reason,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        Result valid = FirstFailure(
            StockCommandValidator.ValidateLocationId(locationId, "The location"),
            StockCommandValidator.ValidateSignedAdjustment(variantId, signedQuantity, reason));
        if (valid.IsFailure)
        {
            return Task.FromResult(Result.Failure<Guid>(valid.Error));
        }

        // A positive correction adds stock at the location; a negative one removes it.
        bool isIncrease = signedQuantity > 0;
        var line = new StockLineRequest { VariantId = variantId, PieceId = pieceId, Quantity = Math.Abs(signedQuantity) };
        var plan = new MovementPlan(
            MovementType.Correction,
            isIncrease ? null : locationId,
            isIncrease ? locationId : null,
            [line],
            reason,
            null);
        return ExecuteAsync(plan, actor, cancellationToken);
    }

    private async Task<Result<Guid>> ExecuteAsync(MovementPlan plan, ActorContext actor, CancellationToken cancellationToken)
    {
        // A caller that already owns a transaction (the sales use case) is joined; its runner rolls back
        // on a failed result. Otherwise this command owns one.
        if (_dbContext.Database.CurrentTransaction is not null)
        {
            return await ApplyAsync(plan, actor, cancellationToken).ConfigureAwait(false);
        }

        // Concurrent commands on the same balances can make SQL Server choose one as a deadlock victim. The
        // victim's transaction is rolled back with no effect, so running the command again is safe.
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await _transactionRunner.RunAsync(token => ApplyAsync(plan, actor, token), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (attempt < MaximumDeadlockAttempts && IsDeadlockVictim(exception))
            {
                // Run again in a fresh transaction. The runner has already rolled back and cleared tracked changes.
            }
        }
    }

    private static bool IsDeadlockVictim(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlException && sqlException.Number == SqlServerDeadlockVictimErrorNumber)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<Result<Guid>> ApplyAsync(MovementPlan plan, ActorContext actor, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();

        Result locationsResult = await CheckLocationsAsync(plan, cancellationToken).ConfigureAwait(false);
        if (locationsResult.IsFailure)
        {
            return Result.Failure<Guid>(locationsResult.Error);
        }

        Result<Dictionary<Guid, ProductPiece>> piecesResult =
            await CheckLinesAndLoadPiecesAsync(plan, cancellationToken).ConfigureAwait(false);
        if (piecesResult.IsFailure)
        {
            return Result.Failure<Guid>(piecesResult.Error);
        }

        Result balancesResult = await ApplyBalanceChangesAsync(plan, now, cancellationToken).ConfigureAwait(false);
        if (balancesResult.IsFailure)
        {
            return Result.Failure<Guid>(balancesResult.Error);
        }

        foreach (ProductPiece piece in piecesResult.Value.Values)
        {
            piece.CurrentLocationId = plan.DestinationLocationId;
            piece.UpdatedAtUtc = now;
        }

        var movement = new InventoryMovement
        {
            Id = _identifierGenerator.NewId(),
            MovementType = plan.Type.ToString(),
            MovementDate = now,
            ActorId = actor.UserId,
            Reason = plan.Reason,
            RelatedSaleId = plan.RelatedSaleId,
            SourceLocationId = plan.SourceLocationId,
            DestinationLocationId = plan.DestinationLocationId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        _dbContext.InventoryMovements.Add(movement);

        foreach (StockLineRequest line in plan.Lines)
        {
            _dbContext.InventoryMovementLines.Add(new InventoryMovementLine
            {
                Id = _identifierGenerator.NewId(),
                InventoryMovementId = movement.Id,
                VariantId = line.VariantId,
                PieceId = line.PieceId,
                Quantity = line.Quantity,
                CarriedCost = 0m,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure<Guid>(
                ErrorCode.StaleVersion,
                "A piece was changed by another command. Refresh and try again.");
        }

        return Result.Success(movement.Id);
    }

    private async Task<Result> CheckLocationsAsync(MovementPlan plan, CancellationToken cancellationToken)
    {
        Guid[] locationIds = new[] { plan.SourceLocationId, plan.DestinationLocationId }
            .OfType<Guid>()
            .Distinct()
            .ToArray();

        Dictionary<Guid, bool> activeById = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => locationIds.Contains(location.Id))
            .ToDictionaryAsync(location => location.Id, location => location.ActiveFlag, cancellationToken)
            .ConfigureAwait(false);

        foreach (Guid locationId in locationIds)
        {
            if (!activeById.TryGetValue(locationId, out bool isActive))
            {
                return Result.Failure(ErrorCode.NotFound, "The location does not exist.");
            }

            Result archived = ArchivedMasterDataPolicy.CanTransact(isActive);
            if (archived.IsFailure)
            {
                return archived;
            }
        }

        return Result.Success();
    }

    private async Task<Result<Dictionary<Guid, ProductPiece>>> CheckLinesAndLoadPiecesAsync(
        MovementPlan plan,
        CancellationToken cancellationToken)
    {
        Guid[] variantIds = plan.Lines.Select(line => line.VariantId).Distinct().ToArray();
        var variants = await _dbContext.ProductVariants
            .AsNoTracking()
            .Where(variant => variantIds.Contains(variant.Id))
            .Select(variant => new { variant.Id, variant.ActiveFlag, variant.TrackingMode })
            .ToDictionaryAsync(variant => variant.Id, cancellationToken)
            .ConfigureAwait(false);

        // The Where above keeps only lines with a piece.
        Guid[] pieceIds = plan.Lines.Where(line => line.PieceId is not null).Select(line => line.PieceId!.Value).ToArray();
        Dictionary<Guid, ProductPiece> pieces = pieceIds.Length == 0
            ? []
            : await _dbContext.ProductPieces
                .Where(piece => pieceIds.Contains(piece.Id))
                .ToDictionaryAsync(piece => piece.Id, cancellationToken)
                .ConfigureAwait(false);

        foreach (StockLineRequest line in plan.Lines)
        {
            if (!variants.TryGetValue(line.VariantId, out var variant))
            {
                return Result.Failure<Dictionary<Guid, ProductPiece>>(ErrorCode.NotFound, "The variant does not exist.");
            }

            Result lineFailure = FirstFailure(
                ArchivedMasterDataPolicy.CanTransact(variant.ActiveFlag),
                StockCommandValidator.ValidateLineForTrackingMode(variant.TrackingMode, line));
            if (lineFailure.IsFailure)
            {
                return Result.Failure<Dictionary<Guid, ProductPiece>>(lineFailure.Error);
            }

            if (line.PieceId is not Guid pieceId)
            {
                continue;
            }

            if (!pieces.TryGetValue(pieceId, out ProductPiece? piece) || piece.VariantId != line.VariantId)
            {
                return Result.Failure<Dictionary<Guid, ProductPiece>>(ErrorCode.NotFound, "The piece does not exist for the variant.");
            }

            Result pieceFailure = FirstFailure(
                ArchivedMasterDataPolicy.CanTransact(piece.ActiveFlag),
                ValidatePieceLocation(piece, plan));
            if (pieceFailure.IsFailure)
            {
                return Result.Failure<Dictionary<Guid, ProductPiece>>(pieceFailure.Error);
            }
        }

        return Result.Success(pieces);
    }

    // A piece may only leave the location it is in. A piece entering stock has no current location.
    private static Result ValidatePieceLocation(ProductPiece piece, MovementPlan plan) =>
        plan.SourceLocationId is Guid sourceLocationId
            ? PieceLocationPolicy.ValidateSourceMatchesCurrentLocation(piece.CurrentLocationId, sourceLocationId)
            : piece.CurrentLocationId is null
                ? Result.Success()
                : Result.Failure(ErrorCode.SerializedPieceUnavailable, "The piece is already held at a location.");

    private async Task<Result> ApplyBalanceChangesAsync(MovementPlan plan, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // One change per variant, in a fixed order so concurrent commands lock rows consistently.
        (Guid VariantId, int Quantity)[] totals = plan.Lines
            .GroupBy(line => line.VariantId)
            .Select(group => (VariantId: group.Key, Quantity: group.Sum(line => line.Quantity)))
            .OrderBy(total => total.VariantId)
            .ToArray();

        if (plan.SourceLocationId is Guid sourceLocationId)
        {
            foreach ((Guid variantId, int quantity) in totals)
            {
                int rows = await _dbContext.Database
                    .ExecuteSqlInterpolatedAsync(
                        $"""
                        UPDATE [InventoryBalances]
                        SET [Quantity] = [Quantity] - {quantity}, [UpdatedAtUtc] = {now}
                        WHERE [VariantId] = {variantId} AND [LocationId] = {sourceLocationId} AND [Quantity] >= {quantity}
                        """,
                        cancellationToken)
                    .ConfigureAwait(false);

                if (rows == 0)
                {
                    return Result.Failure(ErrorCode.InsufficientStock, "There is not enough stock at the source location.");
                }
            }
        }

        if (plan.DestinationLocationId is Guid destinationLocationId)
        {
            // Only a Transfer carries the source balance's unit cost onto a new destination balance.
            Guid costSourceLocationId = plan.Type == MovementType.Transfer && plan.SourceLocationId is Guid transferSource
                ? transferSource
                : Guid.Empty;

            foreach ((Guid variantId, int quantity) in totals)
            {
                Guid newBalanceId = _identifierGenerator.NewId();
                await _dbContext.Database
                    .ExecuteSqlInterpolatedAsync(
                        $"""
                        UPDATE [InventoryBalances] WITH (UPDLOCK, SERIALIZABLE)
                        SET [Quantity] = [Quantity] + {quantity}, [UpdatedAtUtc] = {now}
                        WHERE [VariantId] = {variantId} AND [LocationId] = {destinationLocationId};
                        IF @@ROWCOUNT = 0
                        INSERT INTO [InventoryBalances]
                            ([Id], [VariantId], [LocationId], [Quantity], [UnitCost], [TotalCost], [CreatedAtUtc], [UpdatedAtUtc])
                        VALUES (
                            {newBalanceId}, {variantId}, {destinationLocationId}, {quantity},
                            ISNULL((SELECT TOP (1) [UnitCost] FROM [InventoryBalances]
                                    WHERE [VariantId] = {variantId} AND [LocationId] = {costSourceLocationId}), 0),
                            0, {now}, {now});
                        """,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return Result.Success();
    }

    private sealed record MovementPlan(
        MovementType Type,
        Guid? SourceLocationId,
        Guid? DestinationLocationId,
        IReadOnlyList<StockLineRequest> Lines,
        string? Reason,
        Guid? RelatedSaleId);
}
