using CsCheck;
using PenguinPlank.Domain.Dashboard;
using PenguinPlank.Domain.Markets;
namespace UnitTests.Dashboard;
/// <summary>
/// Property 53 (requirement 13.1): the upcoming-events list is exactly the Events starting at or after now, sorted by
/// start. Property 54 (requirement 13.2): the overdue and due-before-next-event flags are exact. Property 55
/// (requirements 7.10, 8.11, 13.4): the shortage is the planned quantity minus packed minus eligible Available_Stock
/// when that is positive. Property 56 (requirement 13.5): missing Equipment and unpacked Consumables are exactly the
/// unchecked items of that kind. Each property compares the pure policy with an independent statement of the rule.
/// </summary>
public class DashboardPolicyPropertyTests
{
    private const int Iterations = 1000;
    private static readonly DateTimeOffset s_now = new(2026, 6, 1, 18, 30, 0, TimeSpan.Zero);
    private static readonly Guid[] s_eventIds = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
    private static readonly TimeZoneInfo[] s_zones =
    [
        TimeZoneInfo.FindSystemTimeZoneById("America/Los_Angeles"),
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York"),
        TimeZoneInfo.Utc,
        TimeZoneInfo.FindSystemTimeZoneById("Pacific/Auckland"),
    ];
    private static readonly Gen<PackingAttentionInput> s_genAttentionItem = Gen.Select(
        Gen.Enum<PackingItemKind>(),
        Gen.Int[0, 3],
        Gen.Int[0, 60],
        Gen.Int[0, 60],
        Gen.Int[0, 60],
        Gen.Bool,
        (kind, eventIndex, planned, packed, stock, isChecked) =>
            new PackingAttentionInput(Guid.NewGuid(), s_eventIds[eventIndex % s_eventIds.Length], kind, planned, packed, stock, isChecked));

    private static Gen<int?> OptionalHours(int minimum, int maximum) =>
        Gen.Select(Gen.Bool, Gen.Int[minimum, maximum], (hasValue, hours) => hasValue ? hours : (int?)null);

