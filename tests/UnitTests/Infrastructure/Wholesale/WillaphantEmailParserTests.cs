using Microsoft.Extensions.Logging.Abstractions;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Wholesale;

namespace UnitTests.Infrastructure.Wholesale;

/// <summary>
/// Unit tests for <see cref="WillaphantEmailParser"/> (requirements 2.1-2.7, 15.1-15.9).
/// Tests date extraction with multiple format support and fallback logic (task 2.5).
/// </summary>
public sealed class WillaphantEmailParserTests
{
    private readonly WillaphantEmailParser _parser = new(NullLogger<WillaphantEmailParser>.Instance);

    [Fact]
    public async Task ParseEmailAsync_WithValidSample_ExtractsAllFieldsIncludingDates()
    {
        // Arrange (requirement 15.1, 15.2: redacted sample email)
        string samplePath = Path.Combine("TestData", "willaphant-order-sample.html");
        string emailBody = await File.ReadAllTextAsync(samplePath);

        // Act (requirement 15.3: verify sample email parsed correctly)
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        ParsedWillaphantOrder order = result.Value;

        // Verify dates are parsed correctly (task 2.5)
        Assert.Equal(new DateOnly(2026, 12, 1), order.OrderDate);
        Assert.Equal(new DateOnly(2026, 12, 15), order.ShipDate);
        
        Assert.Equal("WP-12345", order.OrderNumber);
        Assert.Equal("Artisan Home Goods LLC", order.RetailerName);
        Assert.Equal(3, order.LineItems.Count);
    }

    [Fact]
    public async Task ParseEmailAsync_WithVariousDateFormats_ParsesCorrectly()
    {
        // Arrange (requirement 2.6: support M/d/yyyy, MM/dd/yyyy, yyyy-MM-dd)
        var testCases = new[]
        {
            ("12/01/2026", "M/d/yyyy or MM/dd/yyyy", new DateOnly(2026, 12, 1)),
            ("12/1/2026", "M/d/yyyy", new DateOnly(2026, 12, 1)),
            ("2026-12-01", "yyyy-MM-dd", new DateOnly(2026, 12, 1)),
            ("01/01/2026", "MM/dd/yyyy", new DateOnly(2026, 1, 1)),
        };

        foreach (var testCase in testCases)
        {
            string emailBody = $@"
                <html>
                <body>
                    <table>
                        <tr><td>Order Number:</td><td>WP-11111</td></tr>
                        <tr><td>Order Date:</td><td>{testCase.Item1}</td></tr>
                        <tr><td>Ship By:</td><td>{testCase.Item1}</td></tr>
                    </table>
                    <table class='order-items'>
                        <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                        <tbody>
                            <tr><td>TEST-01</td><td>Test</td><td>1</td><td>$10.00</td></tr>
                        </tbody>
                    </table>
                </body>
                </html>";

            // Act
            Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

            // Assert
            Assert.True(result.IsSuccess, $"Failed to parse {testCase.Item2}: {testCase.Item1}");
            Assert.Equal(testCase.Item3, result.Value.OrderDate);
            Assert.Equal(testCase.Item3, result.Value.ShipDate);
        }
    }

    [Fact]
    public async Task ParseEmailAsync_WithMissingShipDate_UsesFallbackLogic()
    {
        // Arrange (requirement 2.6: fallback - use order date + 7 days)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-11111</td></tr>
                    <tr><td>Order Date:</td><td>12/01/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>TEST-01</td><td>Test Product</td><td>1</td><td>$10.00</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(new DateOnly(2026, 12, 8), result.Value.ShipDate); // 12/01 + 7 days = 12/08
    }

    [Fact]
    public async Task ParseEmailAsync_WithMissingBothDates_ReturnsFailure()
    {
        // Arrange (requirement 2.6: ship date is required)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-11111</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>TEST-01</td><td>Test Product</td><td>1</td><td>$10.00</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Ship date not found", result.Error.Message);
    }

