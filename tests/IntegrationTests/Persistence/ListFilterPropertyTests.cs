using CsCheck;
using IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Markets;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Markets;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Production;
namespace IntegrationTests.Persistence;
/// <summary>
/// Property 15 (requirements 2.12, 3.9, 6.11) on real SQL Server: for any filter over a seeded data set, the
/// stock balance, stock movement, production batch and Event list endpoints return only rows that satisfy every filter
/// and exactly all of them across the pages, and the page's total count equals the number of matching rows. Each
/// iteration seeds fresh rows, scopes the filter to them, and compares the reader with a statement of the filter over the
/// seeded values, written independently of the reader's query. Pages are small so every iteration spans several pages.
/// </summary>
public sealed class ListFilterPropertyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const int Iterations = 100;
    private const int PageSize = 2;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private static readonly DateTimeOffset s_baseInstant = new(2031, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly MovementType[] s_movementTypes = [MovementType.Receipt, MovementType.Transfer, MovementType.Damage, MovementType.Donation];
    private static readonly string[] s_batchStatuses = ["Planned", "InProgress", "Completed"];
    private static readonly string[] s_eventStatuses = ["Planned", "Applied", "Accepted", "InProgress"];
    private readonly SqlServerDatabaseFixture _fixture;

    public ListFilterPropertyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ListBalancesAsync_AnyFilterOverSeededBalances_ReturnsExactlyTheMatchingRowsAsync()
    {
        var data = new LedgerTestData(_fixture.CreateContext);
        await Gen.Select(Gen.Int[1, 3], Gen.Int[1, 3], Gen.Int[0, 511], Gen.Int[0, 3], Gen.Int[0, 3]).SampleAsync(
            async sample =>
            {
                (int variantCount, int locationCount, int cellMask, int variantPick, int locationPick) = sample;
                Guid[] variants = new Guid[variantCount];
                Guid[] locations = new Guid[locationCount];
                for (int index = 0; index < variantCount; index++)
                {
                    variants[index] = await data.InsertVariantAsync(TrackingMode.Quantity);
                }

                for (int index = 0; index < locationCount; index++)
                {
                    locations[index] = await data.InsertLocationAsync();
                }

                var seeded = new List<(Guid Variant, Guid Location)>();
                for (int v = 0; v < variantCount; v++)
                {
                    for (int l = 0; l < locationCount; l++)
                    {
                        if (((cellMask >> ((v * 3) + l)) & 1) == 1)
                        {
                            await data.InsertBalanceAsync(variants[v], locations[l], quantity: 1 + v + l);
                            seeded.Add((variants[v], locations[l]));
                        }
                    }
                }

                // The filter names a variant or a Location of this iteration, or both, so other rows never match.
                Guid? variantFilter = variantPick < variantCount ? variants[variantPick] : null;
                Guid? locationFilter = locationPick < locationCount && (variantFilter is null || locationPick % 2 == 0) ? locations[locationPick] : null;
                if (variantFilter is null && locationFilter is null)
                {
                    variantFilter = variants[0];
                }

                HashSet<(Guid, Guid)> expected =
                [
                    .. seeded.Where(cell => (variantFilter is null || cell.Variant == variantFilter)
                        && (locationFilter is null || cell.Location == locationFilter)),
                ];
                await AssertPagesAsync(
                    expected.Count,
                    async pageNumber =>
                    {
                        await using PenguinPlankDbContext context = _fixture.CreateContext();
                        Result<Page<InventoryBalanceView>> result = await new EfInventoryReader(context).ListBalancesAsync(
                            new InventoryBalanceQuery
                            {
                                VariantId = variantFilter,
                                LocationId = locationFilter,
                                Page = new PageRequest(pageNumber, PageSize),
                            },
                            s_owner,
                            CancellationToken.None);
                        Assert.True(result.IsSuccess);
                        Page<InventoryBalanceView> page = result.Value;
                        Assert.All(page.Items, item =>
                        {
                            Assert.True(variantFilter is null || item.VariantId == variantFilter);
                            Assert.True(locationFilter is null || item.LocationId == locationFilter);
                        });
                        return (page.TotalCount, [.. page.Items.Select(item => (item.VariantId, item.LocationId))]);
                    },
                    expected);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ListMovementsAsync_AnyFilterOverSeededMovements_ReturnsExactlyTheMatchingRowsAsync()
    {
        var data = new LedgerTestData(_fixture.CreateContext);
        Gen<(int Type, int Source, int Destination, int Day, int Variant)> genMovement =
            Gen.Select(Gen.Int[0, 3], Gen.Int[0, 1], Gen.Int[0, 1], Gen.Int[0, 9], Gen.Int[0, 1], (type, source, destination, day, variant) => (type, source, destination, day, variant));
        await Gen.Select(genMovement.List[1, 8], Gen.Int[0, 1], Gen.Int[0, 4], Gen.Int[0, 9], Gen.Int[0, 9]).SampleAsync(
            async sample =>
            {
                (List<(int Type, int Source, int Destination, int Day, int Variant)> specs, int locationPick, int typePick, int fromDay, int toDay) = sample;
                Guid[] variants = [await data.InsertVariantAsync(TrackingMode.Quantity), await data.InsertVariantAsync(TrackingMode.Quantity)];
                Guid[] locations = [await data.InsertLocationAsync(), await data.InsertLocationAsync()];
                var seeded = new List<SeededMovement>();
                await using (PenguinPlankDbContext writer = _fixture.CreateContext())
                {
                    foreach ((int type, int source, int destination, int day, int variant) in specs)
                    {
                        MovementType movementType = s_movementTypes[type];
                        Guid? sourceLocation = movementType == MovementType.Receipt ? null : locations[source];
                        Guid? destinationLocation = movementType is MovementType.Receipt or MovementType.Transfer ? locations[destination] : null;
                        if (movementType == MovementType.Transfer && sourceLocation == destinationLocation)
                        {
                            destinationLocation = locations[1 - source];
                        }

                        DateTimeOffset date = s_baseInstant.AddDays(day);
                        var movement = new InventoryMovement
                        {
                            Id = Guid.NewGuid(),
                            MovementType = movementType.ToString(),
                            MovementDate = date,
                            SourceLocationId = sourceLocation,
                            DestinationLocationId = destinationLocation,
                        };
                        writer.InventoryMovements.Add(movement);
                        writer.InventoryMovementLines.Add(new InventoryMovementLine
                        {
                            Id = Guid.NewGuid(),
                            InventoryMovementId = movement.Id,
                            VariantId = variants[variant],
                            Quantity = 1,
                        });
                        seeded.Add(new SeededMovement(movement.Id, movementType, date, sourceLocation, destinationLocation, variants[variant]));
                    }

                    await writer.SaveChangesAsync();
                }

                Guid variantFilter = variants[locationPick];
                Guid? locationFilter = typePick % 2 == 0 ? locations[locationPick] : null;
                MovementType? typeFilter = typePick < s_movementTypes.Length ? s_movementTypes[typePick] : null;
                DateTimeOffset? from = fromDay % 3 == 0 ? null : s_baseInstant.AddDays(fromDay);
                DateTimeOffset? to = toDay % 3 == 0 ? null : s_baseInstant.AddDays(toDay);
                HashSet<Guid> expected =
                [
                    .. seeded
                        .Where(movement => movement.Variant == variantFilter
                            && (locationFilter is null || movement.Source == locationFilter || movement.Destination == locationFilter)
                            && (typeFilter is null || movement.Type == typeFilter)
                            && (from is null || movement.Date >= from)
                            && (to is null || movement.Date < to))
                        .Select(movement => movement.Id),
                ];
                await AssertPagesAsync(
                    expected.Count,
                    async pageNumber =>
                    {
                        await using PenguinPlankDbContext context = _fixture.CreateContext();
                        Result<Page<InventoryMovementView>> result = await new EfInventoryReader(context).ListMovementsAsync(
                            new InventoryMovementQuery
                            {
                                VariantId = variantFilter,
                                LocationId = locationFilter,
                                MovementType = typeFilter,
                                FromDate = from,
                                ToDate = to,
                                Page = new PageRequest(pageNumber, PageSize),
                            },
                            s_owner,
                            CancellationToken.None);
                        Assert.True(result.IsSuccess);
                        Page<InventoryMovementView> page = result.Value;
                        Assert.All(page.Items, item =>
                        {
                            SeededMovement movement = seeded.Single(candidate => candidate.Id == item.MovementId);
                            Assert.Equal(variantFilter, movement.Variant);
                            Assert.True(locationFilter is null || movement.Source == locationFilter || movement.Destination == locationFilter);
                            Assert.True(typeFilter is null || item.MovementType == typeFilter);
                            Assert.True(from is null || item.MovementDate >= from);
                            Assert.True(to is null || item.MovementDate < to);
                        });
                        return (page.TotalCount, [.. page.Items.Select(item => item.MovementId)]);
                    },
                    expected);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ListAsync_AnyBatchFilterOverSeededBatches_ReturnsExactlyTheMatchingRowsAsync()
    {
        Gen<(int Status, int Priority, int Day, int Variant)> genBatch =
            Gen.Select(Gen.Int[0, 2], Gen.Int[1, 3], Gen.Int[0, 14], Gen.Int[0, 1], (status, priority, day, variant) => (status, priority, day, variant));
        await Gen.Select(genBatch.List[1, 8], Gen.Int[0, 3], Gen.Int[0, 3], Gen.Int[0, 14], Gen.Int[0, 14], Gen.Int[0, 2]).SampleAsync(
            async sample =>
            {
                (List<(int Status, int Priority, int Day, int Variant)> specs, int statusPick, int priorityPick, int dayA, int dayB, int variantPick) = sample;
                var data = new LedgerTestData(_fixture.CreateContext);
                Guid[] variants = [await data.InsertVariantAsync(TrackingMode.Quantity), await data.InsertVariantAsync(TrackingMode.Quantity)];
                var seeded = new List<SeededBatch>();
                await using (PenguinPlankDbContext writer = _fixture.CreateContext())
                {
                    var workflow = new ProductionWorkflow { Id = Guid.NewGuid(), Name = $"Flow-{Guid.NewGuid():N}", ActiveFlag = true };
                    WorkflowStage[] stages = [new() { Id = Guid.NewGuid(), ProductionWorkflowId = workflow.Id, Name = "Glue-up", SequenceOrder = 0 }];
                    writer.ProductionWorkflows.Add(workflow);
                    writer.WorkflowStages.AddRange(stages);
                    foreach ((int status, int priority, int day, int variant) in specs)
                    {
                        var target = new DateOnly(2031, 3, 1).AddDays(day);
                        var batch = new ProductionBatch
                        {
                            Id = Guid.NewGuid(),
                            ProductionWorkflowId = workflow.Id,
                            VariantId = variants[variant],
                            PlannedQuantity = 1,
                            Priority = priority,
                            Status = s_batchStatuses[status],
                            TargetDate = LocalDateConverter.ToStoredValue(target, s_zone),
                            WorkflowSnapshot = WorkflowSnapshotJson.Serialize(WorkflowSnapshotPolicy.Capture(workflow, stages)),
                        };
                        writer.ProductionBatches.Add(batch);
                        writer.ProductionBatchLines.Add(new ProductionBatchLine
                        {
                            Id = Guid.NewGuid(),
                            ProductionBatchId = batch.Id,
                            VariantId = variants[variant],
                            PlannedQuantity = 1,
                            CurrentStageId = stages[0].Id,
                            Disposition = BatchCreationPolicy.InitialLineDisposition,
                        });
                        seeded.Add(new SeededBatch(batch.Id, batch.Status, priority, target, variants[variant]));
                    }

                    await writer.SaveChangesAsync();
                }

                // The variant filter scopes the query to this iteration's rows.
                Guid variantFilter = variants[variantPick % variants.Length];
                string? statusFilter = statusPick < s_batchStatuses.Length ? s_batchStatuses[statusPick] : null;
                int? priorityFilter = priorityPick is >= 1 and <= 3 ? priorityPick : null;
                DateOnly from = new DateOnly(2031, 3, 1).AddDays(Math.Min(dayA, dayB));
                DateOnly to = new DateOnly(2031, 3, 1).AddDays(Math.Max(dayA, dayB));
                bool filterDates = dayA % 2 == 0;
                HashSet<Guid> expected =
                [
                    .. seeded
                        .Where(batch => batch.Variant == variantFilter
                            && (statusFilter is null || batch.Status == statusFilter)
                            && (priorityFilter is null || batch.Priority == priorityFilter)
                            && (!filterDates || (batch.Target >= from && batch.Target <= to)))
                        .Select(batch => batch.Id),
                ];
                await AssertPagesAsync(
                    expected.Count,
                    async pageNumber =>
                    {
                        await using PenguinPlankDbContext context = _fixture.CreateContext();
                        Page<ProductionBatchView> page = await new EfProductionBatchReader(context, s_zone).ListAsync(
                            new ProductionBatchQuery
                            {
                                VariantId = variantFilter,
                                Status = statusFilter,
                                Priority = priorityFilter,
                                TargetDates = filterDates ? new TargetDateRange(from, to) : TargetDateRange.Unbounded,
                                Page = new PageRequest(pageNumber, PageSize),
                            },
                            CancellationToken.None);
                        Assert.All(page.Items, item =>
                        {
                            SeededBatch batch = seeded.Single(candidate => candidate.Id == item.BatchId);
                            Assert.Equal(variantFilter, batch.Variant);
                            Assert.True(statusFilter is null || item.Status == statusFilter);
                            Assert.True(priorityFilter is null || item.Priority == priorityFilter);
                            Assert.True(!filterDates || (batch.Target >= from && batch.Target <= to));
                        });
                        return (page.TotalCount, [.. page.Items.Select(item => item.BatchId)]);
                    },
                    expected);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ListAsync_AnyEventFilterOverSeededEvents_ReturnsExactlyTheMatchingRowsAsync()
    {
        Gen<(int Status, int StartHours)> genEvent = Gen.Select(Gen.Int[0, 3], Gen.Int[0, 24 * 14], (status, startHours) => (status, startHours));
        await Gen.Select(genEvent.List[1, 8], Gen.Int[0, 4], Gen.Int[0, 14], Gen.Int[0, 14], Gen.Bool).SampleAsync(
            async sample =>
            {
                (List<(int Status, int StartHours)> specs, int statusPick, int dayA, int dayB, bool filterDates) = sample;
                string token = $"lf{Guid.NewGuid():N}";
                var seeded = new List<SeededEvent>();
                await using (PenguinPlankDbContext writer = _fixture.CreateContext())
                {
                    foreach ((int status, int startHours) in specs)
                    {
                        DateTimeOffset start = s_baseInstant.AddHours(startHours);
                        var marketEvent = new Event
                        {
                            Id = Guid.NewGuid(),
                            Name = $"{token} {Guid.NewGuid():N}",
                            Timezone = LocalDateConverter.BusinessTimeZoneId,
                            StartDate = start,
                            EndDate = start.AddHours(8),
                            Status = s_eventStatuses[status],
                        };
                        writer.Events.Add(marketEvent);
                        seeded.Add(new SeededEvent(marketEvent.Id, s_eventStatuses[status], DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, s_zone).Date)));
                    }

                    await writer.SaveChangesAsync();
                }

                EventStatus? statusFilter = statusPick < s_eventStatuses.Length ? Enum.Parse<EventStatus>(s_eventStatuses[statusPick]) : null;
                DateOnly from = new DateOnly(2031, 3, 1).AddDays(Math.Min(dayA, dayB));
                DateOnly to = new DateOnly(2031, 3, 1).AddDays(Math.Max(dayA, dayB));
                HashSet<Guid> expected =
                [
                    .. seeded
                        .Where(candidate => (statusFilter is null || candidate.Status == statusFilter.ToString())
                            && (!filterDates || (candidate.LocalStartDate >= from && candidate.LocalStartDate <= to)))
                        .Select(candidate => candidate.Id),
                ];

                // Rows from other iterations may fall in the same window, so the check covers this iteration's rows.
                HashSet<Guid> seededIds = [.. seeded.Select(candidate => candidate.Id)];
                var found = new HashSet<Guid>();
                long total = 0;
                for (int pageNumber = 1; pageNumber <= 100; pageNumber++)
                {
                    await using PenguinPlankDbContext context = _fixture.CreateContext();
                    Page<EventView> page = await new EfEventReader(context, s_zone).ListAsync(
                        new EventQuery
                        {
                            Status = statusFilter,
                            StartDates = filterDates ? new TargetDateRange(from, to) : TargetDateRange.Unbounded,
                            Page = new PageRequest(pageNumber, PageRequest.MaximumPageSize),
                        },
                        s_owner,
                        CancellationToken.None);
                    total = page.TotalCount;
                    Assert.All(page.Items, item =>
                    {
                        Assert.True(statusFilter is null || item.Status == statusFilter);
                        DateOnly localStart = DateOnly.FromDateTime(item.Start);
                        Assert.True(!filterDates || (localStart >= from && localStart <= to));
                    });
                    found.UnionWith(page.Items.Select(item => item.EventId).Where(seededIds.Contains));
                    if (!page.HasNextPage)
                    {
                        break;
                    }
                }

                Assert.True(expected.SetEquals(found), "The list did not return exactly the matching seeded events.");
                Assert.True(total >= expected.Count);
            },
            iter: Iterations);
    }

    private static async Task AssertPagesAsync<T>(
        int expectedCount,
        Func<int, Task<(long TotalCount, List<T> Items)>> readPage,
        HashSet<T> expected)
        where T : notnull
    {
        var found = new List<T>();
        int maximumPages = (expectedCount / PageSize) + 2;
        for (int pageNumber = 1; pageNumber <= maximumPages; pageNumber++)
        {
            (long totalCount, List<T> items) = await readPage(pageNumber);
            Assert.Equal(expectedCount, totalCount);
            Assert.True(items.Count <= PageSize);
            int expectedOnPage = Math.Max(0, Math.Min(PageSize, expectedCount - ((pageNumber - 1) * PageSize)));
            Assert.Equal(expectedOnPage, items.Count);
            found.AddRange(items);
        }

        Assert.Equal(expectedCount, found.Count);
        Assert.True(expected.SetEquals(found), "The pages did not return exactly the matching rows.");
    }

    private sealed record SeededMovement(Guid Id, MovementType Type, DateTimeOffset Date, Guid? Source, Guid? Destination, Guid Variant);

    private sealed record SeededBatch(Guid Id, string Status, int Priority, DateOnly Target, Guid Variant);

    private sealed record SeededEvent(Guid Id, string Status, DateOnly LocalStartDate);
}
