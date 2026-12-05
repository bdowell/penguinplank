namespace PenguinPlank.Web.Costing;

/// <summary>
/// Previews the board feet of a recipe part while it is being edited. The server remains authoritative: this uses the
/// same finished-volume formula as the order estimate (length x thickness x strip width x count x pieces / 144, plus waste).
/// </summary>
public static class LumberBoardFeet
{
    private const decimal CubicInchesPerBoardFoot = 144m;

    /// <summary>Calculates the board feet of one wood group of a part, including waste, for all pieces of the part.</summary>
    /// <param name="lengthInches">The finished length in inches.</param>
    /// <param name="thicknessInches">The finished thickness in inches.</param>
    /// <param name="pieces">The number of identical pieces of the part in one finished product.</param>
    /// <param name="wastePercent">The waste allowance as a percentage of finished volume.</param>
    /// <param name="count">The number of strips in the group.</param>
    /// <param name="widthInches">The finished width of each strip in inches.</param>
    /// <returns>The board feet, or null when a value needed for the calculation is missing or not positive.</returns>
    public static decimal? ForStrip(
        decimal? lengthInches, decimal? thicknessInches, int pieces, decimal wastePercent, int count, decimal? widthInches) =>
        ForPart(lengthInches, thicknessInches, pieces, wastePercent, [(count, widthInches)]);

    /// <summary>Calculates the board feet of one part for one finished product, including its waste allowance.</summary>
    /// <param name="lengthInches">The finished length in inches.</param>
    /// <param name="thicknessInches">The finished thickness in inches.</param>
    /// <param name="pieces">The number of identical pieces of the part in one finished product.</param>
    /// <param name="wastePercent">The waste allowance as a percentage of finished volume.</param>
    /// <param name="strips">The strip groups as a count and a finished width in inches.</param>
    /// <returns>The board feet, or null when a value needed for the calculation is missing or not positive.</returns>
    public static decimal? ForPart(
        decimal? lengthInches,
        decimal? thicknessInches,
        int pieces,
        decimal wastePercent,
        IEnumerable<(int Count, decimal? WidthInches)> strips)
    {
        ArgumentNullException.ThrowIfNull(strips);
        if (lengthInches is not > 0 || thicknessInches is not > 0 || pieces <= 0 || wastePercent < 0)
        {
            return null;
        }

        decimal stripWidth = 0;
        foreach ((int count, decimal? width) in strips)
        {
            if (count <= 0 || width is not > 0)
            {
                return null;
            }

            stripWidth += count * width.Value;
        }

        if (stripWidth == 0)
        {
            return null;
        }

        try
        {
            return lengthInches.Value * thicknessInches.Value * stripWidth * pieces / CubicInchesPerBoardFoot
                * (1m + (wastePercent / 100m));
        }
        catch (OverflowException)
        {
            return null;
        }
    }
}
