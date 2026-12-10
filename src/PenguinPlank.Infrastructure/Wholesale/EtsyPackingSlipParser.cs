using System.Globalization;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>A line transcribed from an Etsy packing slip: the listing title with its variations, before product matching.</summary>
/// <param name="Description">The listing title, followed by its variations in parentheses, for example "Phone Stand (Wood Type: Walnut)".</param>
/// <param name="Quantity">The units ordered.</param>
/// <param name="UnitPrice">The listed unit price, before shop discounts.</param>
public sealed record EtsySlipLine(string Description, int Quantity, decimal UnitPrice);

/// <summary>The order information present on an Etsy packing slip.</summary>
/// <param name="OrderNumber">The Etsy order number without the leading '#'.</param>
/// <param name="OrderDate">The order date.</param>
/// <param name="ShipDate">The "Scheduled to ship by" date.</param>
/// <param name="Lines">The items.</param>
public sealed record EtsySlip(string OrderNumber, DateOnly OrderDate, DateOnly ShipDate, IReadOnlyList<EtsySlipLine> Lines);

/// <summary>
/// Extracts the order and its items from a text-based Etsy packing slip. Each item is its bold listing title, the lighter
/// variation lines under it, and a "quantity x $price" on the title's first line. Buyer, address and payment details are
/// not read. A slip that does not add up is rejected rather than partly imported.
/// </summary>
public static partial class EtsyPackingSlipParser
{
    private const double Tolerance = 2.5;
    private const string DateFormat = "MMM d, yyyy";

    /// <summary>Checks whether a PDF's text looks like an Etsy packing slip.</summary>
    /// <param name="text">The slip's text in reading order.</param>
    /// <returns>Whether it is an Etsy slip.</returns>
    public static bool IsEtsySlip(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Contains("etsy.com", StringComparison.OrdinalIgnoreCase)
            && text.Contains("Scheduled to ship by", StringComparison.Ordinal);
    }

    /// <summary>Parses an Etsy packing slip.</summary>
    /// <param name="document">The open PDF.</param>
    /// <returns>The slip.</returns>
    /// <exception cref="InvalidDataException">The slip is incomplete, inconsistent or in an unsupported layout.</exception>
    public static EtsySlip Parse(PdfDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.NumberOfPages is < 1 or > 10)
        {
            throw new InvalidDataException("The packing slip has an unsupported number of pages.");
        }

        List<Page> pages = [.. document.GetPages()];
        string text = string.Join('\n', pages.Select(page => ContentOrderTextExtractor.GetText(page)));
        MatchCollection numbers = OrderNumberPattern().Matches(text);
        Match orderDate = OrderDatePattern().Match(text);
        Match shipDate = ShipDatePattern().Match(text);
        if (numbers.Count != 1 || !TryDate(orderDate, out DateOnly ordered) || !TryDate(shipDate, out DateOnly shipBy))
        {
            throw new InvalidDataException(numbers.Count > 1
                ? "The PDF holds more than one Etsy order. Import one packing slip at a time."
                : "The Etsy order number or dates could not be read.");
        }

        // Pages without a section are filtered out before Item2! is read.
        List<(Page Page, Section Section)> sections = [.. pages.Select(page => (page, FindSection(page))).Where(item => item.Item2 is not null).Select(item => (item.page, item.Item2!))];
        if (sections.Count != 1)
        {
            throw new InvalidDataException("Expected the Etsy items and their item total on one page.");
        }

        (Page itemPage, Section section) = sections[0];
        List<EtsySlipLine> lines = ParseItems(itemPage, section);
        if (lines.Sum(line => line.UnitPrice * line.Quantity) != section.ItemTotal)
        {
            throw new InvalidDataException("The Etsy item prices do not add up to the item total.");
        }

