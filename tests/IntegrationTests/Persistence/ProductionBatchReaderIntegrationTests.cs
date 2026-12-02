using PenguinPlank.Application.Common;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Production;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="EfProductionBatchReader"/> on real SQL Server: the list filters, stable
/// sorting and paging with a total count, the batch detail with sublots and rework and scrap quantities, and
/// chronological StageHistory (requirements 3.9, 4.12, 5.14).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class ProductionBatchReaderIntegrationTests
{
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);

    private readonly SqlServerDatabaseFixture _fixture;

    public ProductionBatchReaderIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ListAsync_FiltersByStatusPriorityTargetRangeAndVariant_ReturnsMatchingBatchesAsync()
    {
        string tag = NewTag();
        Guid variantOne = Guid.NewGuid();
        Guid variantTwo = Guid.NewGuid();
        Seeded seeded = await SeedWorkflowAsync();
        Guid early = await SeedBatchAsync(seeded, tag, priority: 1, new DateOnly(2026, 3, 10), variantOne);
        Guid late = await SeedBatchAsync(seeded, tag, priority: 2, new DateOnly(2026, 3, 20), variantTwo);
        Guid otherStatus = await SeedBatchAsync(seeded, tag + "x", priority: 1, new DateOnly(2026, 3, 10), variantOne);

        Guid[] byStatus = await ListIdsAsync(new ProductionBatchQuery { Status = tag });
        Guid[] byPriority = await ListIdsAsync(new ProductionBatchQuery { Status = tag, Priority = 2 });
        Guid[] byRange = await ListIdsAsync(new ProductionBatchQuery
        {
            Status = tag,
            TargetDates = new TargetDateRange(new DateOnly(2026, 3, 15), new DateOnly(2026, 3, 31)),
        });
        Guid[] bySingleDay = await ListIdsAsync(new ProductionBatchQuery
        {
            Status = tag,
            TargetDates = new TargetDateRange(new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 10)),
        });
        Guid[] byVariant = await ListIdsAsync(new ProductionBatchQuery { Status = tag, VariantId = variantTwo });

        Assert.Equal([early, late], byStatus);
        Assert.Equal([late], byPriority);
        Assert.Equal([late], byRange);
        Assert.Equal([early], bySingleDay);
        Assert.Equal([late], byVariant);
        Assert.DoesNotContain(otherStatus, byStatus);
    }

    [Fact]
    public async Task ListAsync_SortByPriorityDescending_OrdersAndReportsTotalCountAsync()
    {
        string tag = NewTag();
        Seeded seeded = await SeedWorkflowAsync();
        Guid low = await SeedBatchAsync(seeded, tag, priority: 1, new DateOnly(2026, 4, 1), Guid.NewGuid());
        Guid high = await SeedBatchAsync(seeded, tag, priority: 9, new DateOnly(2026, 4, 2), Guid.NewGuid());
        Guid middle = await SeedBatchAsync(seeded, tag, priority: 5, new DateOnly(2026, 4, 3), Guid.NewGuid());

        Page<ProductionBatchView> page = await ListAsync(new ProductionBatchQuery
        {
            Status = tag,
            SortField = ProductionBatchSortField.Priority,
            Descending = true,
            Page = new PageRequest(1, 2),
        });

        Assert.Equal([high, middle], page.Items.Select(item => item.BatchId));
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.PageSize);
        Assert.True(page.HasNextPage);
        Assert.Equal(new DateOnly(2026, 4, 2), page.Items[0].TargetDate);
        Assert.NotEqual(low, page.Items[1].BatchId);
    }

    [Fact]
    public async Task ListAsync_EqualSortValues_PagesNeitherOverlapNorSkipAsync()
    {
        string tag = NewTag();
        Seeded seeded = await SeedWorkflowAsync();
        var seededIds = new List<Guid>();
        for (int index = 0; index < 5; index++)
        {
            seededIds.Add(await SeedBatchAsync(seeded, tag, priority: 3, new DateOnly(2026, 5, 1), Guid.NewGuid()));
        }

        var collected = new List<Guid>();
        for (int pageNumber = 1; pageNumber <= 3; pageNumber++)
        {
            Page<ProductionBatchView> page = await ListAsync(new ProductionBatchQuery
            {
                Status = tag,
                SortField = ProductionBatchSortField.Priority,
                Page = new PageRequest(pageNumber, 2),
            });
            collected.AddRange(page.Items.Select(item => item.BatchId));
        }

        Assert.Equal(5, collected.Distinct().Count());
        Assert.Equal([.. seededIds.Order()], [.. collected.Order()]);
    }

    [Fact]
    public async Task ListAsync_PageSizeAboveMaximumOrOmitted_IsClampedAsync()
    {
        string tag = NewTag();
        Seeded seeded = await SeedWorkflowAsync();
        await SeedBatchAsync(seeded, tag, priority: 1, new DateOnly(2026, 6, 1), Guid.NewGuid());

        Page<ProductionBatchView> oversized = await ListAsync(new ProductionBatchQuery { Status = tag, Page = new PageRequest(1, 500) });
        Page<ProductionBatchView> omitted = await ListAsync(new ProductionBatchQuery { Status = tag, Page = new PageRequest(1) });

        Assert.Equal(PageRequest.MaximumPageSize, oversized.PageSize);
        Assert.Equal(PageRequest.DefaultPageSize, omitted.PageSize);
    }

    [Fact]
    public async Task GetAsync_CompletedBatchWithSublots_ReturnsLinesSublotsReworkAndScrapAsync()
    {
        Seeded seeded = await SeedWorkflowAsync();
        Guid variantId = Guid.NewGuid();
        Guid actorId = Guid.NewGuid();
        Guid batchId = Guid.NewGuid();
        Guid parentId = Guid.NewGuid();
        Guid sublotId = Guid.NewGuid();
        DateTimeOffset recordedAt = new(2026, 7, 1, 12, 0, 0, TimeSpan.Zero);
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.ProductionBatches.Add(NewBatch(seeded, batchId, "Completed", 2, new DateOnly(2026, 7, 4), variantId));
            context.ProductionBatchLines.Add(new ProductionBatchLine
            {
                Id = parentId,
                ProductionBatchId = batchId,
                VariantId = variantId,
                PlannedQuantity = 10,
                Disposition = LineDispositions.Split,
                CreatedAtUtc = recordedAt,
            });
            await context.SaveChangesAsync();
            context.ProductionBatchLines.Add(new ProductionBatchLine
            {
                Id = sublotId,
                ProductionBatchId = batchId,
                ParentBatchLineId = parentId,
                VariantId = variantId,
                PlannedQuantity = 10,
                CompletedQuantity = 6,
                ReworkQuantity = 3,
                ScrapQuantity = 1,
                ScrapReason = "Knot split",
                ScrapRecordedByUserId = actorId,
                ScrapRecordedAtUtc = recordedAt,
                CurrentStageId = seeded.StageIds[1],
                Disposition = LineDispositions.Completed,
            });
            await context.SaveChangesAsync();
        }

        ProductionBatchDetailView? view = await GetAsync(batchId);

        Assert.NotNull(view);
        Assert.Equal("Completed", view.Status);
        Assert.Equal(new DateOnly(2026, 7, 4), view.TargetDate);
        Assert.NotEmpty(view.ETagToken);
        Assert.Equal(2, view.Lines.Count);
        ProductionBatchLineView parent = view.Lines.Single(line => line.LineId == parentId);
        ProductionBatchLineView sublot = view.Lines.Single(line => line.LineId == sublotId);
        Assert.Null(parent.ParentLineId);
        Assert.Equal(parentId, sublot.ParentLineId);
        Assert.Equal(6, sublot.AcceptedQuantity);
        Assert.Equal(3, sublot.ReworkQuantity);
        Assert.Equal(1, sublot.ScrapQuantity);
        Assert.Equal("Knot split", sublot.ScrapReason);
        Assert.Equal(actorId, sublot.ScrapRecordedByUserId);
        Assert.Equal(recordedAt, sublot.ScrapRecordedAtUtc);
        Assert.NotEmpty(sublot.ETagToken);
    }

    [Fact]
    public async Task GetAsync_UnknownBatch_ReturnsNullAsync()
    {
        Assert.Null(await GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task GetStageHistoryAsync_EntriesInsertedOutOfOrder_ReturnsOldestFirstAsync()
    {
        Seeded seeded = await SeedWorkflowAsync();
        Guid batchId = await SeedBatchAsync(seeded, NewTag(), priority: 1, new DateOnly(2026, 8, 1), Guid.NewGuid());
        Guid lineId = await SingleLineIdAsync(batchId);
        DateTimeOffset start = new(2026, 8, 1, 9, 0, 0, TimeSpan.Zero);
        Guid third = Guid.NewGuid();
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.StageHistories.Add(NewHistory(third, lineId, seeded.StageIds[2], start.AddHours(3), StageHistoryEntryTypes.Correction));
            context.StageHistories.Add(NewHistory(first, lineId, seeded.StageIds[0], start, StageHistoryEntryTypes.Transition));
            context.StageHistories.Add(NewHistory(second, lineId, seeded.StageIds[1], start.AddHours(1), StageHistoryEntryTypes.Transition));
            await context.SaveChangesAsync();
        }

        IReadOnlyList<StageHistoryEntryView>? entries = await GetHistoryAsync(batchId, lineId);

        Assert.NotNull(entries);
        Assert.Equal([first, second, third], entries.Select(entry => entry.HistoryId));
        Assert.Equal(StageHistoryEntryTypes.Correction, entries[2].EntryType);
        Assert.Equal(seeded.StageIds[2], entries[2].StageId);
    }

    [Fact]
    public async Task GetStageHistoryAsync_LineOfAnotherBatch_ReturnsNullAsync()
    {
        Seeded seeded = await SeedWorkflowAsync();
        Guid batchId = await SeedBatchAsync(seeded, NewTag(), priority: 1, new DateOnly(2026, 8, 2), Guid.NewGuid());
        Guid otherBatchId = await SeedBatchAsync(seeded, NewTag(), priority: 1, new DateOnly(2026, 8, 2), Guid.NewGuid());
        Guid lineId = await SingleLineIdAsync(batchId);

        Assert.Null(await GetHistoryAsync(otherBatchId, lineId));
        Assert.Empty((await GetHistoryAsync(batchId, lineId))!);
    }

    private static string NewTag() => $"T{Guid.NewGuid():N}";

    private static ProductionBatch NewBatch(Seeded seeded, Guid batchId, string status, int priority, DateOnly target, Guid variantId) =>
        new()
        {
            Id = batchId,
            ProductionWorkflowId = seeded.WorkflowId,
            VariantId = variantId,
            PlannedQuantity = 10,
            Priority = priority,
            Status = status,
            TargetDate = LocalDateConverter.ToStoredValue(target, s_zone),
        };

    private static StageHistory NewHistory(Guid id, Guid lineId, Guid stageId, DateTimeOffset enteredAt, string entryType) =>
        new()
        {
            Id = id,
            ProductionBatchLineId = lineId,
            WorkflowStageId = stageId,
            ActorUserId = Guid.NewGuid(),
            EnteredAtUtc = enteredAt,
            EntryType = entryType,
        };

    private async Task<Seeded> SeedWorkflowAsync()
    {
        var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Boards-{Guid.NewGuid():N}", ActiveFlag = true };
        WorkflowStage[] stages =
        [
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Sand", SequenceOrder = 1 },
            new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Oil", SequenceOrder = 2 },
        ];
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.ProductionWorkflows.Add(workflow);
        context.WorkflowStages.AddRange(stages);
        await context.SaveChangesAsync();
        return new Seeded(workflow.Id, [.. stages.Select(stage => stage.Id)]);
    }

    private async Task<Guid> SeedBatchAsync(Seeded seeded, string status, int priority, DateOnly target, Guid variantId)
    {
        Guid batchId = Guid.NewGuid();
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.ProductionBatches.Add(NewBatch(seeded, batchId, status, priority, target, variantId));
        await context.SaveChangesAsync();
        context.ProductionBatchLines.Add(new ProductionBatchLine
        {
            Id = Guid.NewGuid(),
            ProductionBatchId = batchId,
            VariantId = variantId,
            PlannedQuantity = 10,
            CurrentStageId = seeded.StageIds[0],
            Disposition = BatchCreationPolicy.InitialLineDisposition,
        });
        await context.SaveChangesAsync();
        return batchId;
    }

    private async Task<Guid> SingleLineIdAsync(Guid batchId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return context.ProductionBatchLines.Single(line => line.ProductionBatchId == batchId).Id;
    }

    private async Task<Page<ProductionBatchView>> ListAsync(ProductionBatchQuery query)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfProductionBatchReader(context, s_zone).ListAsync(query, CancellationToken.None);
    }

    private async Task<Guid[]> ListIdsAsync(ProductionBatchQuery query) =>
        [.. (await ListAsync(query with { SortField = ProductionBatchSortField.TargetDate })).Items.Select(item => item.BatchId)];

    private async Task<ProductionBatchDetailView?> GetAsync(Guid batchId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfProductionBatchReader(context, s_zone).GetAsync(batchId, CancellationToken.None);
    }

    private async Task<IReadOnlyList<StageHistoryEntryView>?> GetHistoryAsync(Guid batchId, Guid lineId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfProductionBatchReader(context, s_zone).GetStageHistoryAsync(batchId, lineId, CancellationToken.None);
    }

    private sealed record Seeded(Guid WorkflowId, IReadOnlyList<Guid> StageIds);
}
