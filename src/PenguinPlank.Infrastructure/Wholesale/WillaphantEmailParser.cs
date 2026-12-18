using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;
using Microsoft.Extensions.Logging;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>
/// Parses HTML-formatted Willaphant order notification emails using AngleSharp.
/// </summary>
/// <remarks>
/// Requirements 2.1-2.7: Parse HTML email body, extract order number, dates, retailer,
/// and line items. Support multiple date formats (M/d/yyyy, MM/dd/yyyy, yyyy-MM-dd)
/// with fallback logic for ship dates.
/// </remarks>
public sealed partial class WillaphantEmailParser : IWillaphantEmailParser
{
    private readonly ILogger<WillaphantEmailParser> _logger;

    // Supported date formats: M/d/yyyy, MM/dd/yyyy, yyyy-MM-dd (Requirements 2.3, 2.6)
    private static readonly string[] s_dateFormats =
    [
        "M/d/yyyy",
        "MM/dd/yyyy",
        "M/dd/yyyy",
        "MM/d/yyyy",
        "yyyy-MM-dd",
        "M-d-yyyy",
        "MM-dd-yyyy",
        "MMM d, yyyy",
        "MMMM d, yyyy"
    ];

    [GeneratedRegex(@"WP-\d+", RegexOptions.IgnoreCase)]
    private static partial Regex OrderNumberPattern();

    public WillaphantEmailParser(ILogger<WillaphantEmailParser> logger)
    {
        _logger = logger;
    }

    public async Task<Result<ParsedWillaphantOrder>> ParseEmailAsync(
        string emailBody,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(emailBody))
        {
            return Result.Failure<ParsedWillaphantOrder>(ErrorCode.Validation, "Email body is empty");
        }

