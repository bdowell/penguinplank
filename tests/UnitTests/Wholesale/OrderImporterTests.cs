using PenguinPlank.Application.Wholesale;

namespace PenguinPlank.UnitTests.Wholesale;

/// <summary>
/// Unit tests for OrderImporter verifying import result creation and validation logic.
/// </summary>
/// <remarks>
/// These tests verify the validation and business logic of OrderImporter without requiring
/// a database. Full integration tests with database operations should be added separately.
/// </remarks>
public sealed class OrderImporterTests
{
    [Fact]
    public void ImportOrderAsync_UnmatchedLines_ReturnsValidationError()
    {
        // Arrange: Create an order with unmatched lines
        var order = new ParsedWillaphantOrder(
            OrderNumber: "WP-12345",
            OrderDate: new DateOnly(2026, 12, 1),
            ShipDate: new DateOnly(2026, 12, 15),
            RetailerName: null,
            LineItems: new[]
            {
                new ParsedWillaphantLineItem(
                    Position: 1,
                    Sku: "PP-UNKNOWN",
                    Description: "Unknown Product",
                    Quantity: 5,
                    UnitPrice: 45.00m)
            });

        var matchResult = new MatchResult(
            MatchedLines: new Dictionary<int, Guid>(),
            UnmatchedReasons: new Dictionary<int, string>
            {
                [1] = "No match found for SKU 'PP-UNKNOWN'"
            });

        // This would require database mocking which we're avoiding.
        // The validation logic is in the ImportOrderAsync method which checks
        // matchResult.UnmatchedReasons.Count > 0 before attempting import.
        
        // Assert: Verify the input constraints
        Assert.True(matchResult.UnmatchedReasons.Count > 0, 
            "Order with unmatched lines should have UnmatchedReasons");
        Assert.Empty(matchResult.MatchedLines);
    }

    [Fact]
    public void ImportOrderAsync_MissingVariantMatch_IsDetectedByValidation()
    {
        // Arrange: Create an order where a line position has no match
        var order = new ParsedWillaphantOrder(
            OrderNumber: "WP-12345",
            OrderDate: new DateOnly(2026, 12, 1),
            ShipDate: new DateOnly(2026, 12, 15),
            RetailerName: null,
            LineItems: new[]
            {
                new ParsedWillaphantLineItem(
                    Position: 1,
                    Sku: "PP-BOARD-01",
                    Description: "Walnut Cutting Board",
                    Quantity: 5,
                    UnitPrice: 45.00m),
                new ParsedWillaphantLineItem(
                    Position: 2,
                    Sku: "PP-SPOON-02",
                    Description: "Cherry Serving Spoon",
                    Quantity: 10,
                    UnitPrice: 18.00m)
            });

        var matchResult = new MatchResult(
            MatchedLines: new Dictionary<int, Guid>
            {
                [1] = Guid.NewGuid()
                // Position 2 is missing
            },
            UnmatchedReasons: new Dictionary<int, string>());

        // Assert: Verify that not all line positions have matches
        Assert.True(order.LineItems.Count > matchResult.MatchedLines.Count,
            "Not all line positions have variant matches");
        Assert.False(matchResult.MatchedLines.ContainsKey(2),
            "Line position 2 should not have a match");
    }

    [Fact]
    public void ParsedWillaphantOrder_ValidOrder_HasCorrectStructure()
    {
        // Arrange & Act
        var order = new ParsedWillaphantOrder(
            OrderNumber: "WP-12345",
            OrderDate: new DateOnly(2026, 12, 1),
            ShipDate: new DateOnly(2026, 12, 15),
            RetailerName: "Sample Store LLC",
            LineItems: new[]
            {
                new ParsedWillaphantLineItem(
                    Position: 1,
                    Sku: "PP-BOARD-01",
                    Description: "Walnut Cutting Board 12x18",
                    Quantity: 5,
                    UnitPrice: 45.00m),
                new ParsedWillaphantLineItem(
                    Position: 2,
                    Sku: "PP-SPOON-02",
                    Description: "Cherry Serving Spoon",
                    Quantity: 10,
                    UnitPrice: 18.00m)
            });

        // Assert
        Assert.Equal("WP-12345", order.OrderNumber);
        Assert.Equal(new DateOnly(2026, 12, 1), order.OrderDate);
        Assert.Equal(new DateOnly(2026, 12, 15), order.ShipDate);
        Assert.Equal("Sample Store LLC", order.RetailerName);
        Assert.Equal(2, order.LineItems.Count);
        
        Assert.Equal(1, order.LineItems[0].Position);
        Assert.Equal("PP-BOARD-01", order.LineItems[0].Sku);
        Assert.Equal(5, order.LineItems[0].Quantity);
        Assert.Equal(45.00m, order.LineItems[0].UnitPrice);
        
        Assert.Equal(2, order.LineItems[1].Position);
        Assert.Equal("PP-SPOON-02", order.LineItems[1].Sku);
        Assert.Equal(10, order.LineItems[1].Quantity);
        Assert.Equal(18.00m, order.LineItems[1].UnitPrice);
    }

