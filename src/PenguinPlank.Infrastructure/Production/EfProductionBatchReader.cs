using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Production;

/// <summary>
/// The EF Core implementation of <see cref="IProductionBatchReader"/>: parameterized, no-tracking queries that
/// materialize into Application read models, so no <c>IQueryable</c> or EF entity leaves the boundary.
/// </summary>
/// <remarks>
/// <para>
/// Lists sort by the requested field and always end with the batch identifier, so pages never overlap. A batch
/// matches the variant filter when any of its lines or sublots produces that variant. Reads project only the
/// columns the models carry, so the stored workflow snapshot is never loaded.
/// </para>
/// <para>
/// A stored target date is anchored at the start of its local day, so it is converted back to a local date in
/// the business timezone. The reader reads and returns only quantities and dates; it exposes no cost
/// (requirement 15.2). It captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfProductionBatchReader : IProductionBatchReader
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly TimeZoneInfo _businessTimeZone;

    /// <summary>Creates the reader.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="businessTimeZone">The zone in which target dates are local calendar dates.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfProductionBatchReader(PenguinPlankDbContext dbContext, TimeZoneInfo businessTimeZone)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(businessTimeZone);

        _dbContext = dbContext;
        _businessTimeZone = businessTimeZone;
    }

    /// <inheritdoc />
    public async Task<Page<ProductionBatchView>> ListAsync(ProductionBatchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        PageRequest page = query.Page.Normalize();
        IQueryable<ProductionBatch> filtered = ApplyFilters(_dbContext.ProductionBatches.AsNoTracking(), query);

        long totalCount = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);

        var rows = await ApplySort(filtered, query)
            .Skip(page.Skip)
            .Take(page.Take)
            .Select(batch => new
            {
                batch.Id,
                batch.ProductionWorkflowId,
                batch.Status,
                batch.Priority,
                batch.TargetDate,
                batch.PlannedQuantity,
                batch.CompletedQuantity,
                batch.CreatedAtUtc,
                batch.RowVersion,
                batch.VariantId,
                batch.SourceOrderChannel,
                batch.SourceOrderId,
                batch.SourceOrderNumber,
                batch.EventId,
                batch.TargetDateFromEvent,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        Dictionary<Guid, BatchEventFacts> events = await BatchEventFactsQuery
            // Filtered to rows with an Event in the same expression.
            .ReadAsync(_dbContext, [.. rows.Where(row => row.EventId != null).Select(row => row.EventId!.Value)], _businessTimeZone, cancellationToken)
            .ConfigureAwait(false);

        ProductionBatchView[] items =
        [
            .. rows.Select(row => new ProductionBatchView
            {
                BatchId = row.Id,
                WorkflowId = row.ProductionWorkflowId,
                Status = row.Status,
                Priority = row.Priority,
                TargetDate = EffectiveTarget(row.TargetDate, row.TargetDateFromEvent, row.EventId, events),
                Event = row.EventId is Guid rowEvent ? events.GetValueOrDefault(rowEvent) : null,
                TargetDateFromEvent = row.TargetDateFromEvent,
                PlannedQuantity = row.PlannedQuantity,
                CompletedQuantity = row.CompletedQuantity,
                CreatedAtUtc = row.CreatedAtUtc,
                ETagToken = ETag.Encode(row.RowVersion),
                VariantId = row.VariantId,
                SourceOrder = Source(row.SourceOrderChannel, row.SourceOrderId, row.SourceOrderNumber),
            }),
        ];

        return Page.Create(items, totalCount, page);
    }

    /// <inheritdoc />
    public async Task<ProductionBatchDetailView?> GetAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var batch = await _dbContext.ProductionBatches
            .AsNoTracking()
            .Where(candidate => candidate.Id == batchId)
            .Select(candidate => new
            {
                candidate.Id,
                candidate.ProductionWorkflowId,
                candidate.Status,
                candidate.Priority,
                candidate.TargetDate,
                candidate.PlannedQuantity,
                candidate.CompletedQuantity,
                candidate.CreatedAtUtc,
                candidate.RowVersion,
                candidate.WorkflowSnapshot,
                candidate.CancelReason,
                candidate.CanceledAtUtc,
                candidate.VariantId,
                candidate.SourceOrderChannel,
                candidate.SourceOrderId,
                candidate.SourceOrderNumber,
                candidate.EventId,
                candidate.TargetDateFromEvent,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (batch is null)
        {
            return null;
        }

        Dictionary<Guid, BatchEventFacts> batchEvents = batch.EventId is Guid linkedEvent
            ? await BatchEventFactsQuery.ReadAsync(_dbContext, [linkedEvent], _businessTimeZone, cancellationToken).ConfigureAwait(false)
            : [];

        var lines = await _dbContext.ProductionBatchLines
            .AsNoTracking()
            .Where(line => line.ProductionBatchId == batchId)
            .OrderBy(line => line.CreatedAtUtc)
            .ThenBy(line => line.Id)
            .Select(line => new
            {
                line.Id,
                line.ParentBatchLineId,
                line.VariantId,
                line.PlannedQuantity,
                line.CompletedQuantity,
                line.ReworkQuantity,
                line.ScrapQuantity,
                line.ScrapReason,
                line.ScrapRecordedByUserId,
                line.ScrapRecordedAtUtc,
                line.CurrentStageId,
                line.WaitUntilUtc,
                line.Disposition,
                line.RowVersion,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        BatchRemovalFacts? facts = await BatchRemovalFactsQuery.ReadAsync(_dbContext, batchId, cancellationToken).ConfigureAwait(false);
        return new ProductionBatchDetailView
        {
            BatchId = batch.Id,
            WorkflowId = batch.ProductionWorkflowId,
            Status = batch.Status,
            Priority = batch.Priority,
            TargetDate = EffectiveTarget(batch.TargetDate, batch.TargetDateFromEvent, batch.EventId, batchEvents),
            Event = batch.EventId is Guid detailEvent ? batchEvents.GetValueOrDefault(detailEvent) : null,
            TargetDateFromEvent = batch.TargetDateFromEvent,
            PlannedQuantity = batch.PlannedQuantity,
            CompletedQuantity = batch.CompletedQuantity,
            CreatedAtUtc = batch.CreatedAtUtc,
            ETagToken = ETag.Encode(batch.RowVersion),
            Stages = ReadSnapshotStages(batch.WorkflowSnapshot),
            CanDelete = facts is not null && BatchRemovalPolicy.CanDelete(facts),
            CancelReason = batch.CancelReason,
            CanceledAtUtc = batch.CanceledAtUtc,
            VariantId = batch.VariantId,
            SourceOrder = Source(batch.SourceOrderChannel, batch.SourceOrderId, batch.SourceOrderNumber),
            Lines =
            [
                .. lines.Select(line => new ProductionBatchLineView
                {
                    LineId = line.Id,
                    ParentLineId = line.ParentBatchLineId,
                    VariantId = line.VariantId,
                    PlannedQuantity = line.PlannedQuantity,
                    AcceptedQuantity = line.CompletedQuantity,
                    ReworkQuantity = line.ReworkQuantity,
                    ScrapQuantity = line.ScrapQuantity,
                    ScrapReason = line.ScrapReason,
                    ScrapRecordedByUserId = line.ScrapRecordedByUserId,
                    ScrapRecordedAtUtc = line.ScrapRecordedAtUtc,
                    CurrentStageId = line.CurrentStageId,
                    WaitUntilUtc = line.WaitUntilUtc,
                    Disposition = line.Disposition,
                    ETagToken = ETag.Encode(line.RowVersion),
                }),
            ],
        };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StageHistoryEntryView>?> GetStageHistoryAsync(
        Guid batchId,
        Guid lineId,
        CancellationToken cancellationToken)
    {
        bool lineExists = await _dbContext.ProductionBatchLines
            .AsNoTracking()
            .AnyAsync(line => line.Id == lineId && line.ProductionBatchId == batchId, cancellationToken)
            .ConfigureAwait(false);
        if (!lineExists)
        {
            return null;
        }

        // Chronological: when the line entered the stage, then when the row was written, then the identifier so
        // entries with the same instants always read back in the same order.
        List<StageHistoryEntryView> entries = await _dbContext.StageHistories
            .AsNoTracking()
            .Where(history => history.ProductionBatchLineId == lineId)
            .OrderBy(history => history.EnteredAtUtc)
            .ThenBy(history => history.CreatedAtUtc)
            .ThenBy(history => history.Id)
            .Select(history => new StageHistoryEntryView
            {
                HistoryId = history.Id,
                EntryType = history.EntryType,
                PriorStageId = history.PriorStageId,
                StageId = history.WorkflowStageId,
                ActorUserId = history.ActorUserId,
                EnteredAtUtc = history.EnteredAtUtc,
                Note = history.Note,
                Reason = history.Reason,
                Disposition = history.Disposition,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entries;
    }

    // A deadline taken from the Event follows the Event's current date; an entered deadline is used as stored.
    private DateOnly? EffectiveTarget(DateTimeOffset? stored, bool fromEvent, Guid? eventId, Dictionary<Guid, BatchEventFacts> events) =>
        fromEvent && eventId is Guid id && events.TryGetValue(id, out BatchEventFacts? facts) ? facts.LocalDate : ToLocalDate(stored);

    private static PenguinPlank.Domain.Production.BatchSourceOrder? Source(string? channel, Guid? orderId, string? number) =>
        channel is null || number is null ? null : new PenguinPlank.Domain.Production.BatchSourceOrder(channel, orderId, number);

    private IQueryable<ProductionBatch> ApplyFilters(IQueryable<ProductionBatch> batches, ProductionBatchQuery query)
    {
        string? status = query.Status;
        int? priority = query.Priority;
        Guid? variantId = query.VariantId;
        StoredDateBounds bounds = query.TargetDates.ToStoredBounds(_businessTimeZone);
        DateTimeOffset? start = bounds.InclusiveStart;
        DateTimeOffset? end = bounds.ExclusiveEnd;

        if (status is not null)
        {
            batches = batches.Where(batch => batch.Status == status);
        }

        if (priority is not null)
        {
            batches = batches.Where(batch => batch.Priority == priority);
        }

        if (start is not null)
        {
            batches = batches.Where(batch => batch.TargetDate >= start);
        }

        if (end is not null)
        {
            batches = batches.Where(batch => batch.TargetDate < end);
        }

        if (query.SourceOrderId is Guid sourceOrderId)
        {
            batches = batches.Where(batch => batch.SourceOrderId == sourceOrderId);
        }

        if (query.OpenOnly)
        {
            string[] closedStatuses = [.. BatchSourceOrderPolicy.ClosedStatuses];
            batches = batches.Where(batch => batch.Status == null || !closedStatuses.Contains(batch.Status));
        }

        if (query.InProgressForOrders)
        {
            string[] closed = [.. BatchSourceOrderPolicy.ClosedStatuses];
            batches = batches.Where(batch => batch.SourceOrderId != null && !closed.Contains(batch.Status));
        }

        if (variantId is not null)
        {
            batches = batches.Where(batch => _dbContext.ProductionBatchLines
                .Any(line => line.ProductionBatchId == batch.Id && line.VariantId == variantId));
        }

        return batches;
    }

    private static IOrderedQueryable<ProductionBatch> ApplySort(IQueryable<ProductionBatch> batches, ProductionBatchQuery query)
    {
        bool descending = query.Descending;
        IOrderedQueryable<ProductionBatch> ordered = query.SortField switch
        {
            ProductionBatchSortField.Priority => descending
                ? batches.OrderByDescending(batch => batch.Priority)
                : batches.OrderBy(batch => batch.Priority),
            ProductionBatchSortField.Status => descending
                ? batches.OrderByDescending(batch => batch.Status)
                : batches.OrderBy(batch => batch.Status),
            ProductionBatchSortField.CreatedAt => descending
                ? batches.OrderByDescending(batch => batch.CreatedAtUtc)
                : batches.OrderBy(batch => batch.CreatedAtUtc),
            _ => descending
                ? batches.OrderByDescending(batch => batch.TargetDate)
                : batches.OrderBy(batch => batch.TargetDate),
        };

        return ordered.ThenBy(batch => batch.Id);
    }

    private DateOnly? ToLocalDate(DateTimeOffset? storedValue) =>
        storedValue is DateTimeOffset value ? LocalDateConverter.ToLocalDate(value, _businessTimeZone) : null;

    // The batch's own workflow copy, which leaves out any optional stages skipped for this job. A batch without a
    // readable copy reports no stages rather than failing the whole read; its lines cannot change stage anyway.
    private static IReadOnlyList<BatchStageView> ReadSnapshotStages(string? snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return [];
        }

        WorkflowSnapshot snapshot;
        try
        {
            snapshot = WorkflowSnapshotJson.Deserialize(snapshotJson);
        }
        catch (ArgumentException)
        {
            return [];
        }

        return
        [
            .. snapshot.Stages.OrderBy(stage => stage.SequenceOrder).Select(stage => new BatchStageView
            {
                StageId = stage.StageId,
                Name = stage.Name,
                SequenceOrder = stage.SequenceOrder,
                ExpectedWaitHours = stage.ExpectedWaitHours > 0 ? stage.ExpectedWaitHours : null,
            }),
        ];
    }
}
