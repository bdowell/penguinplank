using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>
/// Matches parsed Willaphant order line items to catalog product variants by SKU.
/// </summary>
/// <remarks>
/// <para>
/// Requirements 3.1-3.7: Matches Willaphant SKUs to ProductVariants by checking confirmed
/// EntityMappings first (Platform="Willaphant", OwnerType="ProductVariant"), then falling back
/// to exact SKU lookup in the ProductVariants table (case-insensitive).
/// </para>
/// <para>
/// Returns matched lines (position to VariantId) and unmatched reasons (position to error message)
/// for lines that could not be matched or matched multiple variants.
/// </para>
/// </remarks>
public sealed class CatalogSkuMatcher : ICatalogSkuMatcher
{
    private readonly PenguinPlankDbContext _context;

    public CatalogSkuMatcher(PenguinPlankDbContext context)
    {
        _context = context;
    }

    public async Task<MatchResult> MatchLinesToCatalogAsync(
        IReadOnlyList<ParsedWillaphantLineItem> lineItems,
        CancellationToken cancellationToken)
    {
        Dictionary<int, Guid> matchedLines = new();
        Dictionary<int, string> unmatchedReasons = new();

        // Normalize all SKUs to uppercase for consistent matching
        string[] normalizedSkus = lineItems
            .Where(l => !string.IsNullOrWhiteSpace(l.Sku))
            .Select(l => l.Sku!.Trim().ToUpperInvariant())
            .Distinct()
            .ToArray();

        // Load confirmed EntityMappings for Willaphant platform
        // Requirement 3.5: Check confirmed SKU mappings first
        // Design: EntityMapping with Platform="Willaphant", Account="", OwnerType="ProductVariant"
        Dictionary<string, Guid> confirmedMappings = await _context.EntityMappings
            .Where(m => m.Platform == "Willaphant"
                     && m.Account == ""
                     && m.OwnerType == "ProductVariant"
                     && normalizedSkus.Contains(m.ExternalId))
            .ToDictionaryAsync(
                m => m.ExternalId,
                m => m.InternalId,
                cancellationToken);

        // Load catalog variants by SKU (case-insensitive)
        // Requirement 3.1-3.2: Query ProductVariants for exact SKU matches
        // Requirement 3.3-3.4, 5.2: Include variant names for ambiguous match error messages
        // Note: Using ToUpper() without culture because EF Core cannot translate ToUpperInvariant()
        // Culture-invariant normalization is applied client-side after the query
#pragma warning disable CA1304, CA1311 // EF Core cannot translate ToUpperInvariant()
        List<CatalogVariantMatch> allVariants = await _context.ProductVariants
            .Where(v => normalizedSkus.Contains(v.Sku.ToUpper()))
            .Select(v => new CatalogVariantMatch(v.Id, v.Sku, v.Name ?? "Unnamed Variant"))
            .ToListAsync(cancellationToken);
#pragma warning restore CA1304, CA1311

        // Normalize SKUs client-side and group by normalized SKU
        Dictionary<string, List<CatalogVariantMatch>> catalogVariants = allVariants
            .Select(v => v with { NormalizedSku = v.NormalizedSku.ToUpperInvariant() })
            .GroupBy(v => v.NormalizedSku)
            .ToDictionary(g => g.Key, g => g.ToList());

        // Match each line item
        foreach (ParsedWillaphantLineItem line in lineItems)
        {
            // Requirement 3.4: If line has no SKU, mark as unmatched
            if (string.IsNullOrWhiteSpace(line.Sku))
            {
                unmatchedReasons[line.Position] = "No SKU provided";
                continue;
            }

            string normalizedSku = line.Sku.Trim().ToUpperInvariant();

            // Requirement 3.5: Check confirmed mappings first (EntityMapping)
            if (confirmedMappings.TryGetValue(normalizedSku, out Guid confirmedVariantId))
            {
                matchedLines[line.Position] = confirmedVariantId;
                continue;
            }

            // Requirement 3.1-3.2: Check catalog for exact SKU match
            if (!catalogVariants.TryGetValue(normalizedSku, out List<CatalogVariantMatch>? variants))
            {
                // Requirement 3.3: Zero matches - mark as unmatched
                unmatchedReasons[line.Position] = $"No match found for SKU '{line.Sku}'";
                continue;
            }

            if (variants.Count == 1)
            {
                // Requirement 3.2: Exactly one match - use that VariantId
                matchedLines[line.Position] = variants[0].VariantId;
            }
            else
            {
                // Requirement 3.3-3.4, 5.2: Multiple matches - list variant names for Owner review
                string variantNames = string.Join(", ", variants.Select(v => v.VariantName));
                unmatchedReasons[line.Position] = $"SKU '{line.Sku}' matches multiple variants: {variantNames}";
            }
        }

        return new MatchResult(matchedLines, unmatchedReasons);
    }

    private sealed record CatalogVariantMatch(Guid VariantId, string NormalizedSku, string VariantName);
}
