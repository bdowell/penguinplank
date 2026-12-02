using System.Globalization;

namespace PenguinPlank.Web.Operations;

/// <summary>The outcome of reading sublot quantities.</summary>
/// <param name="Quantities">The quantities when valid; otherwise empty.</param>
/// <param name="Error">The problem to show the user, or <see langword="null"/> when valid.</param>
public sealed record SplitParseResult(IReadOnlyList<int> Quantities, string? Error)
{
    /// <summary>Gets a value indicating whether the quantities are valid.</summary>
    public bool IsValid => Error is null;
}

/// <summary>Reads and checks the sublot quantities a user types for a split. The server remains the authority.</summary>
public static class SplitQuantityParser
{
    /// <summary>Parses quantities separated by commas, semicolons, or spaces.</summary>
    /// <param name="text">The typed text.</param>
    /// <param name="parentQuantity">The quantity of the line being split.</param>
    /// <returns>The quantities or the problem.</returns>
    public static SplitParseResult Parse(string? text, int parentQuantity)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Invalid("Enter the sublot quantities, separated by commas.");
        }

        string[] parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var quantities = new List<int>(parts.Length);
        foreach (string part in parts)
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int quantity) || quantity <= 0)
            {
                return Invalid("Each sublot quantity must be a positive whole number.");
            }

            quantities.Add(quantity);
        }

        long total = quantities.Sum(static quantity => (long)quantity);
        return total == parentQuantity
            ? new SplitParseResult(quantities, Error: null)
            : Invalid(string.Create(CultureInfo.InvariantCulture, $"The sublot quantities add up to {total}, but the line has {parentQuantity}."));
    }

    private static SplitParseResult Invalid(string error) => new([], error);
}
