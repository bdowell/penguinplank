using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Wholesale;

namespace IntegrationTests.Infrastructure.Wholesale;

/// <summary>
/// Integration tests for <see cref="CatalogSkuMatcher"/> against real SQL Server.
/// </summary>
/// <remarks>
/// Validates Requirements 3.1-3.5: SKU matching with zero matches, single matches,
/// multiple matches, confirmed mappings (EntityMappings), and line-specific error messages.
/// 
/// Requirements 3.3-3.4, 5.2:
/// - Zero matches: "No match found for SKU '{sku}'"
/// - Multiple matches: "SKU '{sku}' matches multiple variants: {list of variant names}"
/// - No SKU provided: "No SKU provided"
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA1001:Types that own disposable fields should be disposable", Justification = "IAsyncLifetime.DisposeAsync handles cleanup")]
public sealed class CatalogSkuMatcherTests : IAsyncLifetime
{
    private readonly PenguinPlankDbContext _context;
    private readonly CatalogSkuMatcher _matcher;

    public CatalogSkuMatcherTests()
    {
        string connectionString = $"Server=(localdb)\\mssqllocaldb;Database=PenguinPlankTest_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";
        
        DbContextOptions<PenguinPlankDbContext> options = new DbContextOptionsBuilder<PenguinPlankDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        _context = new PenguinPlankDbContext(options);
        _matcher = new CatalogSkuMatcher(_context);
    }

    public async Task InitializeAsync()
    {
        await _context.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await _context.Database.EnsureDeletedAsync();
        await _context.DisposeAsync();
    }

    [Fact]
    public async Task MatchLinesToCatalogAsync_NoSkuProvided_ReturnsSpecificErrorMessage()
    {
        // Arrange
        List<ParsedWillaphantLineItem> lines =
        [
            new ParsedWillaphantLineItem(1, null, "Custom Engraved Plaque", 1, 125.00m),
            new ParsedWillaphantLineItem(2, "", "Another Custom Item", 2, 50.00m),
            new ParsedWillaphantLineItem(3, "   ", "Whitespace Only", 1, 30.00m)
        ];

        // Act
        MatchResult result = await _matcher.MatchLinesToCatalogAsync(lines, CancellationToken.None);

        // Assert - Requirement 3.4 and 5.2: "No SKU provided"
        Assert.Empty(result.MatchedLines);
        Assert.Equal(3, result.UnmatchedReasons.Count);
        Assert.Equal("No SKU provided", result.UnmatchedReasons[1]);
        Assert.Equal("No SKU provided", result.UnmatchedReasons[2]);
        Assert.Equal("No SKU provided", result.UnmatchedReasons[3]);
    }

    [Fact]
    public async Task MatchLinesToCatalogAsync_ZeroMatches_ReturnsSpecificErrorMessage()
    {
        // Arrange
        (Product product1, ProductVariant variant1) = CreateProductAndVariant(Guid.NewGuid(), "PP-BOARD-01", "Walnut Board 12x18");
        _context.Products.Add(product1);
        _context.ProductVariants.Add(variant1);
        await _context.SaveChangesAsync();

        List<ParsedWillaphantLineItem> lines =
        [
            new ParsedWillaphantLineItem(1, "PP-CUSTOM-01", "Custom Product", 1, 45.00m),
            new ParsedWillaphantLineItem(2, "PP-UNKNOWN-99", "Unknown Product", 2, 25.00m)
        ];

        // Act
        MatchResult result = await _matcher.MatchLinesToCatalogAsync(lines, CancellationToken.None);

        // Assert - Requirement 3.3 and 5.2: "No match found for SKU '{sku}'"
        Assert.Empty(result.MatchedLines);
        Assert.Equal(2, result.UnmatchedReasons.Count);
        Assert.Equal("No match found for SKU 'PP-CUSTOM-01'", result.UnmatchedReasons[1]);
        Assert.Equal("No match found for SKU 'PP-UNKNOWN-99'", result.UnmatchedReasons[2]);
    }

