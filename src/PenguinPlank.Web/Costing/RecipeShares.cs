namespace PenguinPlank.Web.Costing;

/// <summary>Calculates how much of a recipe's board feet one part accounts for, for display next to the part.</summary>
public static class RecipeShares
{
    private const decimal MinimumPercent = 0m;
    private const decimal MaximumPercent = 100m;

    /// <summary>Calculates a part's share of the recipe's total board feet as a whole percentage.</summary>
    /// <param name="partBoardFeet">The part's board feet, or null when unknown.</param>
    /// <param name="totalBoardFeet">The recipe's total board feet, or null when unknown.</param>
    /// <returns>
    /// The share rounded half away from zero and clamped to 0..100, or null when either value is unknown or the total
    /// is zero or below.
    /// </returns>
    public static int? ForPart(decimal? partBoardFeet, decimal? totalBoardFeet)
    {
        if (partBoardFeet is not decimal part || totalBoardFeet is not decimal total || total <= 0m)
        {
            return null;
        }

        decimal percent = Math.Round(part / total * 100m, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(percent, MinimumPercent, MaximumPercent);
    }
}
