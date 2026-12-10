namespace PenguinPlank.Web.Costing;

/// <summary>The recipe field a validation message belongs to.</summary>
public enum RecipeField
{
    /// <summary>The recipe as a whole, such as the number of parts.</summary>
    Recipe,

    /// <summary>The part name.</summary>
    PartName,

    /// <summary>The pieces per product.</summary>
    Pieces,

    /// <summary>The construction.</summary>
    Construction,

    /// <summary>The waste allowance.</summary>
    Waste,

    /// <summary>The finished length.</summary>
    Length,

    /// <summary>The finished width.</summary>
    Width,

    /// <summary>The finished thickness.</summary>
    Thickness,

    /// <summary>The wood groups of a part as a whole, such as having none.</summary>
    WoodGroups,

    /// <summary>The wood type of a group.</summary>
    StripWood,

    /// <summary>The strip count of a group.</summary>
    StripCount,

    /// <summary>The strip width of a group.</summary>
    StripWidth,

    /// <summary>The price of a group.</summary>
    StripPrice,

    /// <summary>The strip widths of a part not adding up to its finished width.</summary>
    WidthTotal,
}

/// <summary>One thing wrong with a recipe, and where.</summary>
/// <param name="PartIndex">The zero-based part, or -1 for the recipe as a whole.</param>
/// <param name="StripIndex">The zero-based wood group, when the message is about one.</param>
/// <param name="Field">The field the message belongs to.</param>
/// <param name="Message">A caller-safe message.</param>
public sealed record RecipeIssue(int PartIndex, int? StripIndex, RecipeField Field, string Message);

/// <summary>Whether a part's strip widths can be compared with its finished width, and how they compare.</summary>
public enum WidthState
{
    /// <summary>Some value needed for the comparison is missing.</summary>
    Incomplete,

    /// <summary>The strips add up to the finished width.</summary>
    Match,

    /// <summary>The strips add up to less than the finished width.</summary>
    Under,

    /// <summary>The strips add up to more than the finished width.</summary>
    Over,
}

/// <summary>The comparison of a part's strip widths with its finished width.</summary>
/// <param name="State">How the totals compare.</param>
/// <param name="Total">The sum of count times width over the groups that are complete.</param>
/// <param name="Target">The part's finished width, when it is a usable number.</param>
/// <param name="Difference">How far short or over the strips are; zero unless short or over.</param>
/// <param name="Needs">What is still missing when the state is incomplete.</param>
public sealed record WidthCheck(WidthState State, decimal Total, decimal? Target, decimal Difference, IReadOnlyList<string> Needs)
{
    /// <summary>Gets a sentence describing the comparison.</summary>
    public string Message => State switch
    {
        WidthState.Match => $"Strip widths total {DecimalText.FormatInches(Total)} in, matching the {DecimalText.FormatInches(Target!.Value)} in finished width.",
        WidthState.Under => $"Strip widths total {DecimalText.FormatInches(Total)} in of {DecimalText.FormatInches(Target!.Value)} in: {DecimalText.FormatInches(Difference)} in short.",
        WidthState.Over => $"Strip widths total {DecimalText.FormatInches(Total)} in of {DecimalText.FormatInches(Target!.Value)} in: {DecimalText.FormatInches(Difference)} in over.",
        _ => $"Enter {JoinNeeds(Needs)} to compare the strip widths with the finished width.",
    };

    private static string JoinNeeds(IReadOnlyList<string> needs) => needs.Count switch
    {
        0 => "the missing values",
        1 => needs[0],
        2 => $"{needs[0]} and {needs[1]}",
        _ => $"{string.Join(", ", needs.Take(needs.Count - 1))}, and {needs[^1]}",
    };
}

/// <summary>The board feet and cost of one finished product, as far as they can be worked out from the inputs.</summary>
/// <param name="BoardFeet">The board feet of all parts including waste, or null while a part is incomplete.</param>
/// <param name="Cost">The cost of the wood groups that have a price, or null when none could be worked out.</param>
/// <param name="UnpricedGroups">The number of wood groups with no price (a blank price, not an explicit zero).</param>
/// <param name="CostIsIncomplete">Whether the cost leaves out a wood group.</param>
public sealed record RecipeTotals(decimal? BoardFeet, decimal? Cost, int UnpricedGroups, bool CostIsIncomplete);