    [Fact]
    public async Task MatchLinesToCatalogAsync_MultipleMatches_ReturnsVariantNamesInErrorMessage()
    {
        // Arrange
        Guid variant1Id = Guid.NewGuid();
        Guid variant2Id = Guid.NewGuid();
        (Product product1, ProductVariant variant1) = CreateProductAndVariant(variant1Id, "PP-BOARD-01", "Walnut Board 12x18");
        (Product product2, ProductVariant variant2) = CreateProductAndVariant(variant2Id, "PP-BOARD-01", "Walnut Board 12x20");
        _context.Products.AddRange(product1, product2);
        _context.ProductVariants.AddRange(variant1, variant2);
        await _context.SaveChangesAsync();

        List<ParsedWillaphantLineItem> lines =
        [
            new ParsedWillaphantLineItem(1, "PP-BOARD-01", "Walnut Board", 5, 45.00m)
        ];

        // Act
        MatchResult result = await _matcher.MatchLinesToCatalogAsync(lines, CancellationToken.None);

        // Assert - Requirement 3.3-3.4, 5.2: "SKU '{sku}' matches multiple variants: {list of variant names}"
        Assert.Empty(result.MatchedLines);
        Assert.Single(result.UnmatchedReasons);
        string errorMessage = result.UnmatchedReasons[1];
        
        // Verify error message format and content
        Assert.StartsWith("SKU 'PP-BOARD-01' matches multiple variants:", errorMessage);
        Assert.Contains("Walnut Board 12x18", errorMessage);
        Assert.Contains("Walnut Board 12x20", errorMessage);
    }

    [Fact]
    public async Task MatchLinesToCatalogAsync_SingleMatch_ReturnsMatchedLine()
    {
        // Arrange
        Guid variantId = Guid.NewGuid();
        (Product product, ProductVariant variant) = CreateProductAndVariant(variantId, "PP-BOARD-01", "Walnut Board 12x18");
        _context.Products.Add(product);
        _context.ProductVariants.Add(variant);
        await _context.SaveChangesAsync();

        List<ParsedWillaphantLineItem> lines =
        [
            new ParsedWillaphantLineItem(1, "PP-BOARD-01", "Walnut Board 12x18", 5, 45.00m)
        ];

        // Act
        MatchResult result = await _matcher.MatchLinesToCatalogAsync(lines, CancellationToken.None);

        // Assert - Requirement 3.2: Exactly one match
        Assert.Single(result.MatchedLines);
        Assert.Equal(variantId, result.MatchedLines[1]);
        Assert.Empty(result.UnmatchedReasons);
    }

