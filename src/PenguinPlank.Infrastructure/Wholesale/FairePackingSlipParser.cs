using System.Globalization;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>A line transcribed from a Faire packing slip, before product matching.</summary>
public sealed record FaireSlipLine(string? Sku, string Description, int Quantity, decimal UnitPrice);

/// <summary>The order information present on a Faire packing slip.</summary>
/// <param name="OrderNumber">The Faire order number.</param>
/// <param name="OrderDate">The order date.</param>
/// <param name="ShipDate">The ship-by date.</param>
/// <param name="Lines">The item lines.</param>
/// <param name="RetailerName">The retailer (store) the slip ships to, when the slip names one.</param>
public sealed record FaireSlip(string OrderNumber, DateOnly OrderDate, DateOnly ShipDate, IReadOnlyList<FaireSlipLine> Lines, string? RetailerName = null);

/// <summary>Extracts the order table from a text-based Faire packing slip.</summary>
public static partial class FairePackingSlipParser
{
    /// <summary>Parses a PDF; unsupported or incomplete layouts are rejected rather than partially imported.</summary>
    public static FaireSlip Parse(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length is 0 or > 5_000_000)
        {
            throw new InvalidDataException("The packing slip must be a PDF no larger than 5 MB.");
        }

        using PdfDocument document = PdfDocument.Open(bytes);
        if (document.NumberOfPages is < 1 or > 10)
        {
            throw new InvalidDataException("The packing slip has an unsupported number of pages.");
        }