    [Fact]
    public void Select_AnyCandidates_ReturnsExactlyTheFutureEventsSortedByStart()
    {
        Gen.Int[-5000, 5000].List[0, 15].Sample(
            offsetsInSeconds =>
            {
                UpcomingEventCandidate[] candidates =
                [
                    .. offsetsInSeconds.Select(offset => new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddSeconds(offset))),
                ];
                IReadOnlyList<UpcomingEventCandidate> selected = UpcomingEventPolicy.Select(candidates, s_now);
                HashSet<Guid> expectedIds = [.. candidates.Where(candidate => candidate.StartInstant >= s_now).Select(candidate => candidate.EventId)];
                bool sameEvents = expectedIds.SetEquals(selected.Select(candidate => candidate.EventId))
                    && selected.Count == expectedIds.Count;
                bool sorted = selected.Zip(selected.Skip(1), (first, second) => first.StartInstant <= second.StartInstant).All(isOrdered => isOrdered);
                return sameEvents && sorted;
            },
            iter: Iterations);
    }

    [Fact]
    public void Select_AnyCandidatesWithALimit_ReturnsTheFirstEventsOfTheFullList()
    {
        Gen.Select(Gen.Int[-5000, 5000].List[0, 15], Gen.Int[0, 20]).Sample(
            sample =>
            {
                (List<int> offsetsInSeconds, int limit) = sample;
                UpcomingEventCandidate[] candidates =
                [
                    .. offsetsInSeconds.Select(offset => new UpcomingEventCandidate(Guid.NewGuid(), s_now.AddSeconds(offset))),
                ];
                IReadOnlyList<UpcomingEventCandidate> all = UpcomingEventPolicy.Select(candidates, s_now);
                IReadOnlyList<UpcomingEventCandidate> limited = UpcomingEventPolicy.Select(candidates, s_now, limit);
                return limited.SequenceEqual(all.Take(limit));
            },
            iter: Iterations);
    }

    [Fact]
    public void Flag_AnyBatches_FlagsOverdueByLocalDateAndDueBeforeTheNextEventExactly()
    {
        Gen.Select(
            OptionalHours(-400, 400).List[0, 12],
            Gen.Int[0, s_zones.Length - 1],
            OptionalHours(-100, 400),
            Gen.Int[-12, 12]).Sample(
            sample =>
            {
                (List<int?> targetOffsetsInHours, int zoneIndex, int? nextEventOffsetInHours, int nowOffsetInHours) = sample;
                TimeZoneInfo zone = s_zones[zoneIndex];
                DateTimeOffset now = s_now.AddHours(nowOffsetInHours);
                DateTimeOffset? nextEventStart = nextEventOffsetInHours is { } hours ? now.AddHours(hours) : null;
                BatchDeadlineInput[] batches =
                [
                    .. targetOffsetsInHours.Select(offset => new BatchDeadlineInput(
                        Guid.NewGuid(),
                        offset is { } targetHours ? now.AddHours(targetHours) : null)),
                ];
                IReadOnlyList<BatchDeadlineFlag> flags = BatchDeadlinePolicy.Flag(batches, now, zone, nextEventStart);
                DateTime today = TimeZoneInfo.ConvertTime(now, zone).Date;
                bool everyBatchOnce = flags.Count == batches.Length
                    && batches.All(batch => flags.Count(flag => flag.BatchId == batch.BatchId) == 1);
                bool flagsExact = batches.All(batch =>
                {
                    BatchDeadlineFlag flag = flags.Single(candidate => candidate.BatchId == batch.BatchId);
                    bool overdue = batch.TargetDate is { } target && TimeZoneInfo.ConvertTime(target, zone).Date < today;
                    bool beforeEvent = batch.TargetDate is { } due && nextEventStart is { } start && due < start;
                    return flag.TargetDate == batch.TargetDate && flag.IsOverdue == overdue && flag.IsDueBeforeNextEvent == beforeEvent;
                });
                DateTimeOffset?[] orderedTargets = [.. flags.Select(flag => flag.TargetDate)];
                bool ordered = orderedTargets.Zip(orderedTargets.Skip(1), (first, second) =>
                    second is null || (first is { } a && a <= second.Value)).All(isOrdered => isOrdered);
                return everyBatchOnce && flagsExact && ordered;
            },
            iter: Iterations);
    }

    [Fact]
    public void CalculateShortage_AnyQuantities_IsThePositivePartOfPlannedMinusPackedMinusStock()
    {
        Gen.Select(Gen.Int[0, int.MaxValue], Gen.Int[0, int.MaxValue], Gen.Int[0, int.MaxValue]).Sample(
            sample =>
            {
                (int planned, int packed, int stock) = sample;
                long unclamped = (long)planned - packed - stock;
                int shortage = PackingShortagePolicy.CalculateShortage(planned, packed, stock);
                return unclamped > 0 ? shortage == unclamped : shortage == 0;
            },
            iter: Iterations);
    }

    [Fact]
    public void FindShortages_AnyItems_ReturnsExactlyTheProductsWithAPositiveShortage()
    {
        s_genAttentionItem.List[0, 20].Sample(
            items =>
            {
                IReadOnlyList<PackingShortage> shortages = PackingAttentionPolicy.FindShortages(items);
                PackingAttentionInput[] expected =
                [
                    .. items.Where(item => item.Kind == PackingItemKind.Product
                        && item.PlannedQuantity - item.PackedQuantity - item.EligibleAvailableStock > 0),
                ];
                bool sameItems = shortages.Count == expected.Length
                    && expected.All(item =>
                    {
                        PackingShortage? match = shortages.SingleOrDefault(shortage => shortage.PackingItemId == item.PackingItemId);
                        return match is not null
                            && match.EventId == item.EventId
                            && match.ShortageQuantity == item.PlannedQuantity - item.PackedQuantity - item.EligibleAvailableStock;
                    });
                bool sorted = shortages.Zip(shortages.Skip(1), (first, second) =>
                    first.EventId.CompareTo(second.EventId) < 0
                    || (first.EventId == second.EventId && first.PackingItemId.CompareTo(second.PackingItemId) <= 0)).All(isOrdered => isOrdered);
                return sameItems && sorted;
            },
            iter: Iterations);
    }

    [Fact]
    public void FindMissingEquipment_AnyItems_ReturnsExactlyTheUncheckedEquipment()
    {
        s_genAttentionItem.List[0, 20].Sample(
            items =>
            {
                IReadOnlyList<PackingAttentionInput> missing = PackingAttentionPolicy.FindMissingEquipment(items);
                HashSet<Guid> expected = [.. items.Where(item => item.Kind == PackingItemKind.Equipment && !item.IsChecked).Select(item => item.PackingItemId)];
                return missing.Count == expected.Count && expected.SetEquals(missing.Select(item => item.PackingItemId));
            },
            iter: Iterations);
    }

    [Fact]
    public void FindUnpackedConsumables_AnyItems_ReturnsExactlyTheUncheckedConsumables()
    {
        s_genAttentionItem.List[0, 20].Sample(
            items =>
            {
                IReadOnlyList<PackingAttentionInput> unpacked = PackingAttentionPolicy.FindUnpackedConsumables(items);
                HashSet<Guid> expected = [.. items.Where(item => item.Kind == PackingItemKind.Consumable && !item.IsChecked).Select(item => item.PackingItemId)];
                return unpacked.Count == expected.Count && expected.SetEquals(unpacked.Select(item => item.PackingItemId));
            },
            iter: Iterations);
    }
}