    [Fact]
    public async Task MatchLinesToCatalogAsync_ConfirmedMapping_TakesPrecedenceOverCatalog()
    {
        // Arrange
        Guid catalogVariantId = Guid.NewGuid();
        Guid confirmedVariantId = Guid.NewGuid();
        
        (Product product1, ProductVariant catalogVariant) = CreateProductAndVariant(catalogVariantId, "PP-BOARD-01", "Walnut Board 12x18");
        (Product product2, ProductVariant confirmedVariant) = CreateProductAndVariant(confirmedVariantId, "PP-BOARD-99", "Confirmed Variant");
        _context.Products.AddRange(product1, product2);
        _context.ProductVariants.AddRange(catalogVariant, confirmedVariant);

        EntityMapping confirmedMapping = new()
        {
            Id = Guid.NewGuid(),
            ConnectionId = Guid.Empty,
            Platform = "Willaphant",
            Account = "",
            ExternalId = "PP-BOARD-01",
            OwnerType = "ProductVariant",
            InternalId = confirmedVariantId,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        _context.EntityMappings.Add(confirmedMapping);
        await _context.SaveChangesAsync();

        List<ParsedWillaphantLineItem> lines =
        [
            new ParsedWillaphantLineItem(1, "PP-BOARD-01", "Should use confirmed mapping", 1, 45.00m)
        ];

        // Act
        MatchResult result = await _matcher.MatchLinesToCatalogAsync(lines, CancellationToken.None);

        // Assert - Requirement 3.5: Confirmed mappings take precedence
        Assert.Single(result.MatchedLines);
        Assert.Equal(confirmedVariantId, result.MatchedLines[1]);
        Assert.Empty(result.UnmatchedReasons);
    }

    [Fact]
    public async Task MatchLinesToCatalogAsync_CaseInsensitiveMatching_MatchesRegardlessOfCase()
    {
        // Arrange
        Guid variantId = Guid.NewGuid();
        (Product product, ProductVariant variant) = CreateProductAndVariant(variantId, "pp-board-01", "Walnut Board 12x18");
        _context.Products.Add(product);
        _context.ProductVariants.Add(variant);
        await _context.SaveChangesAsync();

        List<ParsedWillaphantLineItem> lines =
        [
            new ParsedWillaphantLineItem(1, "PP-BOARD-01", "Upper case SKU", 1, 45.00m),
            new ParsedWillaphantLineItem(2, "Pp-BoArD-01", "Mixed case SKU", 1, 45.00m)
        ];

        // Act
        MatchResult result = await _matcher.MatchLinesToCatalogAsync(lines, CancellationToken.None);

        // Assert - Requirement 3.1: Case-insensitive exact match
        Assert.Equal(2, result.MatchedLines.Count);
        Assert.Equal(variantId, result.MatchedLines[1]);
        Assert.Equal(variantId, result.MatchedLines[2]);
        Assert.Empty(result.UnmatchedReasons);
    }

    [Fact]
    public async Task MatchLinesToCatalogAsync_MixedResults_ReturnsCorrectMatchesAndUnmatched()
    {
        // Arrange
        Guid variant1Id = Guid.NewGuid();
        Guid variant2Id = Guid.NewGuid();
        Guid variant3aId = Guid.NewGuid();
        Guid variant3bId = Guid.NewGuid();
        
        (Product product1, ProductVariant variant1) = CreateProductAndVariant(variant1Id, "PP-SPOON-01", "Cherry Serving Spoon");
        (Product product2, ProductVariant variant2) = CreateProductAndVariant(variant2Id, "PP-BOARD-02", "Maple Board 10x14");
        (Product product3a, ProductVariant variant3a) = CreateProductAndVariant(variant3aId, "PP-BOWL-01", "Oak Bowl Small");
        (Product product3b, ProductVariant variant3b) = CreateProductAndVariant(variant3bId, "PP-BOWL-01", "Oak Bowl Large");
        
        _context.Products.AddRange(product1, product2, product3a, product3b);
        _context.ProductVariants.AddRange(variant1, variant2, variant3a, variant3b);
        await _context.SaveChangesAsync();

        List<ParsedWillaphantLineItem> lines =
        [
            new ParsedWillaphantLineItem(1, "PP-SPOON-01", "Cherry Serving Spoon", 10, 18.00m),     // Single match
            new ParsedWillaphantLineItem(2, "PP-CUSTOM-99", "Custom Engraved Item", 1, 125.00m),   // No match
            new ParsedWillaphantLineItem(3, "PP-BOWL-01", "Oak Bowl", 2, 35.00m),                  // Multiple matches
            new ParsedWillaphantLineItem(4, null, "No SKU Item", 1, 50.00m),                       // No SKU
            new ParsedWillaphantLineItem(5, "PP-BOARD-02", "Maple Board 10x14", 3, 42.00m)         // Single match
        ];

        // Act
        MatchResult result = await _matcher.MatchLinesToCatalogAsync(lines, CancellationToken.None);

        // Assert - Requirements 3.1-3.5, 5.2: Mix of all scenarios
        Assert.Equal(2, result.MatchedLines.Count);
        Assert.Equal(variant1Id, result.MatchedLines[1]);
        Assert.Equal(variant2Id, result.MatchedLines[5]);

        Assert.Equal(3, result.UnmatchedReasons.Count);
        Assert.Equal("No match found for SKU 'PP-CUSTOM-99'", result.UnmatchedReasons[2]);
        
        string ambiguousError = result.UnmatchedReasons[3];
        Assert.StartsWith("SKU 'PP-BOWL-01' matches multiple variants:", ambiguousError);
        Assert.Contains("Oak Bowl Small", ambiguousError);
        Assert.Contains("Oak Bowl Large", ambiguousError);
        
        Assert.Equal("No SKU provided", result.UnmatchedReasons[4]);
    }

    private static (Product Product, ProductVariant Variant) CreateProductAndVariant(Guid variantId, string sku, string variantName)
    {
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = variantName,
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        
        var variant = new ProductVariant
        {
            Id = variantId,
            ProductId = product.Id,
            Sku = sku,
            Name = variantName,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };
        
        return (product, variant);
    }
}
