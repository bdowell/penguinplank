using PenguinPlank.Application.Production;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Domain.Production;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps batch Contracts DTOs to Application requests through explicit field allowlists. The mapper is pure and
/// performs no I/O (coding-standards §1).
/// </summary>
public static class ProductionBatchContractMapper
{
    private static BatchEventContract? ToContract(PenguinPlank.Domain.Production.BatchEventFacts? facts) =>
        facts is null ? null : new BatchEventContract { EventId = facts.EventId, Name = facts.Name, Date = facts.LocalDate };

    private static BatchSourceOrderContract? ToContract(PenguinPlank.Domain.Production.BatchSourceOrder? source) =>
        source is null ? null : new BatchSourceOrderContract { Channel = source.Channel, OrderId = source.OrderId, OrderNumber = source.OrderNumber };

    /// <summary>Maps a create body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static CreateBatchRequest ToRequest(CreateBatchContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);
        return new CreateBatchRequest
        {
            WorkflowId = contract.WorkflowId,
            TargetDate = contract.TargetDate,
            PlannedStartDate = contract.PlannedStartDate,
            Priority = contract.Priority,
            Lines = contract.Lines is null
                ? null
                : [.. contract.Lines.Select(line => line is null ? null : new BatchLineDraft(line.VariantId, line.Quantity))],
            SkippedStageIds = contract.SkippedStageIds,
            SourceOrder = contract.SourceOrder is { } source
                ? new PenguinPlank.Domain.Production.BatchSourceOrder(source.Channel, source.OrderId, source.OrderNumber)
                : null,
            EventId = contract.EventId,
        };
    }

    /// <summary>Builds the batch list query from the raw query-string values (requirement 3.9).</summary>
    /// <param name="status">An optional status label filter.</param>
    /// <param name="priority">An optional exact priority filter.</param>
    /// <param name="targetFrom">An optional first local target date included.</param>
    /// <param name="targetTo">An optional last local target date included.</param>
    /// <param name="variantId">An optional variant filter.</param>
    /// <param name="page">The requested one-based page number, or <see langword="null"/> for the first page.</param>
    /// <param name="pageSize">The requested page size, or <see langword="null"/> for the default.</param>
    /// <param name="sort">The optional sort field name.</param>
    /// <param name="desc">Whether to sort descending.</param>
    /// <param name="sourceOrderId">An optional filter: only batches made for this stored order.</param>
    /// <param name="inProgressForOrders">Whether to list only in-progress batches made for an order.</param>
    /// <param name="openOnly">Whether to list only batches still in production.</param>
    /// <returns>The typed query. Paging is clamped later by the reader.</returns>
    /// <exception cref="CatalogContractFormatException">
    /// Thrown when the sort field is not recognized or <paramref name="targetFrom"/> is after <paramref name="targetTo"/>.
    /// </exception>
    public static ProductionBatchQuery ToQuery(
        string? status,
        int? priority,
        DateOnly? targetFrom,
        DateOnly? targetTo,
        Guid? variantId,
        int? page,
        int? pageSize,
        string? sort,
        bool desc,
        Guid? sourceOrderId = null,
        bool inProgressForOrders = false,
        bool openOnly = false)
    {
        if (!ProductionBatchSorting.TryParse(sort, out ProductionBatchSortField sortField))
        {
            throw new CatalogContractFormatException(
                $"'{sort}' is not a recognized sort field. Expected 'targetDate', 'priority', 'status' or 'createdAt'.");
        }

        var targetDates = new TargetDateRange(targetFrom, targetTo);
        if (!targetDates.IsOrdered)
        {
            throw new CatalogContractFormatException("'targetFrom' must not be later than 'targetTo'.");
        }

        return new ProductionBatchQuery
        {
            Status = string.IsNullOrWhiteSpace(status) ? null : status.Trim(),
            Priority = priority,
            TargetDates = targetDates,
            VariantId = variantId,
            SourceOrderId = sourceOrderId,
            InProgressForOrders = inProgressForOrders,
            OpenOnly = openOnly,
            SortField = sortField,
            Descending = desc,
            Page = CatalogQueryBinder.BuildPageRequest(page, pageSize, sort: null, desc: false),
        };
    }

    /// <summary>Maps a batch list row to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static ProductionBatchResponse ToResponse(ProductionBatchView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new ProductionBatchResponse
        {
            BatchId = view.BatchId,
            WorkflowId = view.WorkflowId,
            Status = view.Status,
            Priority = view.Priority,
            TargetDate = view.TargetDate,
            PlannedQuantity = view.PlannedQuantity,
            CompletedQuantity = view.CompletedQuantity,
            CreatedAtUtc = view.CreatedAtUtc,
            ETag = view.ETagToken,
            VariantId = view.VariantId,
            SourceOrder = ToContract(view.SourceOrder),
            Event = ToContract(view.Event),
            TargetDateFromEvent = view.TargetDateFromEvent,
        };
    }

    /// <summary>Maps a batch with its lines and sublots to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static ProductionBatchDetailResponse ToResponse(ProductionBatchDetailView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new ProductionBatchDetailResponse
        {
            BatchId = view.BatchId,
            WorkflowId = view.WorkflowId,
            Status = view.Status,
            Priority = view.Priority,
            TargetDate = view.TargetDate,
            PlannedQuantity = view.PlannedQuantity,
            CompletedQuantity = view.CompletedQuantity,
            CreatedAtUtc = view.CreatedAtUtc,
            ETag = view.ETagToken,
            VariantId = view.VariantId,
            SourceOrder = ToContract(view.SourceOrder),
            Event = ToContract(view.Event),
            TargetDateFromEvent = view.TargetDateFromEvent,
            CanDelete = view.CanDelete,
            CancelReason = view.CancelReason,
            CanceledAtUtc = view.CanceledAtUtc,
            Stages =
            [
                .. view.Stages.Select(stage => new BatchStageResponse
                {
                    StageId = stage.StageId,
                    Name = stage.Name,
                    SequenceOrder = stage.SequenceOrder,
                    ExpectedWaitHours = stage.ExpectedWaitHours,
                }),
            ],
            Lines =
            [
                .. view.Lines.Select(line => new ProductionBatchLineResponse
                {
                    LineId = line.LineId,
                    ParentLineId = line.ParentLineId,
                    VariantId = line.VariantId,
                    PlannedQuantity = line.PlannedQuantity,
                    AcceptedQuantity = line.AcceptedQuantity,
                    ReworkQuantity = line.ReworkQuantity,
                    ScrapQuantity = line.ScrapQuantity,
                    ScrapReason = line.ScrapReason,
                    ScrapRecordedByUserId = line.ScrapRecordedByUserId,
                    ScrapRecordedAtUtc = line.ScrapRecordedAtUtc,
                    CurrentStageId = line.CurrentStageId,
                    WaitUntilUtc = line.WaitUntilUtc,
                    Disposition = line.Disposition,
                    ETag = line.ETagToken,
                }),
            ],
        };
    }

    /// <summary>Maps a StageHistory entry to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static StageHistoryEntryResponse ToResponse(StageHistoryEntryView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new StageHistoryEntryResponse
        {
            HistoryId = view.HistoryId,
            EntryType = view.EntryType,
            PriorStageId = view.PriorStageId,
            StageId = view.StageId,
            ActorUserId = view.ActorUserId,
            EnteredAtUtc = view.EnteredAtUtc,
            Note = view.Note,
            Reason = view.Reason,
            Disposition = view.Disposition,
        };
    }

    /// <summary>Maps a transition body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <param name="batchId">The batch from the route.</param>
    /// <param name="lineId">The line from the route.</param>
    /// <param name="expectedVersion">The <c>If-Match</c> value.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static StageTransitionRequest ToRequest(
        StageTransitionContract contract,
        Guid batchId,
        Guid lineId,
        string? expectedVersion)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new StageTransitionRequest
        {
            BatchId = batchId,
            LineId = lineId,
            ExpectedVersion = expectedVersion,
            TargetStageId = contract.TargetStageId,
            Note = contract.Note,
            WaitOverrideReason = contract.WaitOverrideReason,
        };
    }

    /// <summary>Maps a split body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <param name="batchId">The batch from the route.</param>
    /// <param name="lineId">The line from the route.</param>
    /// <param name="expectedVersion">The <c>If-Match</c> value.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static SplitLineRequest ToRequest(
        SplitLineContract contract,
        Guid batchId,
        Guid lineId,
        string? expectedVersion)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new SplitLineRequest
        {
            BatchId = batchId,
            LineId = lineId,
            ExpectedVersion = expectedVersion,
            Quantities = contract.Quantities,
        };
    }

    /// <summary>Maps a correction body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <param name="batchId">The batch from the route.</param>
    /// <param name="lineId">The line from the route.</param>
    /// <param name="expectedVersion">The <c>If-Match</c> value.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static StageCorrectionRequest ToRequest(
        StageCorrectionContract contract,
        Guid batchId,
        Guid lineId,
        string? expectedVersion)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new StageCorrectionRequest
        {
            BatchId = batchId,
            LineId = lineId,
            ExpectedVersion = expectedVersion,
            TargetStageId = contract.TargetStageId,
            Reason = contract.Reason,
        };
    }

    /// <summary>Maps a completion body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <param name="batchId">The batch from the route.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static CompleteBatchRequest ToRequest(CompleteBatchContract contract, Guid batchId)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new CompleteBatchRequest
        {
            BatchId = batchId,
            Lines = contract.Lines is null
                ? null
                : [.. contract.Lines.Select(line => line is null
                    ? null
                    : new LineDispositionRequest
                    {
                        LineId = line.LineId,
                        Accepted = line.Accepted,
                        Rework = line.Rework,
                        Scrap = line.Scrap,
                        ReworkStageId = line.ReworkStageId,
                        ScrapReason = line.ScrapReason,
                    })],
        };
    }

    /// <summary>Maps a completion result to its response.</summary>
    /// <param name="result">The Application result.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="result"/> is <see langword="null"/>.</exception>
    public static CompleteBatchResponse ToResponse(BatchCompletionResult result)
    {
        System.ArgumentNullException.ThrowIfNull(result);

        return new CompleteBatchResponse
        {
            BatchId = result.BatchId,
            Status = result.Status,
            ETag = result.ETag,
            AcceptedQuantity = result.AcceptedQuantity,
            ReworkQuantity = result.ReworkQuantity,
            ScrapQuantity = result.ScrapQuantity,
            Lines =
            [
                .. result.Lines.Select(line => new CompletedLineResponse
                {
                    LineId = line.LineId,
                    VariantId = line.VariantId,
                    Quantity = line.Quantity,
                    AcceptedQuantity = line.AcceptedQuantity,
                    ReworkQuantity = line.ReworkQuantity,
                    ScrapQuantity = line.ScrapQuantity,
                    CurrentStageId = line.CurrentStageId,
                    ScrapReason = line.ScrapReason,
                }),
            ],
        };
    }

    /// <summary>Maps a stage-change result to its response.</summary>
    /// <param name="result">The Application result.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="result"/> is <see langword="null"/>.</exception>
    public static LineProgressResponse ToResponse(LineProgressResult result)
    {
        System.ArgumentNullException.ThrowIfNull(result);

        return new LineProgressResponse
        {
            LineId = result.LineId,
            CurrentStageId = result.CurrentStageId,
            WaitUntilUtc = result.WaitUntilUtc,
            ETag = result.ETag,
        };
    }

    /// <summary>Maps a split result to its response.</summary>
    /// <param name="result">The Application result.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="result"/> is <see langword="null"/>.</exception>
    public static SplitLineResponse ToResponse(SplitLineResult result)
    {
        System.ArgumentNullException.ThrowIfNull(result);

        return new SplitLineResponse
        {
            ParentLineId = result.ParentLineId,
            ParentETag = result.ParentETag,
            Sublots =
            [
                .. result.Sublots.Select(sublot => new SublotResponse
                {
                    LineId = sublot.LineId,
                    PlannedQuantity = sublot.PlannedQuantity,
                    ETag = sublot.ETag,
                }),
            ],
        };
    }
}
