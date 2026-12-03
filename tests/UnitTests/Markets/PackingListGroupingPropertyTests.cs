using CsCheck;
using PenguinPlank.Domain.Markets;
namespace UnitTests.Markets;
/// <summary>
/// Property 58 (requirement 14.1): a Packing_List groups every item under its own kind (Product, Consumable,
/// Equipment) with the planned, allocated and packed quantities and the checklist state intact, and each item appears
/// exactly once. The shortage, missing-Equipment and unfinished-Product flags (requirement 14.2) follow from the same
/// fields.
/// </summary>
public class PackingListGroupingPropertyTests
{
    private const int Iterations = 1000;

    private static readonly Gen<PackingListLineInput> s_genLine = Gen.Select(
        Gen.Enum<PackingItemKind>(),
        Gen.Int[0, 60],
        Gen.Int[0, 60],
        Gen.Int[0, 60],
        Gen.Int[0, 60],
        Gen.Bool,
        (kind, planned, allocated, packed, stock, isChecked) =>
            new PackingListLineInput(Guid.NewGuid(), kind, planned, allocated, packed, stock, isChecked));

    [Fact]
    public void Group_AnyLines_PutsEveryLineUnderItsOwnKindExactlyOnceWithItsFieldsIntact()
    {
        s_genLine.List[0, 25].Sample(
            lines =>
            {
                IReadOnlyList<PackingListGroup> groups = PackingListGrouper.Group(lines);
                bool oneGroupPerKind = groups.Select(group => group.Kind).SequenceEqual(
                    [PackingItemKind.Product, PackingItemKind.Consumable, PackingItemKind.Equipment]);
                bool eachKindHoldsItsLinesInOrder = groups.All(group =>
                    group.Lines.Select(line => line.Line).SequenceEqual(lines.Where(line => line.Kind == group.Kind)));
                bool everyLineExactlyOnce = groups.Sum(group => group.Lines.Count) == lines.Count;
                return oneGroupPerKind && eachKindHoldsItsLinesInOrder && everyLineExactlyOnce;
            },
            iter: Iterations);
    }

    [Fact]
    public void Group_AnyLines_FlagsShortagesMissingEquipmentAndUnfinishedProductsFromTheLineFields()
    {
        s_genLine.List[0, 25].Sample(
            lines =>
            {
                IEnumerable<PackingListLine> flagged = PackingListGrouper.Group(lines).SelectMany(group => group.Lines);
                return flagged.All(line =>
                {
                    PackingListLineInput input = line.Line;
                    bool isProduct = input.Kind == PackingItemKind.Product;
                    long shortage = (long)input.PlannedQuantity - input.PackedQuantity - input.EligibleAvailableStock;
                    int expectedShortage = isProduct && shortage > 0 ? (int)shortage : 0;
                    return line.ShortageQuantity == expectedShortage
                        && line.IsMissingEquipment == (input.Kind == PackingItemKind.Equipment && !input.IsChecked)
                        && line.IsUnfinishedProduct == (isProduct && input.PackedQuantity < input.PlannedQuantity);
                });
            },
            iter: Iterations);
    }
}
