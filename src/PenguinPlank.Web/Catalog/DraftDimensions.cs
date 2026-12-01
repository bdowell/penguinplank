using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>Dimension rules shared by the create drafts.</summary>
internal static class DraftDimensions
{
    /// <summary>Adds a problem for each dimension rule the values break.</summary>
    /// <param name="length">The length.</param>
    /// <param name="width">The width.</param>
    /// <param name="thickness">The thickness.</param>
    /// <param name="diameter">The diameter.</param>
    /// <param name="unit">The entered unit.</param>
    /// <param name="problems">The list receiving the problems.</param>
    internal static void Validate(
        decimal? length,
        decimal? width,
        decimal? thickness,
        decimal? diameter,
        string? unit,
        List<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        decimal?[] values = [length, width, thickness, diameter];
        if (values.Any(value => value is not null) && string.IsNullOrWhiteSpace(unit))
        {
            problems.Add("Choose a unit for the dimensions.");
        }

        if (values.Any(value => value is <= 0))
        {
            problems.Add("Dimensions must be greater than zero.");
        }
    }

    /// <summary>Builds the dimensions contract, or <see langword="null"/> when no value was entered.</summary>
    /// <param name="length">The length.</param>
    /// <param name="width">The width.</param>
    /// <param name="thickness">The thickness.</param>
    /// <param name="diameter">The diameter.</param>
    /// <param name="unit">The entered unit.</param>
    /// <returns>The contract, or <see langword="null"/>.</returns>
    internal static DimensionsContract? ToContract(
        decimal? length,
        decimal? width,
        decimal? thickness,
        decimal? diameter,
        string? unit)
    {
        if (length is null && width is null && thickness is null && diameter is null)
        {
            return null;
        }

        return new DimensionsContract
        {
            Length = length,
            Width = width,
            Thickness = thickness,
            Diameter = diameter,
            Unit = DraftText.OrNull(unit),
        };
    }
}
