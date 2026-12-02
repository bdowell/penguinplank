namespace PenguinPlank.Domain.Sales;

/// <summary>Converts a <see cref="ReturnDisposition"/> to and from the label stored and exchanged with clients.</summary>
/// <remarks>
/// Only the three member names are accepted (requirement 10.1). A number or any other text is refused, so the stored
/// value always satisfies the database check constraint on <c>SaleReturnLines.RestockDisposition</c>.
/// </remarks>
public static class ReturnDispositionNames
{
    /// <summary>Gets the label stored for a return disposition.</summary>
    /// <param name="disposition">The disposition.</param>
    /// <returns>The member name: <c>Restock</c>, <c>Quarantine</c>, or <c>Scrap</c>.</returns>
    public static string ToStored(ReturnDisposition disposition) => disposition.ToString();

    /// <summary>Parses a disposition name, ignoring case and surrounding whitespace.</summary>
    /// <param name="value">The requested disposition name.</param>
    /// <param name="disposition">The parsed disposition when the name is one of the three defined names.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> names a defined disposition.</returns>
    public static bool TryParse(string? value, out ReturnDisposition disposition)
    {
        disposition = ReturnDisposition.Restock;
        string? name = value?.Trim();
        foreach (ReturnDisposition candidate in Enum.GetValues<ReturnDisposition>())
        {
            if (string.Equals(name, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                disposition = candidate;
                return true;
            }
        }

        return false;
    }
}
