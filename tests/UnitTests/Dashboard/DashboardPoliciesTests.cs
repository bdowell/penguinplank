using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Dashboard;
using PenguinPlank.Domain.Markets;

namespace UnitTests.Dashboard;

/// <summary>
/// Unit tests for the dashboard and packing-list policies (requirements 13.1, 13.2, 13.4, 13.5, 13.11, 14.1, 14.2).
/// </summary>
public sealed class DashboardPoliciesTests
{
    private static readonly TimeZoneInfo s_zone = TimeZoneInfo.FindSystemTimeZoneById(LocalDateConverter.BusinessTimeZoneId);
    private static readonly DateTimeOffset s_now = new(2026, 6, 10, 17, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset LocalDay(int month, int day) =>
        LocalDateConverter.ToStoredValue(new DateOnly(2026, month, day), s_zone);

    [Fact]
    public void Select_MixedStarts_ReturnsOnlyFutureEventsInStartOrder()
    {
        var past = new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddMinutes(-1));
        var atNow = new UpcomingEventCandidate(Guid.NewGuid(), s_now);
        var later = new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddDays(5));
        var soon = new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddDays(1));

        IReadOnlyList<UpcomingEventCandidate> result = UpcomingEventPolicy.Select([later, past, soon, atNow], s_now);

        Assert.Equal([atNow, soon, later], result);
    }

    [Fact]
    public void Select_EventThatStartedButHasNotEnded_IsStillUpcoming()
    {
        var running = new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddHours(-2), s_now.AddHours(4));
        var ended = new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddHours(-8), s_now.AddHours(-1));

        IReadOnlyList<UpcomingEventCandidate> result = UpcomingEventPolicy.Select([ended, running], s_now);

        Assert.Equal([running], result);
    }

    [Fact]
    public void Select_MaximumCount_TruncatesAfterOrdering()
    {
        UpcomingEventCandidate[] events = Enumerable.Range(1, 5)
            .Select(day => new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddDays(6 - day)))
            .ToArray();

        IReadOnlyList<UpcomingEventCandidate> result = UpcomingEventPolicy.Select(events, s_now, 2);

        Assert.Equal(events[4].EventId, result[0].EventId);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Select_NegativeMaximumCount_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => UpcomingEventPolicy.Select([], s_now, -1));
    }

    [Fact]
    public void Flag_TargetDates_OrdersByDateWithUndatedLast()
    {
        var undated = new BatchDeadlineInput(Guid.NewGuid(), null);
        var june20 = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 20));
        var june5 = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 5));

        IReadOnlyList<BatchDeadlineFlag> result = BatchDeadlinePolicy.Flag([undated, june20, june5], s_now, s_zone, null);

        Assert.Equal([june5.BatchId, june20.BatchId, undated.BatchId], result.Select(flag => flag.BatchId));
        Assert.False(result[2].IsOverdue);
        Assert.False(result[2].IsDueBeforeNextEvent);
    }

    [Fact]
    public void Flag_TargetIsToday_IsNotOverdue()
    {
        // 17:00 UTC on June 10 is 10:00 on June 10 in Los Angeles.
        var today = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 10));
        var yesterday = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 9));

        IReadOnlyList<BatchDeadlineFlag> result = BatchDeadlinePolicy.Flag([today, yesterday], s_now, s_zone, null);

        Assert.True(result.Single(flag => flag.BatchId == yesterday.BatchId).IsOverdue);
        Assert.False(result.Single(flag => flag.BatchId == today.BatchId).IsOverdue);
    }

    [Fact]
    public void Flag_LocalDayDiffersFromUtcDay_UsesTheZoneCalendar()
    {
        // 03:00 UTC on June 11 is still June 10 in Los Angeles, so a June 10 target is not overdue.
        DateTimeOffset lateEvening = new(2026, 6, 11, 3, 0, 0, TimeSpan.Zero);
        var target = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 10));

        IReadOnlyList<BatchDeadlineFlag> result = BatchDeadlinePolicy.Flag([target], lateEvening, s_zone, null);

        Assert.False(result[0].IsOverdue);
    }

    [Fact]
    public void Flag_NextEventStart_MarksOnlyEarlierTargets()
    {
        DateTimeOffset eventStart = LocalDay(6, 15).AddHours(9);
        var before = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 14));
        var sameDay = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 15));
        var after = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 16));

        IReadOnlyList<BatchDeadlineFlag> result = BatchDeadlinePolicy.Flag([before, sameDay, after], s_now, s_zone, eventStart);

        Assert.Equal([true, true, false], result.Select(flag => flag.IsDueBeforeNextEvent));
    }

    [Fact]
    public void Flag_NoNextEvent_NeverMarksDueBeforeNextEvent()
    {
        var batch = new BatchDeadlineInput(Guid.NewGuid(), LocalDay(6, 11));

        Assert.False(BatchDeadlinePolicy.Flag([batch], s_now, s_zone, null)[0].IsDueBeforeNextEvent);
    }

    private static PackingAttentionInput Line(
        PackingItemKind kind,
        int planned = 5,
        int packed = 0,
        int stock = 0,
        bool isChecked = false,
        Guid? eventId = null) =>
        new(Guid.NewGuid(), eventId ?? Guid.NewGuid(), kind, planned, packed, stock, isChecked);

    [Fact]
    public void FindShortages_ProductLines_ReportsOnlyPositiveShortages()
    {
        PackingAttentionInput short1 = Line(PackingItemKind.Product, planned: 10, packed: 2, stock: 3);
        PackingAttentionInput covered = Line(PackingItemKind.Product, planned: 10, packed: 2, stock: 8);
        PackingAttentionInput consumable = Line(PackingItemKind.Consumable, planned: 10);

        IReadOnlyList<PackingShortage> result = PackingAttentionPolicy.FindShortages([short1, covered, consumable]);

        PackingShortage shortage = Assert.Single(result);
        Assert.Equal(short1.PackingItemId, shortage.PackingItemId);
        Assert.Equal(5, shortage.ShortageQuantity);
    }

    [Fact]
    public void FindMissingEquipment_MixedChecklist_ReturnsUncheckedEquipmentOnly()
    {
        PackingAttentionInput missing = Line(PackingItemKind.Equipment, isChecked: false);
        PackingAttentionInput present = Line(PackingItemKind.Equipment, isChecked: true);
        PackingAttentionInput consumable = Line(PackingItemKind.Consumable, isChecked: false);

        IReadOnlyList<PackingAttentionInput> result = PackingAttentionPolicy.FindMissingEquipment([missing, present, consumable]);

        Assert.Equal([missing.PackingItemId], result.Select(item => item.PackingItemId));
    }

    [Fact]
    public void FindUnpackedConsumables_MixedChecklist_ReturnsUncheckedConsumablesOnly()
    {
        PackingAttentionInput unpacked = Line(PackingItemKind.Consumable, isChecked: false);
        PackingAttentionInput packed = Line(PackingItemKind.Consumable, isChecked: true);
        PackingAttentionInput equipment = Line(PackingItemKind.Equipment, isChecked: false);

        IReadOnlyList<PackingAttentionInput> result = PackingAttentionPolicy.FindUnpackedConsumables([unpacked, packed, equipment]);

        Assert.Equal([unpacked.PackingItemId], result.Select(item => item.PackingItemId));
    }

    [Fact]
    public void Group_MixedKinds_ReturnsThreeGroupsWithFlags()
    {
        var product = new PackingListLineInput(Guid.NewGuid(), PackingItemKind.Product, 10, 8, 4, 3, false);
        var equipment = new PackingListLineInput(Guid.NewGuid(), PackingItemKind.Equipment, 1, 0, 0, 0, false);
        var checkedEquipment = new PackingListLineInput(Guid.NewGuid(), PackingItemKind.Equipment, 1, 0, 1, 0, true);

        IReadOnlyList<PackingListGroup> groups = PackingListGrouper.Group([equipment, product, checkedEquipment]);

        Assert.Equal(
            [PackingItemKind.Product, PackingItemKind.Consumable, PackingItemKind.Equipment],
            groups.Select(group => group.Kind));
        PackingListLine productLine = Assert.Single(groups[0].Lines);
        Assert.Equal(3, productLine.ShortageQuantity);
        Assert.True(productLine.IsUnfinishedProduct);
        Assert.Empty(groups[1].Lines);
        Assert.Equal([true, false], groups[2].Lines.Select(line => line.IsMissingEquipment));
    }

    [Fact]
    public void Group_FullyPackedProduct_HasNoFlags()
    {
        var product = new PackingListLineInput(Guid.NewGuid(), PackingItemKind.Product, 4, 4, 4, 0, true);

        PackingListLine line = Assert.Single(PackingListGrouper.Group([product])[0].Lines);

        Assert.Equal(0, line.ShortageQuantity);
        Assert.False(line.IsUnfinishedProduct);
    }
}
