using System.Globalization;
using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Web.Markets;

/// <summary>Display rules for the phone packing view and the printable Packing_List.</summary>
/// <remarks>Every flag is stated in words so it does not depend on colour (requirement 14.2).</remarks>
public static class PackingListView
{
    /// <summary>Describes what is wrong with a line, in the order shortage, missing equipment, unfinished.</summary>
    /// <param name="line">The Packing_List line.</param>
    /// <returns>One text per problem; empty when the line has none.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="line"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<string> DescribeProblems(PackingListLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);
        List<string> problems = [];
        if (line.ShortageQuantity > 0)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"Shortage: short by {line.ShortageQuantity}"));
        }

        if (line.IsMissingEquipment)
        {
            problems.Add("Missing equipment: not checked off");
        }

        if (line.IsUnfinishedProduct)
        {
            problems.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Unfinished: packed {line.PackedQuantity} of {line.PlannedQuantity}"));
        }

        return problems;
    }

    /// <summary>Describes the totals of problems on a Packing_List.</summary>
    /// <param name="list">The Packing_List.</param>
    /// <returns>A sentence that names each problem count, or a statement that nothing is outstanding.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="list"/> is <see langword="null"/>.</exception>
    public static string DescribeSummary(PackingListResponse list)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (list.ShortageCount == 0 && list.MissingEquipmentCount == 0 && list.UnfinishedProductCount == 0)
        {
            return "No shortages, missing equipment or unfinished products.";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{list.ShortageCount} shortages, {list.MissingEquipmentCount} missing equipment, {list.UnfinishedProductCount} unfinished products.");
    }
}