    [Fact]
    public async Task ParseEmailAsync_WithMissingOrderNumber_ReturnsSpecificError()
    {
        // Arrange (requirement 2.5: specific error for missing order number)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Date:</td><td>12/01/2026</td></tr>
                    <tr><td>Ship By:</td><td>12/15/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>TEST-01</td><td>Test Product</td><td>1</td><td>$10.00</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Order number not found", result.Error.Message);
    }

    [Fact]
    public async Task ParseEmailAsync_WithNoLineItems_ReturnsSpecificError()
    {
        // Arrange (requirement 2.5: specific error for no line items)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-11111</td></tr>
                    <tr><td>Order Date:</td><td>12/01/2026</td></tr>
                    <tr><td>Ship By:</td><td>12/15/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("No line items found", result.Error.Message);
    }

    [Fact]
    public async Task ParseEmailAsync_WithInvalidQuantity_ReturnsFailure()
    {
        // Arrange (requirement 2.5: return failure if unparseable)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-11111</td></tr>
                    <tr><td>Ship By:</td><td>12/15/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>TEST-01</td><td>Test Product</td><td>invalid</td><td>$10.00</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert (requirement 2.5: specific message format)
        Assert.True(result.IsFailure);
        Assert.Equal("Line 1: Invalid quantity 'invalid'", result.Error.Message);
    }

    [Fact]
    public async Task ParseEmailAsync_WithInvalidQuantityOnSecondLine_ReturnsCorrectPosition()
    {
        // Arrange (verify line position is accurate)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-11111</td></tr>
                    <tr><td>Ship By:</td><td>12/15/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>TEST-01</td><td>Test Product 1</td><td>5</td><td>$10.00</td></tr>
                        <tr><td>TEST-02</td><td>Test Product 2</td><td>bad</td><td>$20.00</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Line 2: Invalid quantity 'bad'", result.Error.Message);
    }

    [Fact]
    public async Task ParseEmailAsync_WithInvalidPrice_ReturnsFailure()
    {
        // Arrange (requirement 2.5: return failure if unparseable)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-11111</td></tr>
                    <tr><td>Ship By:</td><td>12/15/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>TEST-01</td><td>Test Product</td><td>1</td><td>invalid</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert (requirement 2.5: specific message format)
        Assert.True(result.IsFailure);
        Assert.Equal("Line 1: Invalid price 'invalid'", result.Error.Message);
    }

    [Fact]
    public async Task ParseEmailAsync_WithInvalidPriceOnThirdLine_ReturnsCorrectPosition()
    {
        // Arrange (verify line position is accurate)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-11111</td></tr>
                    <tr><td>Ship By:</td><td>12/15/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>TEST-01</td><td>Test Product 1</td><td>5</td><td>$10.00</td></tr>
                        <tr><td>TEST-02</td><td>Test Product 2</td><td>3</td><td>$20.00</td></tr>
                        <tr><td>TEST-03</td><td>Test Product 3</td><td>2</td><td>notaprice</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Line 3: Invalid price 'notaprice'", result.Error.Message);
    }