/// <summary>
/// Checks a recipe being edited with the same rules the server applies when it is saved (<c>LumberRecipePolicy</c>), so
/// problems show before a save is attempted. The server stays authoritative.
/// </summary>
public static class RecipeChecks
{
    /// <summary>The most parts a recipe may have.</summary>
    public const int MaximumParts = 20;

    /// <summary>The most identical pieces one part may stand for.</summary>
    public const int MaximumPartQuantity = 100;

    /// <summary>The longest part name.</summary>
    public const int MaximumNameLength = 100;

    /// <summary>The most wood groups one part may have.</summary>
    public const int MaximumGroups = 100;

    private const decimal MaximumDimension = 99999999.9999m;
    private const decimal MaximumRate = 9999999999999.999999m;
    private static readonly string[] s_grains = ["Face", "Edge", "End"];

    /// <summary>Compares a part's strip widths with its finished width. Only exact equality counts as a match, as on the server.</summary>
    /// <param name="part">The part to check.</param>
    public static WidthCheck CheckWidth(PartEdit part)
    {
        ArgumentNullException.ThrowIfNull(part);
        List<string> needs = [];
        decimal? target = IsDimension(part.WidthInches) ? part.WidthInches : null;
        if (target is null)
        {
            needs.Add("the part's finished width");
        }

        if (part.Strips.Count == 0)
        {
            needs.Add("at least one wood group");
        }

        decimal total = 0;
        for (int index = 0; index < part.Strips.Count; index++)
        {
            StripEdit strip = part.Strips[index];
            string group = $"wood group {index + 1}";
            bool countOk = strip.Count > 0;
            bool widthOk = IsDimension(strip.WidthInches);
            if (!countOk)
            {
                needs.Add($"the strip count of {group}");
            }

            if (!widthOk)
            {
                needs.Add($"the strip width of {group}");
            }

            if (countOk && widthOk)
            {
                // widthOk means IsDimension accepted the width, which requires a value.
                total += strip.Count * strip.WidthInches!.Value;
            }
        }

        if (needs.Count > 0)
        {
            return new WidthCheck(WidthState.Incomplete, total, target, 0, needs);
        }

        if (total == target)
        {
            return new WidthCheck(WidthState.Match, total, target, 0, []);
        }

        return total < target
            // A null target added a need above and returned Incomplete, so target is set here.
            ? new WidthCheck(WidthState.Under, total, target, target!.Value - total, [])
            : new WidthCheck(WidthState.Over, total, target, total - target!.Value, []);
    }

    /// <summary>Lists everything the server would reject, in the order the fields appear on the screen.</summary>
    /// <param name="recipe">The recipe to check.</param>
    public static IReadOnlyList<RecipeIssue> Validate(RecipeEdit recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        List<RecipeIssue> issues = [];
        if (recipe.Parts.Count is 0 or > MaximumParts)
        {
            issues.Add(new RecipeIssue(-1, null, RecipeField.Recipe, $"A recipe needs 1 to {MaximumParts} parts."));
            return issues;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int partIndex = 0; partIndex < recipe.Parts.Count; partIndex++)
        {
            PartEdit part = recipe.Parts[partIndex];
            string name = part.Name.Trim();
            if (name.Length == 0 || name.Length > MaximumNameLength)
            {
                issues.Add(new RecipeIssue(partIndex, null, RecipeField.PartName, $"Enter a part name of 1 to {MaximumNameLength} characters."));
            }
            else if (!names.Add(name))
            {
                issues.Add(new RecipeIssue(partIndex, null, RecipeField.PartName, "Each part needs a different name."));
            }

            if (part.Quantity is < 1 or > MaximumPartQuantity)
            {
                issues.Add(new RecipeIssue(partIndex, null, RecipeField.Pieces, $"Pieces per product must be from 1 to {MaximumPartQuantity}."));
            }

            if (!s_grains.Contains(part.Grain, StringComparer.OrdinalIgnoreCase))
            {
                issues.Add(new RecipeIssue(partIndex, null, RecipeField.Construction, "Choose a construction."));
            }

            if (part.WastePercent is not decimal waste || waste < 0 || waste > MaximumDimension || decimal.Round(waste, 4) != waste)
            {
                issues.Add(new RecipeIssue(partIndex, null, RecipeField.Waste, "Waste must be a percentage of 0 or more with at most four decimal places."));
            }

            AddDimensionIssue(issues, partIndex, RecipeField.Length, part.LengthInches, "Finished length");
            AddDimensionIssue(issues, partIndex, RecipeField.Width, part.WidthInches, "Finished width");
            AddDimensionIssue(issues, partIndex, RecipeField.Thickness, part.ThicknessInches, "Finished thickness");
            AddWoodGroupIssues(issues, partIndex, part);
        }

        return issues;
    }