        try
        {
            IConfiguration config = Configuration.Default;
            IBrowsingContext context = BrowsingContext.New(config);
            IDocument document = await context.OpenAsync(req => req.Content(emailBody), cancellationToken);

            // Extract order number (Requirement 2.2)
            Result<string> orderNumberResult = ExtractOrderNumber(document);
            if (orderNumberResult.IsFailure)
            {
                return Result.Failure<ParsedWillaphantOrder>(orderNumberResult.Error);
            }

            // Extract dates (Requirements 2.3, 2.6)
            DateOnly? orderDate = ExtractDate(document, "Order Date:");
            Result<DateOnly> shipDateResult = ExtractRequiredDate(document, "Ship By:");

            // Requirement 2.6: Ship date fallback logic
            if (shipDateResult.IsFailure)
            {
                // Fallback: use order date + 7 days if available
                if (orderDate.HasValue)
                {
                    shipDateResult = Result.Success(orderDate.Value.AddDays(7));
                    LogShipDateFallback(orderDate.Value.AddDays(7));
                }
                else
                {
                    return Result.Failure<ParsedWillaphantOrder>(
                        ErrorCode.Validation,
                        "Ship date not found");
                }
            }

            // Extract retailer name (Requirement 2.3)
            string? retailerName = ExtractRetailer(document);

            // Extract line items (Requirements 2.4, 2.6-2.7)
            Result<IReadOnlyList<ParsedWillaphantLineItem>> lineItemsResult = ExtractLineItems(document);
            if (lineItemsResult.IsFailure)
            {
                return Result.Failure<ParsedWillaphantOrder>(lineItemsResult.Error);
            }

            // Requirement 2.5: At least one line item is required
            if (lineItemsResult.Value.Count == 0)
            {
                return Result.Failure<ParsedWillaphantOrder>(ErrorCode.Validation, "No line items found");
            }

            ParsedWillaphantOrder order = new(
                OrderNumber: orderNumberResult.Value,
                OrderDate: orderDate,
                ShipDate: shipDateResult.Value,
                RetailerName: retailerName,
                LineItems: lineItemsResult.Value
            );

            return Result.Success(order);
        }
        catch (Exception ex)
        {
            LogEmailParsingFailed(ex);
            return Result.Failure<ParsedWillaphantOrder>(
                ErrorCode.Validation,
                "Email parsing failed: " + ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ship date not found, using order date + 7 days fallback: {ShipDate}")]
    partial void LogShipDateFallback(DateOnly shipDate);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to parse Willaphant email")]
    partial void LogEmailParsingFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to parse date: {DateText}")]
    partial void LogFailedToParseDate(string dateText);

    private static Result<string> ExtractOrderNumber(IDocument document)
    {
        // Priority 1: Look for "Order Number:" label in table
        IElement? labelCell = document.QuerySelectorAll("td")
            .FirstOrDefault(td => td.TextContent.Contains("Order Number:", StringComparison.OrdinalIgnoreCase));

        if (labelCell is not null)
        {
            IElement? valueCell = labelCell.NextElementSibling;
            if (valueCell is not null)
            {
                string orderNum = valueCell.TextContent.Trim();
                // Already has WP- prefix
                if (orderNum.StartsWith("WP-", StringComparison.OrdinalIgnoreCase))
                {
                    return Result.Success(orderNum.ToUpperInvariant());
                }
                // Extract digits and prepend WP-
                Match match = Regex.Match(orderNum, @"(\d+)");
                if (match.Success)
                {
                    return Result.Success("WP-" + match.Groups[1].Value);
                }
            }
        }

        // Priority 2: Look for order number in H1 with pattern "New Customer Order: #12345"
        IElement? h1 = document.QuerySelector("h1");
        if (h1 is not null)
        {
            string h1Text = h1.TextContent;
            Match match = Regex.Match(h1Text, @"WP-(\d+)", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                return Result.Success("WP-" + match.Groups[1].Value);
            }
            // Fallback: just digits
            match = Regex.Match(h1Text, @"#?(\d{4,})");
            if (match.Success)
            {
                return Result.Success("WP-" + match.Groups[1].Value);
            }
        }

        // Priority 3: Look for [Order #12345] pattern in H2
        IElement? h2 = document.QuerySelector("h2");
        if (h2 is not null)
        {
            string h2Text = h2.TextContent;
            Match match = Regex.Match(h2Text, @"\[Order\s+#(WP-)?(\d+)\]", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                return Result.Success("WP-" + match.Groups[2].Value);
            }
        }

        return Result.Failure<string>(ErrorCode.Validation, "Order number not found");
    }

    private DateOnly? ExtractDate(IDocument document, string label)
    {
        // Look for <time> element first (Willaphant actual format)
        IElement? timeElement = document.QuerySelector("time");
        if (timeElement is not null)
        {
            string? datetime = timeElement.GetAttribute("datetime");
            if (!string.IsNullOrEmpty(datetime))
            {
                // Try parsing the ISO 8601 datetime
                if (DateTimeOffset.TryParse(datetime, out DateTimeOffset parsed))
                {
                    return DateOnly.FromDateTime(parsed.DateTime);
                }
            }

            // Fallback to text content in time element
            string timeText = timeElement.TextContent.Trim();
            DateOnly? parsedFromText = TryParseDate(timeText);
            if (parsedFromText.HasValue)
            {
                return parsedFromText;
            }
        }

        // Original fallback: look for label in table (for other formats)
        IElement? labelCell = document.QuerySelectorAll("td")
            .FirstOrDefault(td => td.TextContent.Contains(label, StringComparison.OrdinalIgnoreCase));

        if (labelCell is null)
        {
            return null;
        }

        IElement? valueCell = labelCell.NextElementSibling;
        if (valueCell is null)
        {
            return null;
        }

        string dateText = valueCell.TextContent.Trim();
        return TryParseDate(dateText);
    }

    private static Result<DateOnly> ExtractRequiredDate(IDocument document, string label)
    {
        // Search for table cells containing the label
        IElement? labelCell = document.QuerySelectorAll("td")
            .FirstOrDefault(td => td.TextContent.Contains(label, StringComparison.OrdinalIgnoreCase));

        if (labelCell is null)
        {
            return Result.Failure<DateOnly>(ErrorCode.Validation, $"{label} not found");
        }

        IElement? valueCell = labelCell.NextElementSibling;
        if (valueCell is null)
        {
            return Result.Failure<DateOnly>(ErrorCode.Validation, $"{label} value not found");
        }

        string dateText = valueCell.TextContent.Trim();
        DateOnly? parsedDate = TryParseDateStatic(dateText);

        if (parsedDate.HasValue)
        {
            return Result.Success(parsedDate.Value);
        }

        return Result.Failure<DateOnly>(ErrorCode.Validation, $"{label} could not be parsed: {dateText}");
    }

    private static DateOnly? TryParseDateStatic(string dateText)
    {
        if (string.IsNullOrWhiteSpace(dateText))
        {
            return null;
        }

        // Requirement 2.6: Support multiple date formats
        dateText = dateText.Trim();

        foreach (string format in s_dateFormats)
        {
            if (DateOnly.TryParseExact(
                dateText,
                format,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateOnly date))
            {
                return date;
            }
        }

        // Fallback: Try standard DateOnly.TryParse
        if (DateOnly.TryParse(dateText, CultureInfo.InvariantCulture, out DateOnly fallbackResult))
        {
            return fallbackResult;
        }

        return null;
    }

    private DateOnly? TryParseDate(string dateText)
    {
        if (string.IsNullOrWhiteSpace(dateText))
        {
            return null;
        }

        // Requirement 2.6: Support multiple date formats
        dateText = dateText.Trim();

        foreach (string format in s_dateFormats)
        {
            if (DateOnly.TryParseExact(
                dateText,
                format,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateOnly date))
            {
                return date;
            }
        }

        // Fallback: Try standard DateOnly.TryParse
        if (DateOnly.TryParse(dateText, CultureInfo.InvariantCulture, out DateOnly fallbackResult))
        {
            return fallbackResult;
        }

        LogFailedToParseDate(dateText);
        return null;
    }

    private static string? ExtractRetailer(IDocument document)
    {
        IElement? retailerCell = document.QuerySelectorAll("td")
            .FirstOrDefault(td => td.TextContent.Contains("Retailer:", StringComparison.OrdinalIgnoreCase));

        if (retailerCell is null)
        {
            return null;
        }

        IElement? valueCell = retailerCell.NextElementSibling;
        if (valueCell is null)
        {
            return null;
        }

        string retailer = valueCell.TextContent.Trim();
        return string.IsNullOrWhiteSpace(retailer) ? null : retailer;
    }

    private static Result<IReadOnlyList<ParsedWillaphantLineItem>> ExtractLineItems(IDocument document)
    {
        // Find rows with class "order_item" (actual Willaphant format)
        IHtmlCollection<IElement> orderItemRows = document.QuerySelectorAll("tr.order_item");
        
        if (orderItemRows.Length > 0)
        {
            return ExtractWillaphantFormatLineItems(orderItemRows);
        }

        // Fallback: Old format with table.order-items
        IElement? table = document.QuerySelector("table.order-items");
        if (table is null)
        {
            // Fallback: find any table with thead containing "SKU" and "Product"
            table = document.QuerySelectorAll("table")
                .FirstOrDefault(t =>
                {
                    IElement? thead = t.QuerySelector("thead");
                    if (thead is null)
                    {
                        return false;
                    }

                    string headerText = thead.TextContent;
                    return headerText.Contains("SKU", StringComparison.OrdinalIgnoreCase)
                           && headerText.Contains("Product", StringComparison.OrdinalIgnoreCase);
                });
        }

        if (table is null)
        {
            return Result.Failure<IReadOnlyList<ParsedWillaphantLineItem>>(
                ErrorCode.Validation,
                "Line items table not found");
        }

        IElement? tbody = table.QuerySelector("tbody");
        if (tbody is null)
        {
            return Result.Failure<IReadOnlyList<ParsedWillaphantLineItem>>(
                ErrorCode.Validation,
                "Table body not found");
        }

        IHtmlCollection<IElement> rows = tbody.QuerySelectorAll("tr");
        return ExtractOldFormatLineItems(rows);
    }

    private static Result<IReadOnlyList<ParsedWillaphantLineItem>> ExtractWillaphantFormatLineItems(IHtmlCollection<IElement> rows)
    {
        List<ParsedWillaphantLineItem> lineItems = new();
        int position = 1;

        foreach (IElement row in rows)
        {
            // Get only direct child TDs, not nested ones
            IHtmlCollection<IElement> allCells = row.QuerySelectorAll("td");
            IElement[] cells = allCells.Where(td => td.ParentElement == row).ToArray();
            if (cells.Length < 3)
            {
                continue; // Skip malformed rows
            }

            // Extract SKU and description from first cell's H3 element
            // Format: "PP-BOARD-01 - Walnut Cutting Board 12x18" or just "Walnut Cutting Board"
            IElement? h3 = cells[0].QuerySelector("h3.wc-product-name");
            string productText = h3 is not null ? h3.TextContent.Trim() : cells[0].TextContent.Trim();

            string? sku = null;
            string description = productText;

            // Try to extract SKU from start of product name (format: "SKU - Description")
            Match skuMatch = Regex.Match(productText, @"^([A-Z0-9]+-[A-Z0-9]+(?:-[A-Z0-9]+)?)\s*-\s*(.+)$", RegexOptions.IgnoreCase);
            if (skuMatch.Success)
            {
                sku = skuMatch.Groups[1].Value.ToUpperInvariant();
                description = skuMatch.Groups[2].Value.Trim();
            }

            if (string.IsNullOrWhiteSpace(description))
            {
                description = "Unknown Product";
            }

            // Extract quantity from second cell (format: "×5")
            string quantityText = cells[1].TextContent.Trim().Replace("×", "").Replace("x", "").Trim();
            if (!int.TryParse(quantityText, out int quantity) || quantity <= 0)
            {
                return Result.Failure<IReadOnlyList<ParsedWillaphantLineItem>>(
                    ErrorCode.Validation,
                    $"Line {position}: Invalid quantity '{quantityText}'");
            }

            // Extract price from third cell (format: "$45.00" inside spans)
            string priceText = cells[2].TextContent.Trim().Replace("$", "").Replace(",", "").Trim();
            if (!decimal.TryParse(priceText, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal unitPrice))
            {
                return Result.Failure<IReadOnlyList<ParsedWillaphantLineItem>>(
                    ErrorCode.Validation,
                    $"Line {position}: Invalid price '{priceText}'");
            }

            // Normalize price to 2 decimal places (Requirement 2.6)
            unitPrice = Math.Round(unitPrice, 2, MidpointRounding.AwayFromZero);

            lineItems.Add(new ParsedWillaphantLineItem(
                Position: position,
                Sku: sku,
                Description: description,
                Quantity: quantity,
                UnitPrice: unitPrice));

            position++;
        }

        if (lineItems.Count == 0)
        {
            return Result.Failure<IReadOnlyList<ParsedWillaphantLineItem>>(
                ErrorCode.Validation,
                "No line items found");
        }

        return Result.Success<IReadOnlyList<ParsedWillaphantLineItem>>(lineItems);
    }

    private static Result<IReadOnlyList<ParsedWillaphantLineItem>> ExtractOldFormatLineItems(IHtmlCollection<IElement> rows)
    {
        List<ParsedWillaphantLineItem> lineItems = new();
        int position = 1;

        // Requirement 2.7: Preserve original line-item ordering (1-indexed position)
        foreach (IElement row in rows)
        {
            // Get only direct child TDs, not nested ones
            IHtmlCollection<IElement> allCells = row.QuerySelectorAll("td");
            IElement[] cells = allCells.Where(td => td.ParentElement == row).ToArray();
            if (cells.Length < 4)
            {
                continue; // Skip malformed rows
            }

            // Extract SKU (may be null)
            string skuText = cells[0].TextContent.Trim();
            string? sku = string.IsNullOrWhiteSpace(skuText) ? null : skuText.ToUpperInvariant();

            // Extract description
            string description = cells[1].TextContent.Trim();
            if (string.IsNullOrWhiteSpace(description))
            {
                description = "Unknown Product";
            }

            // Extract quantity (Requirement 2.5: Return failure if unparseable)
            string quantityText = cells[2].TextContent.Trim();
            if (!int.TryParse(quantityText, out int quantity) || quantity <= 0)
            {
                return Result.Failure<IReadOnlyList<ParsedWillaphantLineItem>>(
                    ErrorCode.Validation,
                    $"Line {position}: Invalid quantity '{quantityText}'");
            }

            // Extract price (Requirement 2.6: Normalize to decimal with two decimal places)
            string priceText = cells[3].TextContent.Trim().Replace("$", "").Replace(",", "");
            if (!decimal.TryParse(priceText, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal unitPrice))
            {
                return Result.Failure<IReadOnlyList<ParsedWillaphantLineItem>>(
                    ErrorCode.Validation,
                    $"Line {position}: Invalid price '{cells[3].TextContent.Trim()}'");
            }

            unitPrice = Math.Round(unitPrice, 2); // Requirement 2.6: Two decimal places

            ParsedWillaphantLineItem item = new(
                Position: position,
                Sku: sku,
                Description: description,
                Quantity: quantity,
                UnitPrice: unitPrice
            );

            lineItems.Add(item);
            position++;
        }

        return Result.Success<IReadOnlyList<ParsedWillaphantLineItem>>(lineItems);
    }
}

