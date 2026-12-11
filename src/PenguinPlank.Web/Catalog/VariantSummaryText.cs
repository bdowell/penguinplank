using System.Globalization;
using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>Builds the variant count and retail price text of one product (requirements 3.1 to 3.3).</summary>
public static class VariantSummaryText
{
    /// <summary>The text when a product has no counted variants.</summary>
    public const string NoVariantsText = "No variants";

    /// <summary>The price text when no counted variant has a retail price.</summary>
    public const string NoPriceText = "No price";

    /// <summary>The currency shown with a symbol instead of its code.</summary>
    public const string UsDollarCode = "USD";

    private const string Separator = " · ";
    private const string RangeDash = "–";
    private const string CurrencySeparator = ", ";
    private const int PriceDecimals = 2;

    /// <summary>Returns the summary for the counted variants of one product.</summary>
    /// <param name="variants">The variants to count; the caller has already excluded archived ones when needed.</param>
    /// <returns>
    /// "No variants" when empty; otherwise "1 variant" or "N variants", " · ", then the price text: "No price" when
    /// none is priced, one price when all priced variants agree, or "low–high". Unpriced variants are ignored for
    /// the prices. Prices in different currencies are shown per currency, ordered by code and joined by ", ".
    /// </returns>
    public static string For(IReadOnlyList<VariantResponse> variants)
    {
        ArgumentNullException.ThrowIfNull(variants);

        if (variants.Count == 0)
        {
            return NoVariantsText;
        }

        string count = variants.Count == 1
            ? "1 variant"
            : string.Create(CultureInfo.InvariantCulture, $"{variants.Count} variants");
        return count + Separator + PriceText(variants);
    }

    /// <summary>Formats one amount: "$45" or "$45.50" for US dollars, "45 CAD" or "45.50 CAD" otherwise.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="currency">The ISO 4217 currency code.</param>
    /// <returns>The amount without decimals when whole after rounding to cents, otherwise with two decimals.</returns>
    public static string FormatMoney(decimal amount, string currency)
    {
        ArgumentNullException.ThrowIfNull(currency);

        decimal rounded = decimal.Round(amount, PriceDecimals, MidpointRounding.AwayFromZero);
        string number = rounded == decimal.Truncate(rounded)
            ? rounded.ToString("#,0", CultureInfo.InvariantCulture)
            : rounded.ToString("#,0.00", CultureInfo.InvariantCulture);
        string code = NormalizeCurrency(currency);
        if (code == UsDollarCode)
        {
            return "$" + number;
        }

        return code.Length == 0 ? number : number + " " + code;
    }

    private static string PriceText(IReadOnlyList<VariantResponse> variants)
    {
        List<string> ranges = variants
            .Where(variant => variant.RetailPrice.HasValue)
            .GroupBy(
                variant => NormalizeCurrency(variant.Currency),
                variant => variant.RetailPrice.GetValueOrDefault(),
                StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => RangeText(group.ToList(), group.Key))
            .ToList();

        return ranges.Count == 0 ? NoPriceText : string.Join(CurrencySeparator, ranges);
    }

    private static string RangeText(List<decimal> prices, string currency)
    {
        decimal low = prices.Min();
        decimal high = prices.Max();
        string lowText = FormatMoney(low, currency);
        string highText = FormatMoney(high, currency);
        return lowText == highText ? lowText : lowText + RangeDash + highText;
    }

    private static string NormalizeCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? string.Empty : currency.Trim().ToUpperInvariant();
}