    /// <summary>Works out the board feet and cost of one finished product.</summary>
    /// <param name="recipe">The recipe being edited.</param>
    public static RecipeTotals Totals(RecipeEdit recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        decimal boardFeet = 0;
        bool boardFeetKnown = recipe.Parts.Count > 0;
        decimal cost = 0;
        bool anyCost = false;
        bool incomplete = false;
        int unpriced = 0;
        foreach (PartEdit part in recipe.Parts)
        {
            if (part.BoardFeet() is decimal partBoardFeet)
            {
                boardFeet += partBoardFeet;
            }
            else
            {
                boardFeetKnown = false;
            }

            foreach (StripEdit strip in part.Strips)
            {
                decimal? groupBoardFeet = LumberBoardFeet.ForStrip(
                    part.LengthInches, part.ThicknessInches, part.Quantity, part.WastePercent ?? 0, strip.Count, strip.WidthInches);
                if (groupBoardFeet is null)
                {
                    incomplete = true;
                }
                else if (strip.PricePerBoardFoot is decimal price)
                {
                    cost += groupBoardFeet.Value * price;
                    anyCost = true;
                }
                else
                {
                    unpriced++;
                    incomplete = true;
                }
            }
        }

        return new RecipeTotals(boardFeetKnown ? boardFeet : null, anyCost ? cost : null, unpriced, incomplete);
    }

    private static void AddWoodGroupIssues(List<RecipeIssue> issues, int partIndex, PartEdit part)
    {
        if (part.Strips.Count is 0 or > MaximumGroups)
        {
            issues.Add(new RecipeIssue(partIndex, null, RecipeField.WoodGroups, $"Add 1 to {MaximumGroups} wood groups."));
            return;
        }

        for (int index = 0; index < part.Strips.Count; index++)
        {
            StripEdit strip = part.Strips[index];
            string group = $"Wood group {index + 1}";
            if (string.IsNullOrWhiteSpace(strip.Wood) || strip.Wood.Trim().Length > MaximumNameLength)
            {
                issues.Add(new RecipeIssue(partIndex, index, RecipeField.StripWood, $"{group}: choose a wood type."));
            }

            if (strip.Count <= 0)
            {
                issues.Add(new RecipeIssue(partIndex, index, RecipeField.StripCount, $"{group}: the strip count must be at least 1."));
            }

            if (!IsDimension(strip.WidthInches))
            {
                issues.Add(new RecipeIssue(partIndex, index, RecipeField.StripWidth, $"{group}: enter a strip width above 0 with at most four decimal places."));
            }

            if (strip.PricePerBoardFoot is decimal price && (price < 0 || price > MaximumRate || decimal.Round(price, 6) != price))
            {
                issues.Add(new RecipeIssue(partIndex, index, RecipeField.StripPrice, $"{group}: the price must be 0 or more with at most six decimal places."));
            }
        }

        WidthCheck width = CheckWidth(part);
        if (width.State is WidthState.Under or WidthState.Over)
        {
            issues.Add(new RecipeIssue(partIndex, null, RecipeField.WidthTotal, width.Message));
        }
    }

    private static void AddDimensionIssue(List<RecipeIssue> issues, int partIndex, RecipeField field, decimal? value, string label)
    {
        if (!IsDimension(value))
        {
            issues.Add(new RecipeIssue(partIndex, null, field, $"{label} must be above 0 with at most four decimal places."));
        }
    }

    private static bool IsDimension(decimal? value) =>
        value is decimal number && number > 0 && number <= MaximumDimension && decimal.Round(number, 4) == number;
}