        List<Page> pages = [.. document.GetPages()];
        string text = string.Join('\n', pages.Select(page => ContentOrderTextExtractor.GetText(page)));
        Match identity = IdentityPattern().Match(text);
        if (!text.Contains("PACKING SLIP", StringComparison.OrdinalIgnoreCase) || !identity.Success
            || !DateOnly.TryParseExact(identity.Groups["orderDate"].Value.Trim(), "MMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly orderDate)
            || !DateOnly.TryParseExact(identity.Groups["shipDate"].Value.Trim(), "MMM d, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly shipDate))
        {
            throw new InvalidDataException("The Faire order number or dates could not be read.");
        }

        var tables = pages.Select(FindTable).Where(table => table is not null).ToList();
        if (tables.Count != 1)
        {
            throw new InvalidDataException("Expected one complete Faire item table in the packing slip.");
        }

        // The list holds only found tables, and exactly one was required above.
        return new FaireSlip(identity.Groups["number"].Value, orderDate, shipDate, ParseTable(tables[0]!), ReadRetailer(text));
    }

    // The retailer is the first line under the slip's "Ship To" (or "Retailer") heading. A slip without one, or with a value
    // that is another heading, has no retailer name; the owner can enter it on the order.
    private static string? ReadRetailer(string text)
    {
        Match match = RetailerPattern().Match(text);
        if (!match.Success)
        {
            return null;
        }

        string name = match.Groups["name"].Value.Trim();
        string[] headings = ["Order #", "Order Date", "Ship Date", "SKU", "PACKING SLIP"];
        return name.Length is 0 or > 200 || headings.Any(heading => name.StartsWith(heading, StringComparison.OrdinalIgnoreCase)) ? null : name;
    }

    private static Table? FindTable(Page page)
    {
        List<Word> words = [.. page.GetWords()];
        Word? header = words.FirstOrDefault(word => word.Text == "SKU");
        if (header is null)
        {
            return null;
        }

        double y = header.BoundingBox.Bottom;
        Word? item = AtHeader(words, y, "Item");
        Word? qty = AtHeader(words, y, "Qty.");
        Word? price = AtHeader(words, y, "WSP");
        Word? subtotal = AtHeader(words, y, "Subtotal");
        Word? total = words.FirstOrDefault(word => word.Text == "Subtotals" && word.BoundingBox.Bottom < y);
        if (item is null || qty is null || price is null || subtotal is null || total is null
            || !(header.BoundingBox.Left < item.BoundingBox.Left && item.BoundingBox.Left < qty.BoundingBox.Left
                && qty.BoundingBox.Left < price.BoundingBox.Left && price.BoundingBox.Left < subtotal.BoundingBox.Left))
        {
            throw new InvalidDataException("The Faire item table has an unsupported layout.");
        }

        return new Table(words, y, total.BoundingBox.Bottom, header.BoundingBox.Left, item.BoundingBox.Left,
            qty.BoundingBox.Left, price.BoundingBox.Left, subtotal.BoundingBox.Left);
    }

    private static Word? AtHeader(IEnumerable<Word> words, double y, string text) =>
        words.FirstOrDefault(word => word.Text == text && Math.Abs(word.BoundingBox.Bottom - y) < 3);

    private static List<FaireSlipLine> ParseTable(Table table)
    {
        List<Word> quantities = [.. table.Words.Where(word =>
            word.BoundingBox.Bottom < table.HeaderY - 3 && word.BoundingBox.Bottom > table.TotalY + 3
            && word.BoundingBox.Left >= table.QuantityX && word.BoundingBox.Left < table.PriceX)
            .OrderByDescending(word => word.BoundingBox.Bottom)];
        if (quantities.Count is 0 or > 500)
        {
            throw new InvalidDataException("The Faire item quantities could not be read.");
        }

        var result = new List<FaireSlipLine>(quantities.Count);
        for (int i = 0; i < quantities.Count; i++)
        {
            Word quantityWord = quantities[i];
            double y = quantityWord.BoundingBox.Bottom;
            double lower = i + 1 < quantities.Count ? quantities[i + 1].BoundingBox.Bottom + 3 : table.TotalY + 3;
            List<Word> row = [.. table.Words.Where(word => word.BoundingBox.Bottom <= y + 3 && word.BoundingBox.Bottom > lower)];
            string description = Join(row.Where(word => word.BoundingBox.Left >= table.ItemX && word.BoundingBox.Left < table.QuantityX));
            string sku = Join(row.Where(word => word.BoundingBox.Left >= table.SkuX && word.BoundingBox.Left < table.ItemX));
            Word? unitPrice = row.FirstOrDefault(word => Math.Abs(word.BoundingBox.Bottom - y) < 3
                && word.BoundingBox.Left >= table.PriceX && word.BoundingBox.Left < table.SubtotalX && word.Text.StartsWith('$'));
            Word? subtotal = row.FirstOrDefault(word => Math.Abs(word.BoundingBox.Bottom - y) < 3
                && word.BoundingBox.Left >= table.SubtotalX && word.Text.StartsWith('$'));
            if (!int.TryParse(quantityWord.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int quantity) || quantity is <= 0 or > 1_000_000
                || string.IsNullOrWhiteSpace(description) || description.Length > 500 || sku.Length > 200
                || unitPrice is null || subtotal is null || !TryMoney(unitPrice.Text, out decimal price)
                || !TryMoney(subtotal.Text, out decimal lineTotal) || price * quantity != lineTotal)
            {
                throw new InvalidDataException("A Faire item line could not be read completely.");
            }

            result.Add(new FaireSlipLine(sku.Length == 0 ? null : sku, description, quantity, price));
        }

        Word? totalQuantity = table.Words.FirstOrDefault(word => Math.Abs(word.BoundingBox.Bottom - table.TotalY) < 3
            && word.BoundingBox.Left >= table.QuantityX && word.BoundingBox.Left < table.PriceX);
        if (totalQuantity is null || !int.TryParse(totalQuantity.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int total)
            || result.Sum(line => (long)line.Quantity) != total)
        {
            throw new InvalidDataException("The Faire item quantities do not match the slip total.");
        }

        return result;
    }

    private static string Join(IEnumerable<Word> words) =>
        string.Join(' ', words.OrderByDescending(word => word.BoundingBox.Bottom).ThenBy(word => word.BoundingBox.Left).Select(word => word.Text));

    private static bool TryMoney(string text, out decimal value) =>
        decimal.TryParse(text.AsSpan(1), NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value)
        && value is >= 0 and <= 1_000_000_000;

    [GeneratedRegex(@"Order #\s*(?<number>[A-Za-z0-9-]{1,100})\s+Order Date\s*(?<orderDate>[^\r\n]+)\s+Ship Date\s*(?<shipDate>[^\r\n]+)", RegexOptions.CultureInvariant)]
    private static partial Regex IdentityPattern();

    [GeneratedRegex(@"(?:^|\n)\s*(?:Ship\s+To|Retailer)\s*:?[ \t]*(?:\r?\n)?[ \t]*(?<name>[^\r\n]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RetailerPattern();

    private sealed record Table(List<Word> Words, double HeaderY, double TotalY, double SkuX, double ItemX, double QuantityX, double PriceX, double SubtotalX);
}
