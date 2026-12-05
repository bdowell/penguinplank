using PenguinPlank.Contracts.Costing;

namespace PenguinPlank.Web.Costing;

/// <summary>Helpers for offering wood types in a recipe and filling in their default prices.</summary>
public static class WoodOptions
{
    /// <summary>Whether two wood type names are the same wood (names are not case sensitive).</summary>
    /// <param name="left">The first name.</param>
    /// <param name="right">The second name.</param>
    public static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>The wood types to offer: every active one, plus the one the group already uses even if it is archived.</summary>
    /// <param name="woods">All wood types.</param>
    /// <param name="current">The wood type the group has now.</param>
    public static IEnumerable<WoodTypeResponse> Choosable(IEnumerable<WoodTypeResponse> woods, string current) =>
        woods.Where(wood => wood.IsActive || IsSame(wood.Name, current));

    /// <summary>Whether the group uses a wood name that is not in the wood type list.</summary>
    /// <param name="woods">All wood types.</param>
    /// <param name="wood">The wood type the group has now.</param>
    public static bool IsUnlisted(IEnumerable<WoodTypeResponse> woods, string wood) =>
        wood.Length > 0 && !woods.Any(candidate => IsSame(candidate.Name, wood));

    /// <summary>The text of a wood type option: its name, whether it is archived, and its default price.</summary>
    /// <param name="wood">The wood type.</param>
    public static string Label(WoodTypeResponse wood)
    {
        ArgumentNullException.ThrowIfNull(wood);
        string name = wood.IsActive ? wood.Name : $"{wood.Name} (archived)";
        return wood.PricePerBoardFoot is decimal price ? $"{name} - {price:#,##0.00####} USD per board foot" : name;
    }

    /// <summary>
    /// Fills in a group's price from the wood type list when the wood is chosen. A wood type with no default price leaves
    /// the group's price as it is, and the price stays editable for this recipe.
    /// </summary>
    /// <param name="woods">All wood types.</param>
    /// <param name="strip">The group whose wood was just chosen.</param>
    public static void ApplyDefaultPrice(IEnumerable<WoodTypeResponse> woods, StripEdit strip)
    {
        ArgumentNullException.ThrowIfNull(woods);
        ArgumentNullException.ThrowIfNull(strip);
        WoodTypeResponse? wood = woods.FirstOrDefault(candidate => IsSame(candidate.Name, strip.Wood));
        if (wood?.PricePerBoardFoot is decimal price)
        {
            strip.PricePerBoardFoot = DecimalText.Trim(price);
        }
    }
}
