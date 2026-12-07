using System.Globalization;
using System.Text;
using PenguinPlank.Contracts.Costing;

namespace PenguinPlank.Web.Fulfillment;

/// <summary>
/// The usable raw lumber on hand and the Buy overrides entered for one plan scope. The app does not track raw lumber, so these
/// are planning inputs kept for the browser session. A missing entry means unknown, never zero.
/// </summary>
public sealed class LumberInputs
{
    /// <summary>Gets the usable board feet on hand by wood name.</summary>
    public Dictionary<string, decimal> OnHand { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the board feet to buy entered by hand, by wood name.</summary>
    public Dictionary<string, decimal> BuyOverride { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>One wood on the shopping list.</summary>
/// <param name="Wood">The wood type: species, thickness and grade.</param>
/// <param name="Required">The board feet the build needs, including waste.</param>
/// <param name="OnHand">The usable board feet on hand, or <see langword="null"/> when unknown.</param>
/// <param name="DefaultBuy">The requirement minus on-hand, floored at zero; null while on-hand is unknown.</param>
/// <param name="BuyOverride">The board feet to buy entered by hand, if any.</param>
/// <param name="Price">The price per board foot, or <see langword="null"/> when unknown.</param>
/// <param name="PriceSource">"WoodType", "Recipe" or "Missing".</param>
public sealed record ShoppingListLine(
    string Wood,
    decimal Required,
    decimal? OnHand,
    decimal? DefaultBuy,
    decimal? BuyOverride,
    decimal? Price,
    string PriceSource)
{
    /// <summary>Gets the board feet to buy: the override, else the default.</summary>
    public decimal? Buy => BuyOverride ?? DefaultBuy;

    /// <summary>Gets the estimated cost rounded to the cent, or <see langword="null"/> when the quantity or the price is unknown.</summary>
    public decimal? Cost => Buy is decimal buy && Price is decimal price ? LumberMoney.Round(buy * price) : null;
}

/// <summary>Why a shopping list covers only part of the plan.</summary>
/// <param name="MissingRecipes">Products to make without a saved recipe.</param>
/// <param name="InvalidRecipes">Products whose saved recipe is no longer valid.</param>
/// <param name="ExcludedMakeUnits">Units to make left out: their match must be checked first.</param>
/// <param name="UnresolvedUnits">Units whose make quantity is not decided yet.</param>
public sealed record ShoppingListGaps(IReadOnlyList<string> MissingRecipes, IReadOnlyList<string> InvalidRecipes, int ExcludedMakeUnits, int UnresolvedUnits)
{
    /// <summary>Gets no gaps.</summary>
    public static ShoppingListGaps None { get; } = new([], [], 0, 0);
}

/// <summary>The shopping list for a plan scope.</summary>
/// <param name="Lines">One line per wood.</param>
/// <param name="Gaps">What the list does not cover.</param>
public sealed record ShoppingList(IReadOnlyList<ShoppingListLine> Lines, ShoppingListGaps Gaps)
{
    /// <summary>Gets the total of the known line costs.</summary>
    public decimal Total => Lines.Sum(line => line.Cost ?? 0m);

    /// <summary>Gets the total as text: the dollar amount, or "Unknown" when no line has a known cost.</summary>
    /// <param name="culture">The culture for numbers.</param>
    /// <returns>The text.</returns>
    public string TotalText(CultureInfo culture) =>
        Lines.Count > 0 && Lines.All(line => line.Cost is null) ? "Unknown" : "$" + Total.ToString("N2", culture);

    /// <summary>Gets the woods whose on-hand amount is unknown and has no Buy override.</summary>
    public int UnknownOnHand => Lines.Count(line => line.OnHand is null && line.BuyOverride is null);

    /// <summary>Gets the woods with no price.</summary>
    public int MissingPrices => Lines.Count(line => line.Price is null);

    /// <summary>Gets a value indicating whether the total covers only part of the plan.</summary>
    public bool IsPartial =>
        Lines.Any(line => line.Cost is null)
        || Gaps.MissingRecipes.Count > 0
        || Gaps.InvalidRecipes.Count > 0
        || Gaps.ExcludedMakeUnits > 0
        || Gaps.UnresolvedUnits > 0;
}

/// <summary>The rounding policy for estimated lumber costs.</summary>
public static class LumberMoney
{
    /// <summary>Rounds a USD amount to the cent, halves away from zero.</summary>
    /// <param name="amount">The amount.</param>
    /// <returns>The rounded amount.</returns>
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

/// <summary>Builds the shopping list from the plan's lumber requirements and the entered on-hand and Buy amounts.</summary>
public static class LumberShoppingListBuilder
{
    /// <summary>Builds the list.</summary>
    /// <param name="rows">The board feet per wood for the confirmed make quantities.</param>
    /// <param name="inputs">The on-hand and Buy amounts entered for this scope.</param>
    /// <param name="gaps">What the requirements do not cover.</param>
    /// <returns>The list.</returns>
    public static ShoppingList Build(IReadOnlyList<LumberPlanRowContract> rows, LumberInputs inputs, ShoppingListGaps gaps)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(gaps);
        return new ShoppingList(
            [
                .. rows.Select(row =>
                {
                    decimal? onHand = inputs.OnHand.TryGetValue(row.Wood, out decimal amount) ? amount : null;
                    decimal? buyOverride = inputs.BuyOverride.TryGetValue(row.Wood, out decimal buy) ? buy : null;
                    decimal? defaultBuy = onHand is decimal have ? Math.Max(0m, row.BoardFeet - have) : null;
                    return new ShoppingListLine(row.Wood, row.BoardFeet, onHand, defaultBuy, buyOverride, row.PricePerBoardFoot, row.PriceSource);
                }),
            ],
            gaps);
    }

    /// <summary>Sets every unknown on-hand amount to zero, the explicit "Assume zero on hand" choice.</summary>
    /// <param name="list">The current list.</param>
    /// <param name="inputs">The inputs to change.</param>
    public static void AssumeZeroOnHand(ShoppingList list, LumberInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(inputs);
        foreach (ShoppingListLine line in list.Lines.Where(line => line.OnHand is null))
        {
            inputs.OnHand[line.Wood] = 0m;
        }
    }
}

/// <summary>Formats the shopping list as plain text to copy or take to the lumberyard.</summary>
public static class ShoppingListText
{
    /// <summary>Formats the list.</summary>
    /// <param name="scope">What the list covers, for example "All open orders (3)" or "Faire order PVS5XPKGAX".</param>
    /// <param name="list">The list.</param>
    /// <param name="culture">The culture for numbers.</param>
    /// <returns>The text.</returns>
    public static string Format(string scope, ShoppingList list, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(culture);
        var text = new StringBuilder();
        text.Append("Lumber shopping list: ").AppendLine(scope);
        foreach (ShoppingListLine line in list.Lines)
        {
            string buy = line.Buy is decimal amount ? amount.ToString("N1", culture) + " bd ft" : "? bd ft (on hand unknown)";
            string cost = line.Cost is decimal value ? "$" + value.ToString("N2", culture) : "price unknown";
            string price = line.Price is decimal each ? " @ $" + each.ToString("N2", culture) + "/bd ft" : string.Empty;
            text.Append("- ").Append(line.Wood).Append(": buy ").Append(buy).Append(price).Append(" = ").AppendLine(cost);
        }

        text.Append("Estimated total: $").Append(list.Total.ToString("N2", culture));
        if (list.IsPartial)
        {
            text.Append(" (partial)");
        }

        text.AppendLine();
        foreach (string gap in Describe(list, culture))
        {
            text.Append("Note: ").AppendLine(gap);
        }

        return text.ToString();
    }

    /// <summary>Describes what the list does not cover.</summary>
    /// <param name="list">The list.</param>
    /// <param name="culture">The culture for numbers.</param>
    /// <returns>One sentence per gap.</returns>
    public static IReadOnlyList<string> Describe(ShoppingList list, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(culture);
        List<string> notes = [];
        if (list.Gaps.MissingRecipes.Count > 0)
        {
            notes.Add("No recipe yet, so not included: " + string.Join(", ", list.Gaps.MissingRecipes) + ".");
        }

        if (list.Gaps.InvalidRecipes.Count > 0)
        {
            notes.Add("Recipe needs fixing, so not included: " + string.Join(", ", list.Gaps.InvalidRecipes) + ".");
        }

        if (list.Gaps.ExcludedMakeUnits > 0)
        {
            notes.Add($"{list.Gaps.ExcludedMakeUnits.ToString("N0", culture)} units to make are not included until their catalog match is checked.");
        }

        if (list.Gaps.UnresolvedUnits > 0)
        {
            notes.Add($"{list.Gaps.UnresolvedUnits.ToString("N0", culture)} units are not decided yet (stock, Shopify link or match), so their lumber is not included.");
        }

        if (list.UnknownOnHand > 0)
        {
            notes.Add($"On-hand lumber is unknown for {list.UnknownOnHand.ToString("N0", culture)} {(list.UnknownOnHand == 1 ? "wood" : "woods")}; enter it or choose Assume zero on hand.");
        }

        if (list.MissingPrices > 0)
        {
            notes.Add($"{list.MissingPrices.ToString("N0", culture)} {(list.MissingPrices == 1 ? "wood has" : "woods have")} no price; set it on the Wood Types page.");
        }

        return notes;
    }
}