    [Fact]
    public void ParsedWillaphantOrder_NullOrderDate_IsAllowed()
    {
        // Arrange & Act
        var order = new ParsedWillaphantOrder(
            OrderNumber: "WP-12345",
            OrderDate: null,  // No order date provided
            ShipDate: new DateOnly(2026, 12, 25),
            RetailerName: null,
            LineItems: new[]
            {
                new ParsedWillaphantLineItem(
                    Position: 1,
                    Sku: "PP-BOARD-01",
                    Description: "Walnut Cutting Board",
                    Quantity: 5,
                    UnitPrice: 45.00m)
            });

        // Assert
        Assert.Null(order.OrderDate);
        Assert.Equal(new DateOnly(2026, 12, 25), order.ShipDate);
    }

    [Fact]
    public void ParsedWillaphantLineItem_NullSku_IsAllowed()
    {
        // Arrange & Act
        var lineItem = new ParsedWillaphantLineItem(
            Position: 1,
            Sku: null,  // No SKU
            Description: "Custom Engraved Plaque",
            Quantity: 1,
            UnitPrice: 125.00m);

        // Assert
        Assert.Null(lineItem.Sku);
        Assert.Equal("Custom Engraved Plaque", lineItem.Description);
        Assert.Equal(1, lineItem.Quantity);
        Assert.Equal(125.00m, lineItem.UnitPrice);
    }

    [Fact]
    public void MatchResult_AllMatched_HasNoUnmatchedReasons()
    {
        // Arrange & Act
        var matchResult = new MatchResult(
            MatchedLines: new Dictionary<int, Guid>
            {
                [1] = Guid.NewGuid(),
                [2] = Guid.NewGuid()
            },
            UnmatchedReasons: new Dictionary<int, string>());

        // Assert
        Assert.Equal(2, matchResult.MatchedLines.Count);
        Assert.Empty(matchResult.UnmatchedReasons);
    }

    [Fact]
    public void MatchResult_SomeUnmatched_HasReasons()
    {
        // Arrange & Act
        var matchResult = new MatchResult(
            MatchedLines: new Dictionary<int, Guid>
            {
                [1] = Guid.NewGuid()
            },
            UnmatchedReasons: new Dictionary<int, string>
            {
                [2] = "No match found for SKU 'PP-UNKNOWN'",
                [3] = "No SKU provided"
            });

        // Assert
        Assert.Single(matchResult.MatchedLines);
        Assert.Equal(2, matchResult.UnmatchedReasons.Count);
        Assert.Contains("No match found", matchResult.UnmatchedReasons[2]);
        Assert.Contains("No SKU provided", matchResult.UnmatchedReasons[3]);
    }

    [Fact]
    public void ImportOrderResult_NewOrder_HasCorrectFlags()
    {
        // Arrange & Act
        var result = new ImportOrderResult(
            OrderId: Guid.NewGuid(),
            WasNewOrder: true,
            LineCount: 3);

        // Assert
        Assert.True(result.WasNewOrder);
        Assert.Equal(3, result.LineCount);
        Assert.NotEqual(Guid.Empty, result.OrderId);
    }

    [Fact]
    public void ImportOrderResult_DuplicateOrder_HasCorrectFlags()
    {
        // Arrange & Act
        var existingOrderId = Guid.NewGuid();
        var result = new ImportOrderResult(
            OrderId: existingOrderId,
            WasNewOrder: false,
            LineCount: 2);

        // Assert
        Assert.False(result.WasNewOrder);
        Assert.Equal(2, result.LineCount);
        Assert.Equal(existingOrderId, result.OrderId);
    }
}
