using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Dashboard;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Dashboard;

/// <summary>
/// The EF Core implementation of <see cref="IDashboardReader"/>: parameterized, no-tracking reads that are evaluated on
/// request, with no cache and no background worker (design: dashboard aggregation runs on request).
/// </summary>
/// <remarks>
/// <para>
/// The reader loads small bounded sets (see <see cref="DashboardLimits"/>) and hands them to the pure policies in
/// <c>PenguinPlank.Domain.Dashboard</c>, so every selection and flag is decided by tested domain code. Canceled and
/// closed Events are not upcoming. A batch is open until it is completed. A line is open until it is split or completed.
/// </para>
/// <para>
/// A product packing line's eligible stock is the Event's own undelivered reservation plus the Workshop stock that no
/// Event has reserved, which is how the allocation summary computes it. Lines of one Event that reference the same
/// variant are combined so the same stock is not counted twice. Only Event, batch, and packing fields are read; no fee
/// or cost column is selected. The reader captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfDashboardReader : IDashboardReader
{
    private readonly PenguinPlankDbContext _dbContext;
    private readonly TimeZoneInfo _targetDateZone;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="targetDateZone">The timezone in which batch target dates are local calendar dates.</param>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <see langword="null"/>.</exception>
    public EfDashboardReader(PenguinPlankDbContext dbContext, TimeZoneInfo targetDateZone)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(targetDateZone);

        _dbContext = dbContext;
        _targetDateZone = targetDateZone;
    }

    /// <inheritdoc />
    public async Task<DashboardView> BuildAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        IReadOnlyList<DashboardEventView> events = await ReadNextEventsAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        DateTimeOffset? nextEventStart = events.Count == 0 ? null : events[0].StartInstant;
        IReadOnlyList<DashboardBatchView> batches = await ReadDeadlinesAsync(nowUtc, nextEventStart, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<DashboardBlockedStageView> blocked = await ReadBlockedStagesAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        PackingAttention attention = await ReadPackingAttentionAsync(events, cancellationToken).ConfigureAwait(false);

        return new DashboardView
        {
            GeneratedAtUtc = nowUtc,
            BusinessTimeZone = _targetDateZone.Id,
            BusinessToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, _targetDateZone).DateTime),
            NextEvents = events,
            ProductionDeadlines = batches,
            BlockedStages = blocked,
            Shortages = attention.Shortages,
            MissingEquipment = attention.MissingEquipment,
            UnpackedConsumables = attention.UnpackedConsumables,
        };
    }

    private async Task<IReadOnlyList<DashboardEventView>> ReadNextEventsAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        string closed = EventStatusNames.ToStored(EventStatus.Closed);
        string canceled = EventStatusNames.ToStored(EventStatus.Canceled);

        var rows = await _dbContext.Events
            .AsNoTracking()
            .Where(candidate => (candidate.StartDate >= nowUtc || candidate.EndDate >= nowUtc) && (candidate.Status == null || (candidate.Status != closed && candidate.Status != canceled)))
            .OrderBy(candidate => candidate.StartDate)
            .ThenBy(candidate => candidate.Id)
            .Take(DashboardLimits.MaximumUpcomingEvents)
            .Select(candidate => new { candidate.Id, candidate.Name, candidate.Venue, candidate.Address, candidate.Timezone, candidate.StartDate, candidate.EndDate, candidate.Status })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<UpcomingEventCandidate> selected = UpcomingEventPolicy.Select(
            rows.Select(row => new UpcomingEventCandidate(row.Id, row.StartDate, row.EndDate)),
            nowUtc,
            DashboardLimits.MaximumUpcomingEvents);
        Dictionary<Guid, int> positions = rows.Select((row, index) => (row.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index);

        return
        [
            .. selected.Select(candidate =>
            {
                var row = rows[positions[candidate.EventId]];
                return new DashboardEventView
                {
                    EventId = row.Id,
                    Name = row.Name,
                    Venue = row.Venue,
                    Timezone = row.Timezone,
                    StartInstant = row.StartDate,
                    EndInstant = row.EndDate,
                    Address = row.Address,
                    Status = row.Status,
                };
            }),
        ];
    }

    private async Task<IReadOnlyList<DashboardBatchView>> ReadDeadlinesAsync(
        DateTimeOffset nowUtc,
        DateTimeOffset? nextEventStart,
        CancellationToken cancellationToken)
    {
        string completed = BatchCompletionPolicy.CompletedBatchStatus;
        string canceled = BatchRemovalPolicy.CanceledBatchStatus;

        var rows = await _dbContext.ProductionBatches
            .AsNoTracking()
            .Where(batch => batch.IdempotencyCompletionToken == null && (batch.Status == null || (batch.Status != completed && batch.Status != canceled)))
            .OrderBy(batch => batch.TargetDate == null)
            .ThenBy(batch => batch.TargetDate)
            .ThenBy(batch => batch.Id)
            .Take(DashboardLimits.MaximumProductionDeadlines)
            .Select(batch => new { batch.Id, batch.Status, batch.Priority, batch.TargetDate, batch.PlannedQuantity, batch.CompletedQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, int> positions = rows.Select((row, index) => (row.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index);
        IReadOnlyList<BatchDeadlineFlag> flags = BatchDeadlinePolicy.Flag(
            rows.Select(row => new BatchDeadlineInput(row.Id, row.TargetDate)),
            nowUtc,
            _targetDateZone,
            nextEventStart);

        return
        [
            .. flags.Select(flag =>
            {
                var row = rows[positions[flag.BatchId]];
                return new DashboardBatchView
                {
                    BatchId = row.Id,
                    Status = row.Status,
                    Priority = row.Priority,
                    TargetDate = flag.TargetDate is { } target ? LocalDateConverter.ToLocalDate(target, _targetDateZone) : null,
                    PlannedQuantity = row.PlannedQuantity,
                    RemainingQuantity = Math.Max(0, row.PlannedQuantity - row.CompletedQuantity),
                    IsOverdue = flag.IsOverdue,
                    IsDueBeforeNextEvent = flag.IsDueBeforeNextEvent,
                };
            }),
        ];
    }

    private async Task<IReadOnlyList<DashboardBlockedStageView>> ReadBlockedStagesAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        string completed = BatchCompletionPolicy.CompletedBatchStatus;
        string split = LineDispositions.Split;
        string lineCompleted = LineDispositions.Completed;
        string lineCanceled = LineDispositions.Canceled;
        string canceled = BatchRemovalPolicy.CanceledBatchStatus;

        var rows = await (
                from line in _dbContext.ProductionBatchLines.AsNoTracking()
                join batch in _dbContext.ProductionBatches.AsNoTracking() on line.ProductionBatchId equals batch.Id
                where line.WaitUntilUtc > nowUtc
                    && line.CurrentStageId != null
                    && (line.Disposition == null || (line.Disposition != split && line.Disposition != lineCompleted && line.Disposition != lineCanceled))
                    && batch.IdempotencyCompletionToken == null
                    && (batch.Status == null || (batch.Status != completed && batch.Status != canceled))
                orderby line.WaitUntilUtc, line.Id
                select new
                {
                    LineId = line.Id,
                    BatchId = batch.Id,
                    batch.ProductionWorkflowId,
                    batch.WorkflowSnapshot,
                    StageId = line.CurrentStageId,
                    line.PlannedQuantity,
                    line.CompletedQuantity,
                    line.WaitUntilUtc,
                })
            .Take(DashboardLimits.MaximumBlockedStages)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return [];
        }

        Guid[] workflowIds = [.. rows.Select(row => row.ProductionWorkflowId).Distinct()];
        Dictionary<Guid, List<WorkflowStageReference>> stagesByWorkflow = (await _dbContext.WorkflowStages
                .AsNoTracking()
                .Where(stage => workflowIds.Contains(stage.ProductionWorkflowId))
                .Select(stage => new { stage.ProductionWorkflowId, stage.Id, stage.Name, stage.SequenceOrder })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .GroupBy(stage => stage.ProductionWorkflowId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(stage => new WorkflowStageReference(stage.Id, stage.Name, stage.SequenceOrder)).ToList());

        IReadOnlyList<BlockedStage> blocked = BlockedStagePolicy.Find(
            rows.Select(row => new OpenLineStageInput(
                row.LineId,
                row.BatchId,
                // The query keeps only lines with a current stage, so StageId is set.
                row.StageId!.Value,
                Math.Max(0, row.PlannedQuantity - row.CompletedQuantity),
                row.WaitUntilUtc,
                SnapshotStages(row.WorkflowSnapshot) ?? stagesByWorkflow.GetValueOrDefault(row.ProductionWorkflowId) ?? [])),
            nowUtc);

        return
        [
            .. blocked.Select(item => new DashboardBlockedStageView
            {
                BatchId = item.BatchId,
                LineId = item.LineId,
                StageName = item.StageName,
                RemainingQuantity = item.RemainingQuantity,
                WaitUntilUtc = item.WaitUntilUtc,
                NextStageName = item.NextStageName,
            }),
        ];
    }

    private async Task<PackingAttention> ReadPackingAttentionAsync(
        IReadOnlyList<DashboardEventView> events,
        CancellationToken cancellationToken)
    {
        if (events.Count == 0)
        {
            return PackingAttention.Empty;
        }

        Guid[] eventIds = [.. events.Select(item => item.EventId)];
        Dictionary<Guid, string> eventNames = events.ToDictionary(item => item.EventId, item => item.Name);

        List<EventPackingItem> items = await _dbContext.EventPackingItems
            .AsNoTracking()
            .Where(item => eventIds.Contains(item.EventId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (items.Count == 0)
        {
            return PackingAttention.Empty;
        }

        PackingReferenceLabels labels = await PackingReferenceLabels
            .LoadAsync(_dbContext, items.Select(item => (item.ReferenceType, item.ReferenceId)), cancellationToken)
            .ConfigureAwait(false);

        (EventPackingItem Item, PackingItemKind Kind)[] typed =
        [
            .. items.Select(item => (
                item,
                PackingItemKindNames.TryParse(item.ReferenceType, out PackingItemKind kind) ? kind : PackingItemKind.Product)),
        ];

        Guid[] variantIds =
        [
            .. typed
                .Where(entry => entry.Kind == PackingItemKind.Product && entry.Item.ReferenceId is not null)
                // The Where above keeps only items with a reference.
                .Select(entry => entry.Item.ReferenceId!.Value)
                .Distinct(),
        ];
        VariantStock stock = await ReadVariantStockAsync(variantIds, eventIds, cancellationToken).ConfigureAwait(false);

        PackingAttentionInput[] inputs =
        [
            .. CombineProductLines(typed.Where(entry => entry.Kind == PackingItemKind.Product).Select(entry => entry.Item), stock),
            .. typed
                .Where(entry => entry.Kind != PackingItemKind.Product)
                .Select(entry => ToInput(entry.Item, entry.Kind, entry.Item.PlannedQuantity, entry.Item.ActualQuantity, eligibleAvailableStock: 0)),
        ];
        Dictionary<Guid, EventPackingItem> itemsById = items.ToDictionary(item => item.Id);

        string? LabelOf(Guid itemId, PackingItemKind kind)
        {
            EventPackingItem item = itemsById[itemId];
            return labels.LabelFor(kind, item.ReferenceId, item.DisplayName);
        }

        return new PackingAttention(
            [
                .. PackingAttentionPolicy.FindShortages(inputs).Select(shortage =>
                {
                    PackingAttentionInput source = inputs.First(input => input.PackingItemId == shortage.PackingItemId);
                    return new DashboardShortageView
                    {
                        EventId = shortage.EventId,
                        EventName = eventNames[shortage.EventId],
                        PackingItemId = shortage.PackingItemId,
                        Label = LabelOf(shortage.PackingItemId, PackingItemKind.Product),
                        PlannedQuantity = source.PlannedQuantity,
                        PackedQuantity = source.PackedQuantity,
                        ShortageQuantity = shortage.ShortageQuantity,
                    };
                }),
            ],
            [.. PackingAttentionPolicy.FindMissingEquipment(inputs).Select(input => ToPackingItemView(input, eventNames, LabelOf(input.PackingItemId, PackingItemKind.Equipment)))],
            [.. PackingAttentionPolicy.FindUnpackedConsumables(inputs).Select(input => ToPackingItemView(input, eventNames, LabelOf(input.PackingItemId, PackingItemKind.Consumable)))]);
    }

    private static List<PackingAttentionInput> CombineProductLines(IEnumerable<EventPackingItem> productItems, VariantStock stock)
    {
        // Lines of one Event for the same variant draw on the same stock, so they are summed into one input.
        return productItems
            .GroupBy(item => (item.EventId, Key: item.ReferenceId ?? item.Id))
            .Select(group =>
            {
                EventPackingItem first = group.OrderBy(item => item.Id).First();
                int eligible = first.ReferenceId is Guid variantId ? stock.EligibleFor(group.Key.EventId, variantId) : 0;
                return ToInput(
                    first,
                    PackingItemKind.Product,
                    group.Sum(item => item.PlannedQuantity),
                    group.Sum(item => item.ActualQuantity),
                    eligible);
            })
            .ToList();
    }

    private static PackingAttentionInput ToInput(
        EventPackingItem item,
        PackingItemKind kind,
        int plannedQuantity,
        int packedQuantity,
        int eligibleAvailableStock) =>
        new(item.Id, item.EventId, kind, plannedQuantity, packedQuantity, eligibleAvailableStock, item.IsChecked);

    private static DashboardPackingItemView ToPackingItemView(
        PackingAttentionInput input,
        Dictionary<Guid, string> eventNames,
        string? label) =>
        new()
        {
            EventId = input.EventId,
            EventName = eventNames[input.EventId],
            PackingItemId = input.PackingItemId,
            Label = label,
            PlannedQuantity = input.PlannedQuantity,
        };

    private async Task<VariantStock> ReadVariantStockAsync(Guid[] variantIds, Guid[] eventIds, CancellationToken cancellationToken)
    {
        if (variantIds.Length == 0)
        {
            return VariantStock.None;
        }

        Guid? workshopLocationId = await WorkshopLocationResolver.GetAsync(_dbContext, cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, int> workshopQuantities = workshopLocationId is Guid locationId
            ? await _dbContext.InventoryBalances
                .AsNoTracking()
                .Where(balance => balance.LocationId == locationId && variantIds.Contains(balance.VariantId))
                .ToDictionaryAsync(balance => balance.VariantId, balance => balance.Quantity, cancellationToken)
                .ConfigureAwait(false)
            : [];

        // Grouped in memory: the active set is small and the per-variant sum stays a plain integer.
        var reserved = await _dbContext.InventoryAllocations
            .AsNoTracking()
            .Where(allocation => variantIds.Contains(allocation.VariantId) && allocation.State == AllocationState.Reserved)
            .Select(allocation => new { allocation.EventId, allocation.VariantId, allocation.AllocatedQuantity, allocation.FulfilledQuantity })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, int> unreserved = variantIds.ToDictionary(
            variantId => variantId,
            variantId => AvailableStockPolicy.CalculateAvailable(
                Math.Max(0, workshopQuantities.GetValueOrDefault(variantId)),
                Math.Max(0, reserved.Where(row => row.VariantId == variantId).Sum(row => row.AllocatedQuantity - row.FulfilledQuantity))));
        Dictionary<(Guid EventId, Guid VariantId), int> undelivered = reserved
            .Where(row => eventIds.Contains(row.EventId))
            .GroupBy(row => (row.EventId, row.VariantId))
            .ToDictionary(group => group.Key, group => Math.Max(0, group.Sum(row => row.AllocatedQuantity - row.FulfilledQuantity)));

        return new VariantStock(unreserved, undelivered);
    }

    private sealed record PackingAttention(
        IReadOnlyList<DashboardShortageView> Shortages,
        IReadOnlyList<DashboardPackingItemView> MissingEquipment,
        IReadOnlyList<DashboardPackingItemView> UnpackedConsumables)
    {
        public static PackingAttention Empty { get; } = new([], [], []);
    }

    private sealed record VariantStock(
        Dictionary<Guid, int> Unreserved,
        Dictionary<(Guid EventId, Guid VariantId), int> Undelivered)
    {
        public static VariantStock None { get; } = new([], []);

        public int EligibleFor(Guid eventId, Guid variantId) =>
            Unreserved.GetValueOrDefault(variantId) + Undelivered.GetValueOrDefault((eventId, variantId));
    }

    // The stages the batch itself follows, so "next stage" skips any optional stage left out of this batch and
    // ignores workflow edits made after the batch started. Null when the batch has no readable copy, so the caller
    // falls back to the workflow template.
    private static IReadOnlyList<WorkflowStageReference>? SnapshotStages(string? snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
        {
            return null;
        }

        try
        {
            WorkflowSnapshot snapshot = WorkflowSnapshotJson.Deserialize(snapshotJson);
            return [.. snapshot.Stages.Select(stage => new WorkflowStageReference(stage.StageId, stage.Name, stage.SequenceOrder))];
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
