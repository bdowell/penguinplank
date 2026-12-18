using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>
/// Imports a parsed and matched Willaphant order into the database with deduplication
/// by (Source=Willaphant, OrderNumber).
/// </summary>
/// <remarks>
/// <para>
/// This service inserts FaireOrder and FaireOrderLine records with OrderSource.Willaphant,
/// saves new SKU mappings to EntityMappings for future automatic matching, and handles
/// unique constraint violations as duplicate detection (not errors).
/// </para>
/// <para>
/// Requirements: 4.1-4.8, 7.1-7.3, 14.3
/// </para>
/// </remarks>
public sealed class OrderImporter : IOrderImporter
{
    private readonly PenguinPlankDbContext _context;
    private readonly IIdentifierGenerator _ids;
    private readonly TimeProvider _timeProvider;

    public OrderImporter(
        PenguinPlankDbContext context,
        IIdentifierGenerator ids,
        TimeProvider timeProvider)
    {
        _context = context;
        _ids = ids;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc/>
    public async Task<Result<ImportOrderResult>> ImportOrderAsync(
        ParsedWillaphantOrder order,
        MatchResult matchResult,
        CancellationToken cancellationToken)
    {
        // Validate that all lines are matched before attempting import (Requirement 4.1)
        if (matchResult.UnmatchedReasons.Count > 0)
        {
            return Result.Failure<ImportOrderResult>(
                ErrorCode.Validation,
                $"Cannot import order with unmatched lines: {string.Join(", ", matchResult.UnmatchedReasons.Values)}");
        }

        // Validate that all order line positions have corresponding matches
        foreach (var lineItem in order.LineItems)
        {
            if (!matchResult.MatchedLines.ContainsKey(lineItem.Position))
            {
                return Result.Failure<ImportOrderResult>(
                    ErrorCode.Validation,
                    $"Line {lineItem.Position} is missing a variant match");
            }
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            // Check for duplicate order (Requirement 4.2, 7.2)
            // Handle both legacy ("19267") and canonical ("WP-19267") formats
            string incomingNumber = order.OrderNumber;
            string alternateNumber = incomingNumber.StartsWith("WP-", StringComparison.OrdinalIgnoreCase)
                ? incomingNumber.Substring(3)  // WP-19267 → check for 19267
                : "WP-" + incomingNumber;      // 19267 → check for WP-19267
            
            FaireOrder? existingOrder = await _context.FaireOrders
                .Where(o => o.Source == OrderSource.Willaphant && 
                           (o.OrderNumber == incomingNumber || o.OrderNumber == alternateNumber))
                .FirstOrDefaultAsync(cancellationToken);

            if (existingOrder is not null)
            {
                // Check if order is excluded from planning
                bool isExcluded = await _context.ExcludedOrders
                    .AnyAsync(e => e.FaireOrderId == existingOrder.Id, cancellationToken);

                if (isExcluded)
                {
                    // Order is excluded: skip import silently
                    await transaction.CommitAsync(cancellationToken);
                    return Result.Failure<ImportOrderResult>(ErrorCode.ImportFileRejected,
                        $"Order {order.OrderNumber} is excluded from planning and will not be re-imported.");
                }

                // Duplicate detected: return existing order without error (Requirement 7.3)
                int existingLineCount = await _context.FaireOrderLines
                    .Where(l => l.FaireOrderId == existingOrder.Id)
                    .CountAsync(cancellationToken);

                await transaction.CommitAsync(cancellationToken);

                return Result.Success(new ImportOrderResult(
                    OrderId: existingOrder.Id,
                    WasNewOrder: false,
                    LineCount: existingLineCount));
            }

            // Save new SKU mappings to EntityMappings (Requirement 4.6)
            // Note: Skipped for Willaphant because EntityMapping.ConnectionId requires an IntegrationConnection,
            // but Willaphant is email-based with no connection. Will revisit when adding SKU mapping suggestions.
            // await SaveNewSkuMappingsAsync(order, matchResult, cancellationToken);

            // Insert FaireOrder (Requirement 4.3, 4.4)
            DateTimeOffset now = _timeProvider.GetUtcNow();
            DateOnly orderDate = order.OrderDate ?? DateOnly.FromDateTime(now.UtcDateTime);

            var faireOrder = new FaireOrder
            {
                Id = _ids.NewId(),
                Source = OrderSource.Willaphant,
                OrderNumber = order.OrderNumber,
                OrderDate = orderDate,
                ShipDate = order.ShipDate,
                RetailerName = order.RetailerName,
                RetailerNameSetManually = false,
                ShippedAtUtc = null,  // Requirement 4.4: new orders are not yet shipped
                ShopifyOrderReference = null,  // Willaphant orders are not linked to Shopify
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            _context.FaireOrders.Add(faireOrder);

            // Insert FaireOrderLine records (Requirement 4.5)
            foreach (var lineItem in order.LineItems)
            {
                Guid variantId = matchResult.MatchedLines[lineItem.Position];

                var orderLine = new FaireOrderLine
                {
                    Id = _ids.NewId(),
                    FaireOrderId = faireOrder.Id,
                    Position = lineItem.Position,
                    Sku = NormalizeSku(lineItem.Sku),
                    Description = lineItem.Description,
                    Quantity = lineItem.Quantity,
                    UnitPrice = decimal.Round(lineItem.UnitPrice, 2, MidpointRounding.AwayFromZero),
                    VariantId = variantId,
                    MatchVerifiedAtUtc = null,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                _context.FaireOrderLines.Add(orderLine);
            }

            // Commit transaction (Requirement 4.7)
            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return Result.Success(new ImportOrderResult(
                OrderId: faireOrder.Id,
                WasNewOrder: true,
                LineCount: order.LineItems.Count));
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            // Handle unique constraint violation as duplicate detection (Requirement 4.7, 7.3)
            await transaction.RollbackAsync(cancellationToken);

            // Re-query the existing order to return its details
            string retryAlternate = order.OrderNumber.StartsWith("WP-", StringComparison.OrdinalIgnoreCase)
                ? order.OrderNumber.Substring(3)
                : "WP-" + order.OrderNumber;

            FaireOrder? existingOrder = await _context.FaireOrders
                .Where(o => o.Source == OrderSource.Willaphant &&
                           (o.OrderNumber == order.OrderNumber || o.OrderNumber == retryAlternate))
                .FirstOrDefaultAsync(cancellationToken);

            if (existingOrder is null)
            {
                // This should not happen (the constraint violation indicates the order exists)
                // Let this propagate as an unexpected exception
                throw new InvalidOperationException(
                    $"Unique constraint violation but order {order.OrderNumber} not found on retry", ex);
            }

            int existingLineCount = await _context.FaireOrderLines
                .Where(l => l.FaireOrderId == existingOrder.Id)
                .CountAsync(cancellationToken);

            return Result.Success(new ImportOrderResult(
                OrderId: existingOrder.Id,
                WasNewOrder: false,
                LineCount: existingLineCount));
        }
    }

    /// <summary>
    /// Saves new SKU mappings to EntityMappings for SKUs that don't already have a mapping.
    /// </summary>
    private async Task SaveNewSkuMappingsAsync(
        ParsedWillaphantOrder order,
        MatchResult matchResult,
        CancellationToken cancellationToken)
    {
        // Collect all SKUs from matched lines
        var skuToVariantId = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);

        foreach (var lineItem in order.LineItems)
        {
            if (string.IsNullOrWhiteSpace(lineItem.Sku))
            {
                continue;
            }

            string? normalizedSku = NormalizeSku(lineItem.Sku);
            if (normalizedSku is null)
            {
                continue;
            }

            Guid variantId = matchResult.MatchedLines[lineItem.Position];

            // Use the first occurrence if multiple lines have the same SKU
            if (!skuToVariantId.ContainsKey(normalizedSku))
            {
                skuToVariantId[normalizedSku] = variantId;
            }
        }

        // Check which SKUs already have mappings
        string[] allSkus = skuToVariantId.Keys.ToArray();
        HashSet<string> existingMappedSkus = await _context.EntityMappings
            .Where(m => m.Platform == "Willaphant"
                     && m.Account == ""
                     && m.OwnerType == "ProductVariant"
                     && allSkus.Contains(m.ExternalId))
            .Select(m => m.ExternalId)
            .ToHashSetAsync(cancellationToken);

        // Insert new mappings for SKUs that don't already have one
        DateTimeOffset now = _timeProvider.GetUtcNow();

        foreach (var (sku, variantId) in skuToVariantId)
        {
            if (existingMappedSkus.Contains(sku))
            {
                continue;
            }

            var mapping = new EntityMapping
            {
                Id = _ids.NewId(),
                ConnectionId = Guid.Empty,  // No IntegrationConnection for email-based mappings
                Platform = "Willaphant",
                Account = "",  // Willaphant has no account structure
                ExternalId = sku,
                OwnerType = "ProductVariant",
                InternalId = variantId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            _context.EntityMappings.Add(mapping);
        }
    }

    /// <summary>
    /// Normalizes a SKU: trims whitespace and converts to uppercase.
    /// Returns null if the input is null or whitespace.
    /// </summary>
    private static string? NormalizeSku(string? sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return null;
        }

        return sku.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Checks if the exception is a unique constraint violation (SQL Server error 2627).
    /// </summary>
    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        return ex.InnerException is SqlException sqlEx && sqlEx.Number == 2627;
    }
}
