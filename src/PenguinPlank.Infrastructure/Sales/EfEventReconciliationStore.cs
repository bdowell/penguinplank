using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Sales;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Sales;

/// <summary>
/// The EF Core implementation of <see cref="IEventReconciliationStore"/>: parameterized reads of the ledger movements
/// at an Event Location, and the writes of counts, resolutions, and the closure (requirements 12.1, 12.2, 12.5, 12.7).
/// </summary>
/// <remarks>
/// <para>
/// <b>Source of figures.</b> An open Event's opening quantity and movement totals are computed from the ledger at read
/// time, so they always equal the Location's ledger balance. A closed Event reports the lines stored when it closed,
/// because stock returned after closing must not rewrite the reconciled record.
/// </para>
/// <para>
/// <b>Serialization.</b> <see cref="LockAndReadFactsAsync"/> takes <c>UPDLOCK, ROWLOCK</c> on the Event row, which the
/// caller's transaction holds until it ends. Counts, resolutions, and a closure of one Event therefore queue. Sales
/// at the Event read the Event under a shared lock, so a close waits for sales in flight and a later sale sees the
/// Closed status.
/// </para>
/// <para>
/// The store captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfEventReconciliationStore : IEventReconciliationStore
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly IConcurrentUpdateExecutor _concurrentUpdateExecutor;

    /// <summary>Creates the store over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context shared with the caller's transaction.</param>
    /// <param name="identifierGenerator">Supplies identifiers of new rows.</param>
    /// <param name="concurrentUpdateExecutor">Saves the closure under the Event row version.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public EfEventReconciliationStore(
        PenguinPlankDbContext dbContext,
        IIdentifierGenerator identifierGenerator,
        IConcurrentUpdateExecutor concurrentUpdateExecutor)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(concurrentUpdateExecutor);

        _dbContext = dbContext;
        _identifierGenerator = identifierGenerator;
        _concurrentUpdateExecutor = concurrentUpdateExecutor;
    }

    /// <inheritdoc />
    public Task<EventReconciliationFacts?> PreviewAsync(Guid eventId, CancellationToken cancellationToken) =>
        ReadFactsAsync(eventId, cancellationToken);

    /// <inheritdoc />
    public async Task<EventReconciliationFacts?> LockAndReadFactsAsync(Guid eventId, CancellationToken cancellationToken)
    {
        await _dbContext.Database
            .ExecuteSqlInterpolatedAsync(
                $"SELECT [Id] FROM [Events] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {eventId}",
                cancellationToken)
            .ConfigureAwait(false);
        return await ReadFactsAsync(eventId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<Guid>> RecordCountAsync(RecordedCount count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(count);

        bool variantExists = await _dbContext.ProductVariants
            .AsNoTracking()
            .AnyAsync(variant => variant.Id == count.Line.VariantId, cancellationToken)
            .ConfigureAwait(false);
        if (!variantExists)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The variant does not exist.");
        }

        EventReconciliation reconciliation = await GetOrAddReconciliationAsync(count.EventId, count.RecordedAtUtc, cancellationToken)
            .ConfigureAwait(false);
        EventReconciliationLine line = await GetOrAddLineAsync(reconciliation.Id, count.Line.VariantId, count.RecordedAtUtc, cancellationToken)
            .ConfigureAwait(false);

        ApplySnapshot(line, count.Line, count.RecordedAtUtc);
        line.VarianceResolutionReason = null;
        line.VarianceResolvedBy = null;

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success(reconciliation.Id);
    }

    /// <inheritdoc />
    public async Task<Result> ApproveVarianceResolutionAsync(VarianceResolutionRecord resolution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        EventReconciliationLine? line = await (
                from candidate in _dbContext.EventReconciliationLines
                join reconciliation in _dbContext.EventReconciliations on candidate.EventReconciliationId equals reconciliation.Id
                where reconciliation.EventId == resolution.EventId && candidate.VariantId == resolution.VariantId
                select candidate)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (line is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The variant has no recorded count.");
        }

        line.Variance = resolution.Variance;
        line.VarianceResolutionReason = resolution.Reason;
        line.VarianceResolvedBy = resolution.ApprovedBy;
        line.UpdatedAtUtc = resolution.ApprovedAtUtc;

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <inheritdoc />
    public async Task<Result<Guid>> CloseEventAsync(
        EventClosureRecord closure,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(closure);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        Event? marketEvent = await _dbContext.Events
            .SingleOrDefaultAsync(candidate => candidate.Id == closure.EventId, cancellationToken)
            .ConfigureAwait(false);
        if (marketEvent is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The event does not exist.");
        }

        EventReconciliation reconciliation = await GetOrAddReconciliationAsync(closure.EventId, closure.ClosedAtUtc, cancellationToken)
            .ConfigureAwait(false);
        foreach (ReconciliationLineSnapshot snapshot in closure.Lines)
        {
            EventReconciliationLine line = await GetOrAddLineAsync(reconciliation.Id, snapshot.VariantId, closure.ClosedAtUtc, cancellationToken)
                .ConfigureAwait(false);
            ApplySnapshot(line, snapshot, closure.ClosedAtUtc);
        }

        // The header totals are whole units, summed over the counted variants.
        reconciliation.ExpectedTotal = closure.Lines.Sum(snapshot => snapshot.ExpectedEndingQuantity);
        reconciliation.CountedTotal = closure.Lines.Sum(snapshot => snapshot.CountedQuantity ?? 0);
        reconciliation.Variance = closure.Lines.Sum(snapshot => snapshot.Variance ?? 0);
        reconciliation.UpdatedAtUtc = closure.ClosedAtUtc;

        marketEvent.Status = EventStatusNames.ToStored(EventStatus.Closed);
        marketEvent.UpdatedAtUtc = closure.ClosedAtUtc;

        Result saved = await _concurrentUpdateExecutor
            .ExecuteAsync(marketEvent, expectedRowVersion, cancellationToken)
            .ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<Guid>(saved.Error) : Result.Success(reconciliation.Id);
    }

    private async Task<EventReconciliationFacts?> ReadFactsAsync(Guid eventId, CancellationToken cancellationToken)
    {
        var row = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => candidate.Id == eventId)
            .Select(candidate => new { candidate.Status, candidate.RowVersion })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        EventStatus status = EventStatusNames.FromStored(row.Status);
        Guid? eventLocationId = await _dbContext.Locations
            .AsNoTracking()
            .Where(location => location.Type == LocationType.Event && location.EventId == eventId)
            .Select(location => (Guid?)location.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        Guid? reconciliationId = await _dbContext.EventReconciliations
            .AsNoTracking()
            .Where(candidate => candidate.EventId == eventId)
            .OrderBy(candidate => candidate.CreatedAtUtc)
            .ThenBy(candidate => candidate.Id)
            .Select(candidate => (Guid?)candidate.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        List<EventReconciliationLine> stored = reconciliationId is Guid storedId
            ? await _dbContext.EventReconciliationLines
                .AsNoTracking()
                .Where(line => line.EventReconciliationId == storedId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false)
            : [];

        Dictionary<Guid, SignedMovementTotals> ledgerTotals = status == EventStatus.Closed || eventLocationId is null
            ? []
            : await ReadLedgerTotalsAsync(eventLocationId.Value, cancellationToken).ConfigureAwait(false);

        Guid[] variantIds = [.. ledgerTotals.Keys.Union(stored.Select(line => line.VariantId))];
        Dictionary<Guid, string?> labels = variantIds.Length == 0
            ? []
            : await _dbContext.ProductVariants
                .AsNoTracking()
                .Where(variant => variantIds.Contains(variant.Id))
                .Select(variant => new { variant.Id, Label = variant.Name ?? variant.Sku })
                .ToDictionaryAsync(variant => variant.Id, variant => (string?)variant.Label, cancellationToken)
                .ConfigureAwait(false);

        Dictionary<Guid, EventReconciliationLine> storedByVariant = stored.ToDictionary(line => line.VariantId);
        List<VariantReconciliationFacts> variants = [];
        foreach (Guid variantId in variantIds)
        {
            storedByVariant.TryGetValue(variantId, out EventReconciliationLine? line);
            labels.TryGetValue(variantId, out string? label);

            variants.Add(status == EventStatus.Closed && line is not null
                ? ToStoredFacts(line, label)
                : new VariantReconciliationFacts(
                    variantId,
                    label,
                    EventReconciliationPolicy.EventLocationOpeningQuantity,
                    ledgerTotals.GetValueOrDefault(variantId, SignedMovementTotals.Empty),
                    line?.CountedQuantity,
                    line?.Variance,
                    line?.VarianceResolutionReason,
                    line?.VarianceResolvedBy));
        }

        return new EventReconciliationFacts(eventId, status, row.RowVersion, eventLocationId, reconciliationId, variants);
    }

    private async Task<Dictionary<Guid, SignedMovementTotals>> ReadLedgerTotalsAsync(
        Guid eventLocationId,
        CancellationToken cancellationToken)
    {
        var rows = await (
                from line in _dbContext.InventoryMovementLines.AsNoTracking()
                join movement in _dbContext.InventoryMovements.AsNoTracking() on line.InventoryMovementId equals movement.Id
                where movement.SourceLocationId == eventLocationId || movement.DestinationLocationId == eventLocationId
                select new
                {
                    line.VariantId,
                    movement.MovementType,
                    IsIncoming = movement.DestinationLocationId == eventLocationId,
                    line.Quantity,
                })
            .GroupBy(row => new { row.VariantId, row.MovementType, row.IsIncoming })
            .Select(group => new
            {
                group.Key.VariantId,
                group.Key.MovementType,
                group.Key.IsIncoming,
                Quantity = group.Sum(row => row.Quantity),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(row => row.VariantId)
            .ToDictionary(
                group => group.Key,
                group => LocationMovementTotalsCalculator.Calculate(
                    group.Select(row => new LocationMovementEntry(ParseMovementType(row.MovementType), row.IsIncoming, row.Quantity))));
    }

    private static MovementType ParseMovementType(string stored) =>
        Enum.TryParse(stored, out MovementType type) && Enum.IsDefined(type)
            ? type
            : throw new InvalidOperationException($"The ledger holds an unknown movement type '{stored}'.");

    private static VariantReconciliationFacts ToStoredFacts(EventReconciliationLine line, string? label) =>
        new(
            line.VariantId,
            label,
            line.OpeningQuantity,
            new SignedMovementTotals(
                line.ReceiptsQuantity,
                line.TransfersInQuantity,
                line.RestockedReturnsQuantity,
                line.SalesQuantity,
                line.TransfersOutQuantity,
                line.DonationsQuantity,
                line.DamageQuantity,
                line.CorrectionsQuantity),
            line.CountedQuantity,
            line.Variance,
            line.VarianceResolutionReason,
            line.VarianceResolvedBy);

    private static void ApplySnapshot(EventReconciliationLine line, ReconciliationLineSnapshot snapshot, DateTimeOffset now)
    {
        line.OpeningQuantity = snapshot.OpeningQuantity;
        line.ReceiptsQuantity = snapshot.Totals.Receipts;
        line.TransfersInQuantity = snapshot.Totals.TransfersIn;
        line.RestockedReturnsQuantity = snapshot.Totals.RestockedReturns;
        line.SalesQuantity = snapshot.Totals.Sales;
        line.TransfersOutQuantity = snapshot.Totals.TransfersOut;
        line.DonationsQuantity = snapshot.Totals.Donations;
        line.DamageQuantity = snapshot.Totals.Damage;
        line.CorrectionsQuantity = snapshot.Totals.Corrections;
        line.ExpectedEndingQuantity = snapshot.ExpectedEndingQuantity;
        line.CountedQuantity = snapshot.CountedQuantity;
        line.Variance = snapshot.Variance;
        line.UpdatedAtUtc = now;
    }

    private async Task<EventReconciliation> GetOrAddReconciliationAsync(
        Guid eventId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        EventReconciliation? existing = await _dbContext.EventReconciliations
            .Where(candidate => candidate.EventId == eventId)
            .OrderBy(candidate => candidate.CreatedAtUtc)
            .ThenBy(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        var created = new EventReconciliation
        {
            Id = _identifierGenerator.NewId(),
            EventId = eventId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        _dbContext.EventReconciliations.Add(created);
        return created;
    }

    private async Task<EventReconciliationLine> GetOrAddLineAsync(
        Guid reconciliationId,
        Guid variantId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        EventReconciliationLine? existing = await _dbContext.EventReconciliationLines
            .SingleOrDefaultAsync(
                candidate => candidate.EventReconciliationId == reconciliationId && candidate.VariantId == variantId,
                cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        var created = new EventReconciliationLine
        {
            Id = _identifierGenerator.NewId(),
            EventReconciliationId = reconciliationId,
            VariantId = variantId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        _dbContext.EventReconciliationLines.Add(created);
        return created;
    }
}