    [Fact]
    public async Task ParseEmailAsync_WithLineItems_ExtractsAllFieldsCorrectly()
    {
        // Arrange (task 2.6: requirements 2.4, 2.6-2.7)
        // Extract: SKU, Product description, Quantity (integer), Unit Price (decimal)
        // Assign 1-indexed position based on table row order
        // Normalize SKUs (uppercase) and prices (2 decimals)
        // Handle missing SKU gracefully (SKU is optional per requirements)
        string emailBody = @"
            <html>
            <body>
                <table>
                    <tr><td>Order Number:</td><td>WP-99999</td></tr>
                    <tr><td>Ship By:</td><td>12/15/2026</td></tr>
                </table>
                <table class='order-items'>
                    <thead><tr><th>SKU</th><th>Product</th><th>Quantity</th><th>Unit Price</th></tr></thead>
                    <tbody>
                        <tr><td>pp-board-01</td><td>Walnut Cutting Board 12x18</td><td>5</td><td>$45.00</td></tr>
                        <tr><td></td><td>Custom Engraved Plaque</td><td>1</td><td>$125.00</td></tr>
                        <tr><td>PP-SPOON-02</td><td>Cherry Serving Spoon</td><td>10</td><td>$18.50</td></tr>
                    </tbody>
                </table>
            </body>
            </html>";

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        ParsedWillaphantOrder order = result.Value;
        
        // Requirement 2.7: 1-indexed position preserved from table order
        Assert.Equal(3, order.LineItems.Count);
        
        // Line 1: SKU normalized to uppercase (requirement 2.6)
        ParsedWillaphantLineItem line1 = order.LineItems[0];
        Assert.Equal(1, line1.Position);
        Assert.Equal("PP-BOARD-01", line1.Sku);
        Assert.Equal("Walnut Cutting Board 12x18", line1.Description);
        Assert.Equal(5, line1.Quantity);
        Assert.Equal(45.00m, line1.UnitPrice);
        
        // Line 2: Empty SKU handled gracefully (requirements 2.4, 2.7)
        ParsedWillaphantLineItem line2 = order.LineItems[1];
        Assert.Equal(2, line2.Position);
        Assert.Null(line2.Sku);
        Assert.Equal("Custom Engraved Plaque", line2.Description);
        Assert.Equal(1, line2.Quantity);
        Assert.Equal(125.00m, line2.UnitPrice);
        
        // Line 3: Price normalized to 2 decimal places (requirement 2.6)
        ParsedWillaphantLineItem line3 = order.LineItems[2];
        Assert.Equal(3, line3.Position);
        Assert.Equal("PP-SPOON-02", line3.Sku);
        Assert.Equal("Cherry Serving Spoon", line3.Description);
        Assert.Equal(10, line3.Quantity);
        Assert.Equal(18.50m, line3.UnitPrice);
    }

    [Fact]
    public async Task ParseEmailAsync_WithRealisticNestedSample_ExtractsCorrectly()
    {
        // Arrange: Realistic Willaphant email with nested order_item markup
        string samplePath = Path.Combine("TestData", "willaphant-realistic-sample.html");
        string emailBody = await File.ReadAllTextAsync(samplePath);

        // Act
        Result<ParsedWillaphantOrder> result = await _parser.ParseEmailAsync(emailBody, CancellationToken.None);

        // Assert
        Assert.True(result.IsSuccess);
        ParsedWillaphantOrder order = result.Value;

        // Verify all fields match the realistic sample
        Assert.Equal("WP-19267", order.OrderNumber);
        Assert.Equal(new DateOnly(2026, 12, 1), order.OrderDate);
        Assert.Equal(new DateOnly(2026, 12, 15), order.ShipDate);
        Assert.Equal("Mountain View Boutique", order.RetailerName);
        Assert.Equal(2, order.LineItems.Count);
        
        // Line 1: PP-BOARD-01 - Walnut Cutting Board 12x18, qty 3, price $45.00
        ParsedWillaphantLineItem line1 = order.LineItems[0];
        Assert.Equal(1, line1.Position);
        Assert.Equal("PP-BOARD-01", line1.Sku);
        Assert.Equal("Walnut Cutting Board 12x18", line1.Description);
        Assert.Equal(3, line1.Quantity);
        Assert.Equal(45.00m, line1.UnitPrice);
        
        // Line 2: PP-SPOON-02 - Cherry Serving Spoon, qty 5, price $18.00
        ParsedWillaphantLineItem line2 = order.LineItems[1];
        Assert.Equal(2, line2.Position);
        Assert.Equal("PP-SPOON-02", line2.Sku);
        Assert.Equal("Cherry Serving Spoon", line2.Description);
        Assert.Equal(5, line2.Quantity);
        Assert.Equal(18.00m, line2.UnitPrice);
    }
}
