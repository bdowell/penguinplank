using System.Globalization;

namespace PenguinPlank.Web.Costing;

/// <summary>Formats numbers for display without trailing zeros. Values themselves are never rounded.</summary>
public static class DecimalText
{
    private const string TrimmedFormat = "0.############################";

    /// <summary>Removes trailing zeros from a decimal (9.7500 becomes 9.75) without changing its value.</summary>
    /// <param name="value">The value to normalize.</param>
    public static decimal Trim(decimal value) => value / 1.0000000000000000000000000000m;

    /// <summary>Formats a number without trailing zeros in the current culture.</summary>
    /// <param name="value">The value to show.</param>
    public static string Format(decimal value) => value.ToString(TrimmedFormat, CultureInfo.CurrentCulture);

    /// <summary>Formats a number without trailing zeros, or a dash when the value is missing.</summary>
    /// <param name="value">The value to show.</param>
    public static string Format(decimal? value) => value is decimal number ? Format(number) : "\u2014";

    /// <summary>Formats a width in inches for a message, with at least two decimal places (9.00, 9.75, 9.1234).</summary>
    /// <param name="value">The width in inches.</param>
    public static string FormatInches(decimal value) => value.ToString("0.00##", CultureInfo.CurrentCulture);
}
