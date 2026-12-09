using PenguinPlank.Api.Endpoints;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Contracts.Dashboard;

namespace UnitTests.Dashboard;

/// <summary>Unit tests for <see cref="DashboardContractMapper"/> (requirements 13.9, 13.10).</summary>
public sealed class DashboardContractMapperTests
{
    [Fact]
    public void ToResponse_OverdueBatchShortageAndPackingItems_LinkToTheirResolvingRecords()
    {
        Guid batchId = Guid.NewGuid();
        Guid eventId = Guid.NewGuid();
        var view = new DashboardView
        {
            GeneratedAtUtc = DateTimeOffset.UnixEpoch,
            NextEvents =
            [
                new DashboardEventView { EventId = eventId, Name = "Pier market", StartInstant = DateTimeOffset.UnixEpoch },
            ],
            ProductionDeadlines =
            [
                new DashboardBatchView
                {
                    BatchId = batchId,
                    Priority = 2,
                    PlannedQuantity = 10,
                    RemainingQuantity = 4,
                    IsOverdue = true,
                    IsDueBeforeNextEvent = true,
                    TargetDate = new DateOnly(2027, 1, 2),
                },
            ],
            BlockedStages =
            [
                new DashboardBlockedStageView
                {
                    BatchId = batchId,
                    LineId = Guid.NewGuid(),
                    RemainingQuantity = 4,
                    WaitUntilUtc = DateTimeOffset.UnixEpoch,
                    NextStageName = "Sand",
                },
            ],
            Shortages =
            [
                new DashboardShortageView
                {
                    EventId = eventId,
                    EventName = "Pier market",
                    PackingItemId = Guid.NewGuid(),
                    PlannedQuantity = 10,
                    PackedQuantity = 3,
                    ShortageQuantity = 5,
                },
            ],
            MissingEquipment =
            [
                new DashboardPackingItemView { EventId = eventId, EventName = "Pier market", PackingItemId = Guid.NewGuid(), PlannedQuantity = 1 },
            ],
            UnpackedConsumables = [],
        };

        DashboardResponse response = DashboardContractMapper.ToResponse(view);

        Assert.Equal($"/api/v1/events/{eventId:D}", Assert.Single(response.NextEvents).Link);
        DashboardBatchResponse batch = Assert.Single(response.ProductionDeadlines);
        Assert.Equal($"/api/v1/production-batches/{batchId:D}", batch.Link);
        Assert.Equal((true, true, 4), (batch.IsOverdue, batch.IsDueBeforeNextEvent, batch.RemainingQuantity));
        Assert.Equal($"/api/v1/production-batches/{batchId:D}", Assert.Single(response.BlockedStages).Link);
        DashboardShortageResponse shortage = Assert.Single(response.Shortages);
        Assert.Equal($"/api/v1/events/{eventId:D}/packing-items", shortage.Link);
        Assert.Equal(5, shortage.ShortageQuantity);
        Assert.Equal($"/api/v1/events/{eventId:D}/packing-items", Assert.Single(response.MissingEquipment).Link);
        Assert.Empty(response.UnpackedConsumables);
    }

    [Fact]
    public void DescribeNextAction_WithAndWithoutNextStage_NamesTheAction()
    {
        Assert.Equal("Advance to Sand when the wait ends.", DashboardContractMapper.DescribeNextAction("Sand"));
        Assert.Equal("Complete the batch when the wait ends.", DashboardContractMapper.DescribeNextAction(null));
        Assert.Equal("Complete the batch when the wait ends.", DashboardContractMapper.DescribeNextAction("  "));
    }

    [Fact]
    public void ToResponse_NullView_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => DashboardContractMapper.ToResponse(null!));
    }

    [Fact]
    public void DashboardResponse_HasOnlyPhaseBPanels()
    {
        string[] panels = [.. typeof(DashboardResponse).GetProperties().Select(property => property.Name)];

        Assert.Equal(
            ["BlockedStages", "BusinessTimeZone", "BusinessToday", "GeneratedAtUtc", "MissingEquipment", "NextEvents", "ProductionDeadlines", "Shortages", "UnpackedConsumables"],
            panels.Order(StringComparer.Ordinal));
    }
}