        return new EtsySlip(numbers[0].Groups["number"].Value, ordered, shipBy, lines);
    }

    // The item area: below the "N item(s)" heading, above the "Item total" line, and from the heading's left edge rightwards.
    private static Section? FindSection(Page page)
    {
        List<Word> all = [.. page.GetWords()];
        Word? count = null;
        foreach (Row row in Rows(all))
        {
            int index = row.Words.FindIndex(word => word.Text is "item" or "items");
            if (index > 0 && IsCount(row.Words[index - 1].Text))
            {
                count = row.Words[index - 1];
                break;
            }
        }

        if (count is null)
        {
            return null;
        }

        // Only the item column is read, so the address column beside it never joins an item line.
        double left = count.BoundingBox.Left - Tolerance;
        double headingY = count.BoundingBox.Bottom;
        Row? total = Rows(all.Where(word => word.BoundingBox.Left >= left && word.BoundingBox.Bottom < headingY - Tolerance))
            .FirstOrDefault(row => Text(row.Words).StartsWith("Item total", StringComparison.Ordinal));
        if (total is null)
        {
            return null;
        }

        if (!TryMoney(total.Words[^1].Text, out decimal itemTotal))
        {
            throw new InvalidDataException("The Etsy item total could not be read.");
        }

        return new Section(headingY, total.Y, left, itemTotal);
    }

    private static List<EtsySlipLine> ParseItems(Page page, Section section)
    {
        List<Word> words = [.. page.GetWords().Where(word =>
            word.BoundingBox.Left >= section.Left
            && word.BoundingBox.Bottom < section.HeadingY - Tolerance
            && word.BoundingBox.Bottom > section.TotalY + Tolerance)];
        List<Row> rows = Rows(words);

        // Each item's first line ends with "<quantity> x $<price>".
        List<(int Row, int Quantity, decimal Price, Word[] Tokens)> starts = [];
        for (int i = 0; i < rows.Count; i++)
        {
            List<Word> row = rows[i].Words;
            int x = row.FindLastIndex(word => word.Text == "x");
            if (x > 0 && x < row.Count - 1 && x == row.Count - 2
                && int.TryParse(row[x - 1].Text, NumberStyles.None, CultureInfo.InvariantCulture, out int quantity)
                && TryMoney(row[x + 1].Text, out decimal price))
            {
                if (quantity is <= 0 or > 1_000_000)
                {
                    throw new InvalidDataException("An Etsy item quantity could not be read.");
                }

                starts.Add((i, quantity, price, [row[x - 1], row[x], row[x + 1]]));
            }
        }

        if (starts.Count is 0 or > 500)
        {
            throw new InvalidDataException("The Etsy items could not be read.");
        }

        if (starts[0].Row != 0)
        {
            throw new InvalidDataException("The Etsy item list has an unsupported layout.");
        }

        var lines = new List<EtsySlipLine>(starts.Count);
        for (int s = 0; s < starts.Count; s++)
        {
            int end = s + 1 < starts.Count ? starts[s + 1].Row : rows.Count;
            List<List<Word>> itemRows =
            [
                .. rows.Skip(starts[s].Row).Take(end - starts[s].Row)
                    .Select(row => row.Words.Where(word => !starts[s].Tokens.Contains(word)).ToList())
                    .Where(row => row.Count > 0),
            ];
            if (itemRows.Count == 0)
            {
                throw new InvalidDataException("An Etsy item has no listing title.");
            }

            // The title is set in the first line's font; variation lines under it use a lighter one.
            string titleFont = itemRows[0][0].FontName ?? string.Empty;
            string title = string.Join(' ', itemRows.TakeWhile(row => IsFont(row, titleFont)).Select(Text));
            string[] variations = [.. itemRows.SkipWhile(row => IsFont(row, titleFont)).Select(Text)];
            string description = variations.Length == 0 ? title : $"{title} ({string.Join("; ", variations)})";
            if (string.IsNullOrWhiteSpace(title) || description.Length > 500)
            {
                throw new InvalidDataException("An Etsy item description could not be read.");
            }

            lines.Add(new EtsySlipLine(description, starts[s].Quantity, starts[s].Price));
        }

        return lines;
    }

    private static bool IsFont(List<Word> row, string font) => row.All(word => string.Equals(word.FontName, font, StringComparison.Ordinal));

    // Groups words into lines by baseline, top to bottom, each left to right.
    private static List<Row> Rows(IEnumerable<Word> words)
    {
        var rows = new List<Row>();
        foreach (Word word in words.OrderByDescending(word => word.BoundingBox.Bottom).ThenBy(word => word.BoundingBox.Left))
        {
            Row? row = rows.LastOrDefault();
            if (row is not null && Math.Abs(row.Y - word.BoundingBox.Bottom) <= Tolerance)
            {
                row.Words.Add(word);
            }
            else
            {
                rows.Add(new Row(word.BoundingBox.Bottom, [word]));
            }
        }

        foreach (Row row in rows)
        {
            row.Words.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left));
        }

        return rows;
    }

    private static string Text(IEnumerable<Word> words) => string.Join(' ', words.Select(word => word.Text));

    private static bool IsCount(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count > 0;

    private static bool TryDate(Match match, out DateOnly date)
    {
        date = default;
        return match.Success && DateOnly.TryParseExact(match.Groups["date"].Value.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool TryMoney(string text, out decimal value)
    {
        value = 0;
        return text.StartsWith('$')
            && decimal.TryParse(text.AsSpan(1), NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value)
            && value is >= 0 and <= 1_000_000_000;
    }

    [GeneratedRegex(@"(?m)^\s*Order\s*\r?\n\s*#(?<number>\d{4,20})\s*$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OrderNumberPattern();

    [GeneratedRegex(@"Order date\s*\r?\n\s*(?<date>[A-Z][a-z]{2} \d{1,2}, \d{4})", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OrderDatePattern();

    [GeneratedRegex(@"Scheduled to ship by\s*\r?\n\s*(?<date>[A-Z][a-z]{2} \d{1,2}, \d{4})", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ShipDatePattern();

    private sealed record Row(double Y, List<Word> Words);

    private sealed record Section(double HeadingY, double TotalY, double Left, decimal ItemTotal);
}
