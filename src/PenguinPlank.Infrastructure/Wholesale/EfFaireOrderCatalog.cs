using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Persistence;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>Stores Faire and Etsy packing-slip orders without changing stock or Shopify.</summary>
public sealed partial class EfFaireOrderCatalog(
    PenguinPlankDbContext context,
    IIdentifierGenerator ids,
    TimeProvider clock,
    IConcurrentUpdateExecutor concurrency,
    IActorContextAccessor actorContext,
    ILogger<EfFaireOrderCatalog> logger) : IFaireOrderCatalog
{
    public async Task<IReadOnlyList<FaireOrderView>> ListAsync(CancellationToken cancellationToken)
    {
        var orders = await (
            from o in context.FaireOrders.AsNoTracking()
            from exclusion in context.ExcludedOrders
                .Where(e => e.FaireOrderId == o.Id)
                .DefaultIfEmpty()
            orderby o.OrderDate descending, o.OrderNumber
            select new { Order = o, IsExcluded = exclusion != null })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var lines = await (
            from line in context.FaireOrderLines.AsNoTracking()
            join variant in context.ProductVariants.AsNoTracking() on line.VariantId equals variant.Id into matches
            from variant in matches.DefaultIfEmpty()
            join product in context.Products.AsNoTracking() on variant.ProductId equals product.Id into products
            from product in products.DefaultIfEmpty()
            orderby line.Position
            select new { Line = line, Variant = variant, ProductName = product == null ? null : product.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        // Filtered to rows with a variant (and, below, to non-blank SKUs) before the ! reads.
        Guid[] variantIds = [.. lines.Where(row => row.Variant is not null).Select(row => row.Variant!.Id).Distinct()];
        (ILookup<Guid, string> variantWoods, ILookup<Guid, string> recipeWoods) = await LoadWoodsAsync(variantIds, cancellationToken).ConfigureAwait(false);
        Dictionary<string, (Guid Id, string Label)> bySku = await LoadVariantsBySkuAsync(
            [.. lines.Select(row => row.Line.Sku).Where(sku => !string.IsNullOrWhiteSpace(sku)).Select(sku => sku!.Trim())], cancellationToken).ConfigureAwait(false);
        return [.. orders.Select(orderRow => new FaireOrderView(orderRow.Order.Id, orderRow.Order.OrderNumber, orderRow.Order.OrderDate, orderRow.Order.ShipDate,
            [.. lines.Where(row => row.Line.FaireOrderId == orderRow.Order.Id).Select(row =>
            {
                (Guid Id, string Label)? skuVariant = row.Line.Sku is { } sku && bySku.TryGetValue(sku.Trim(), out var found) ? found : null;
                return new FaireOrderLineView(
                    row.Line.Id, row.Line.Sku, row.Line.Description, row.Line.Quantity, row.Line.UnitPrice, row.Line.VariantId,
                    row.Variant is null ? null : VariantLabel(row.Variant.Sku, row.Variant.Name),
                    ETag.Encode(row.Line.RowVersion),
                    row.Variant is null
                        ? null
                        : FaireLineDescription.Build(row.ProductName, [.. variantWoods[row.Variant.Id]], [.. recipeWoods[row.Variant.Id]]),
                    row.Variant?.Sku,
                    skuVariant?.Id,
                    skuVariant?.Label,
                    row.Line.MatchVerifiedAtUtc is not null);
            })],
            ETag.Encode(orderRow.Order.RowVersion),
            orderRow.Order.ShopifyOrderReference,
            orderRow.Order.ShippedAtUtc,
            orderRow.Order.RetailerName,
            orderRow.Order.RetailerNameSetManually,
            orderRow.Order.Source.ToString(),
            orderRow.IsExcluded))];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OrderDeadlineView>> ListOpenDeadlinesAsync(CancellationToken cancellationToken)
    {
        var rows = await context.FaireOrders.AsNoTracking()
            .Where(order => order.ShippedAtUtc == null)
            .OrderBy(order => order.ShipDate)
            .ThenBy(order => order.OrderNumber)
            .Select(order => new
            {
                order.Id,
                order.OrderNumber,
                order.Source,
                order.RetailerName,
                order.ShipDate,
                Units = context.FaireOrderLines.Where(line => line.FaireOrderId == order.Id).Sum(line => (int?)line.Quantity) ?? 0,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(row => new OrderDeadlineView(row.Id, row.Source.ToString(), row.OrderNumber, row.RetailerName, row.ShipDate, row.Units))];
    }

    /// <inheritdoc />
    public async Task<Result> SetRetailerNameAsync(Guid orderId, string? retailerName, string eTag, CancellationToken cancellationToken)
    {
        Result<string?> name = RetailerNamePolicy.Normalize(retailerName);
        if (name.IsFailure)
        {
            return Result.Failure(name.Error);
        }

        // A name entered by hand is kept by later imports; clearing it lets the next import fill it again.
        return await UpdateOrderAsync(orderId, eTag, order =>
        {
            order.RetailerName = name.Value;
            order.RetailerNameSetManually = name.Value is not null;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> VerifyLineMatchAsync(Guid lineId, string eTag, CancellationToken cancellationToken)
    {
        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the order before confirming the match.");
        }

        FaireOrderLine? line = await context.FaireOrderLines.SingleOrDefaultAsync(item => item.Id == lineId, cancellationToken).ConfigureAwait(false);
        if (line is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The order line no longer exists.");
        }

        if (line.VariantId is null)
        {
            return Result.Failure(ErrorCode.Validation, "Match the line to a catalog variant before confirming it.");
        }

        DateTimeOffset now = clock.GetUtcNow();
        line.MatchVerifiedAtUtc = now;
        line.UpdatedAtUtc = now;
        return await concurrency.ExecuteAsync(line, version, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> LinkShopifyOrderAsync(Guid orderId, string? shopifyOrderReference, string eTag, CancellationToken cancellationToken)
    {
        Result<string?> reference = ShopifyOrderReferencePolicy.Normalize(shopifyOrderReference);
        if (reference.IsFailure)
        {
            return Result.Failure(reference.Error);
        }

        OrderSource? source = await context.FaireOrders.AsNoTracking().Where(order => order.Id == orderId)
            .Select(order => (OrderSource?)order.Source).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (source is OrderSource known && OrderSourcePolicy.CheckShopifyLink(known, reference.Value) is { IsFailure: true } refused)
        {
            return refused;
        }

        return await UpdateOrderAsync(orderId, eTag, order => order.ShopifyOrderReference = reference.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<Result> SetShippedAsync(Guid orderId, bool shipped, string eTag, CancellationToken cancellationToken) =>
        UpdateOrderAsync(orderId, eTag, order => order.ShippedAtUtc = shipped ? order.ShippedAtUtc ?? clock.GetUtcNow() : null, cancellationToken);

    private static string VariantLabel(string sku, string? name) => sku + (name == null ? "" : " â€” " + name);

    private async Task<Result> UpdateOrderAsync(Guid orderId, string eTag, Action<FaireOrder> change, CancellationToken cancellationToken)
    {
        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the orders before changing this one.");
        }

        FaireOrder? order = await context.FaireOrders.SingleOrDefaultAsync(item => item.Id == orderId, cancellationToken).ConfigureAwait(false);
        if (order is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The order no longer exists.");
        }

        change(order);
        order.UpdatedAtUtc = clock.GetUtcNow();
        return await concurrency.ExecuteAsync(order, version, cancellationToken).ConfigureAwait(false);
    }

    // The active catalog variant that carries each slip SKU exactly, so a line matched elsewhere can be flagged.
    private async Task<Dictionary<string, (Guid Id, string Label)>> LoadVariantsBySkuAsync(string[] skus, CancellationToken cancellationToken)
    {
        string[] distinct = [.. skus.Distinct(StringComparer.OrdinalIgnoreCase)];
        if (distinct.Length == 0)
        {
            return new Dictionary<string, (Guid, string)>(StringComparer.OrdinalIgnoreCase);
        }

        var rows = await context.ProductVariants.AsNoTracking()
            .Where(variant => variant.ActiveFlag && distinct.Contains(variant.Sku))
            .Select(variant => new { variant.Id, variant.Sku, variant.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var bySku = new Dictionary<string, (Guid Id, string Label)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            bySku.TryAdd(row.Sku, (row.Id, VariantLabel(row.Sku, row.Name)));
        }

        return bySku;
    }

    // The woods set on each variant (largest share first) and, as a fallback, the woods its lumber recipe names.
    private async Task<(ILookup<Guid, string> VariantWoods, ILookup<Guid, string> RecipeWoods)> LoadWoodsAsync(
        Guid[] variantIds, CancellationToken cancellationToken)
    {
        if (variantIds.Length == 0)
        {
            return (Array.Empty<(Guid, string)>().ToLookup(item => item.Item1, item => item.Item2),
                Array.Empty<(Guid, string)>().ToLookup(item => item.Item1, item => item.Item2));
        }

        var variantRows = await (
            from wood in context.VariantWoods.AsNoTracking()
            join species in context.WoodSpecies.AsNoTracking() on wood.WoodSpeciesId equals species.Id
            where variantIds.Contains(wood.VariantId)
            orderby wood.Proportion descending, species.Name
            select new { wood.VariantId, species.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var recipeRows = await (
            from recipe in context.LumberRecipes.AsNoTracking()
            join part in context.LumberRecipeParts.AsNoTracking() on recipe.Id equals part.LumberRecipeId
            join strip in context.LumberRecipeStrips.AsNoTracking() on part.Id equals strip.LumberRecipePartId
            join species in context.WoodSpecies.AsNoTracking() on strip.WoodSpeciesId equals species.Id
            where variantIds.Contains(recipe.VariantId)
            select new { recipe.VariantId, species.Name })
            .Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return (variantRows.ToLookup(row => row.VariantId, row => row.Name),
            recipeRows.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToLookup(row => row.VariantId, row => row.Name));
    }

    public async Task<Result<FaireImportOutcome>> ImportAsync(byte[] pdf, bool replaceManualRetailerName, CancellationToken cancellationToken)
    {
        PackingSlip slip;
        try
        {
            slip = PackingSlipReader.Read(pdf);
        }
        catch (InvalidDataException exception)
        {
            return Result.Failure<FaireImportOutcome>(ErrorCode.ImportFileRejected, exception.Message);
        }
        catch (PdfDocumentFormatException)
        {
            return Result.Failure<FaireImportOutcome>(ErrorCode.ImportFileRejected, "The file is not a readable PDF.");
        }
        catch (PdfDocumentEncryptedException)
        {
            return Result.Failure<FaireImportOutcome>(ErrorCode.ImportFileRejected, "Password-protected PDFs cannot be imported.");
        }

        string? slipRetailer = RetailerNamePolicy.Normalize(slip.RetailerName) is { IsSuccess: true } normalized ? normalized.Value : null;
        DateTimeOffset now = clock.GetUtcNow();
        FaireOrder? existing = await context.FaireOrders.SingleOrDefaultAsync(order => order.Source == slip.Source && order.OrderNumber == slip.OrderNumber, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            if (slip.Source == OrderSource.Etsy)
            {
                return Result.Failure<FaireImportOutcome>(ErrorCode.ImportAlreadyApplied, "This Etsy order is already cataloged.");
            }

            // A reimport changes nothing but the retailer name, and keeps a name the owner corrected unless asked to replace it.
            if (!RetailerNamePolicy.ImportReplaces(slipRetailer, existing.RetailerName, existing.RetailerNameSetManually, replaceManualRetailerName))
            {
                return Result.Success(new FaireImportOutcome(existing.Id, AlreadyCataloged: true, RetailerNameUpdated: false));
            }

            existing.RetailerName = slipRetailer;
            existing.RetailerNameSetManually = false;
            existing.UpdatedAtUtc = now;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success(new FaireImportOutcome(existing.Id, AlreadyCataloged: true, RetailerNameUpdated: true));
        }

        // An Etsy slip has no SKU, so an Etsy line takes the catalog variant last chosen for the same listing and variations.
        Dictionary<string, Guid> remembered = slip.Source == OrderSource.Etsy
            ? await RememberedMatchesAsync(slip.Lines, cancellationToken).ConfigureAwait(false)
            : new Dictionary<string, Guid>(StringComparer.Ordinal);

        var order = new FaireOrder
        {
            Id = ids.NewId(),
            Source = slip.Source,
            OrderNumber = slip.OrderNumber,
            OrderDate = slip.OrderDate,
            ShipDate = slip.ShipDate,
            RetailerName = slipRetailer,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        context.FaireOrders.Add(order);
        for (int i = 0; i < slip.Lines.Count; i++)
        {
            FaireSlipLine line = slip.Lines[i];
            context.FaireOrderLines.Add(new FaireOrderLine
            {
                Id = ids.NewId(),
                FaireOrderId = order.Id,
                Position = i,
                Sku = line.Sku,
                Description = line.Description,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                VariantId = EtsyListingKey.From(line.Description) is string key && remembered.TryGetValue(key, out Guid variantId) ? variantId : null,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            context.ChangeTracker.Clear();
            return Result.Failure<FaireImportOutcome>(ErrorCode.ImportAlreadyApplied, $"This {slip.Source} order was cataloged at the same time.");
        }

        return Result.Success(new FaireImportOutcome(order.Id, AlreadyCataloged: false, RetailerNameUpdated: slipRetailer is not null));
    }

    public async Task<Result> MapLineAsync(Guid lineId, Guid variantId, string eTag, CancellationToken cancellationToken)
    {
        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the order before mapping the line.");
        }

        FaireOrderLine? line = await context.FaireOrderLines.SingleOrDefaultAsync(item => item.Id == lineId, cancellationToken).ConfigureAwait(false);
        if (line is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The order line no longer exists.");
        }

        ProductVariant? variant = await context.ProductVariants.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == variantId, cancellationToken).ConfigureAwait(false);
        if (variant is null || !variant.ActiveFlag)
        {
            return Result.Failure(ErrorCode.Validation, "Choose an active catalog variant.");
        }

        line.VariantId = variantId;
        await RememberEtsyMatchAsync(line, variantId, cancellationToken).ConfigureAwait(false);

        // A new match has not been confirmed yet, so a SKU difference shows again until the owner checks it.
        line.MatchVerifiedAtUtc = null;
        line.UpdatedAtUtc = clock.GetUtcNow();
        context.Entry(line).Property(item => item.UpdatedAtUtc).IsModified = true;
        return await concurrency.ExecuteAsync(line, version, cancellationToken).ConfigureAwait(false);
    }

    // The remembered variants of the slip's listings that are still active catalog variants.
    private async Task<Dictionary<string, Guid>> RememberedMatchesAsync(IReadOnlyList<FaireSlipLine> lines, CancellationToken cancellationToken)
    {
        string[] keys = [.. lines.Select(line => EtsyListingKey.From(line.Description)).OfType<string>().Distinct(StringComparer.Ordinal)];
        if (keys.Length == 0)
        {
            return new Dictionary<string, Guid>(StringComparer.Ordinal);
        }

        var rows = await (
            from match in context.EtsyListingMatches.AsNoTracking()
            join variant in context.ProductVariants.AsNoTracking() on match.VariantId equals variant.Id
            where keys.Contains(match.ListingKey) && variant.ActiveFlag
            select new { match.ListingKey, match.VariantId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(row => row.ListingKey, row => row.VariantId, StringComparer.Ordinal);
    }

    // Remembers an Etsy line's match for its listing, saved with the line, so later imports of the listing match on their own.
    private async Task RememberEtsyMatchAsync(FaireOrderLine line, Guid variantId, CancellationToken cancellationToken)
    {
        bool isEtsy = await context.FaireOrders.AsNoTracking()
            .AnyAsync(order => order.Id == line.FaireOrderId && order.Source == OrderSource.Etsy, cancellationToken).ConfigureAwait(false);
        if (!isEtsy || EtsyListingKey.From(line.Description) is not string key)
        {
            return;
        }

        DateTimeOffset now = clock.GetUtcNow();
        EtsyListingMatch? match = await context.EtsyListingMatches.SingleOrDefaultAsync(item => item.ListingKey == key, cancellationToken).ConfigureAwait(false);
        if (match is null)
        {
            context.EtsyListingMatches.Add(new EtsyListingMatch { Id = ids.NewId(), ListingKey = key, VariantId = variantId, CreatedAtUtc = now, UpdatedAtUtc = now });
        }
        else
        {
            match.VariantId = variantId;
            match.UpdatedAtUtc = now;
        }
    }

    public async Task<Result<OrderRemovalInfo>> GetRemovalInfoAsync(Guid orderId, CancellationToken cancellationToken)
    {
        // 1. Query order with lines by orderId (include ProductVariants for SKU/name)
        var orderData = await (
            from o in context.FaireOrders.AsNoTracking()
            where o.Id == orderId
            select new
            {
                Order = o,
                Lines = context.FaireOrderLines.AsNoTracking()
                    .Where(line => line.FaireOrderId == orderId)
                    .Select(line => new
                    {
                        line.VariantId,
                        line.Quantity,
                        Variant = context.ProductVariants.AsNoTracking()
                            .Where(v => v.Id == line.VariantId)
                            .Select(v => new { v.Id, v.Sku, v.Name })
                            .FirstOrDefault()
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        // 2. If not found, return ErrorCode.NotFound
        if (orderData is null)
        {
            return Result.Failure<OrderRemovalInfo>(ErrorCode.NotFound, "The order does not exist.");
        }

        FaireOrder order = orderData.Order;

        // 3 & 4. Check ProductionBatches for SourceOrderId (HasWorkshopHistory)
        bool hasWorkshopHistory = await context.Set<Domain.Production.ProductionBatch>()
            .AsNoTracking()
            .AnyAsync(batch => batch.SourceOrderId == orderId, cancellationToken).ConfigureAwait(false);

        // 5. Check ShippedAtUtc and ShopifyOrderReference (HasFulfillmentHistory)
        bool hasFulfillmentHistory = order.ShippedAtUtc is not null || order.ShopifyOrderReference is not null;

        // 6. Check ExcludedOrders for FaireOrderId (IsExcluded)
        bool isExcluded = await context.Set<ExcludedOrder>()
            .AsNoTracking()
            .AnyAsync(excluded => excluded.FaireOrderId == orderId, cancellationToken).ConfigureAwait(false);

        // 7. Calculate CanRemove = !HasWorkshopHistory && !HasFulfillmentHistory
        bool canRemove = !hasWorkshopHistory && !hasFulfillmentHistory;

        // 8. Calculate total units from order lines
        int totalUnits = orderData.Lines.Sum(line => line.Quantity);

        // 9. Build VariantImpact list by grouping lines by VariantId
        var variantImpacts = orderData.Lines
            .Where(line => line.VariantId.HasValue && line.Variant is not null)
            .GroupBy(line => line.VariantId!.Value)
            .Select(group =>
            {
                var firstVariant = group.First().Variant!;
                return new VariantImpact(
                    firstVariant.Id,
                    firstVariant.Sku,
                    firstVariant.Name ?? string.Empty,
                    group.Sum(line => line.Quantity));
            })
            .OrderBy(impact => impact.Sku)
            .ToList();

        // 10. Map OrderSource enum to string ("Faire", "Etsy", "Willaphant")
        string marketplace = order.Source.ToString();

        // 11. Return OrderRemovalInfo with all data
        return Result.Success(new OrderRemovalInfo(
            canRemove,
            hasWorkshopHistory,
            hasFulfillmentHistory,
            isExcluded,
            marketplace,
            order.OrderNumber,
            totalUnits,
            variantImpacts));
    }

    public async Task<Result<Guid>> RemoveOrderAsync(Guid orderId, string etag, bool excludeAfterRemoval, CancellationToken cancellationToken)
    {
        // 1. Verify ETag format
        if (!ETag.TryParse(etag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure<Guid>(ErrorCode.StaleVersion, "Reload the order before removing it.");
        }

        // Begin transaction for atomicity
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // 2. Load order by orderId with tracking
            FaireOrder? order = await context.FaireOrders
                .SingleOrDefaultAsync(item => item.Id == orderId, cancellationToken)
                .ConfigureAwait(false);

            // 3. If not found, return ErrorCode.NotFound
            if (order is null)
            {
                return Result.Failure<Guid>(ErrorCode.NotFound, "The order no longer exists.");
            }

            // 4. Verify ETag matches
            if (!ETag.Matches(version, order.RowVersion))
            {
                return Result.Failure<Guid>(ErrorCode.StaleVersion, "The order was modified by another user. Reload before removing it.");
            }

            // 5. Re-check removal eligibility (double-check for race conditions)
            var historyChecks = new List<string>();

            // Check ProductionBatches for SourceOrderId
            bool hasProductionBatches = await context.Set<Domain.Production.ProductionBatch>()
                .AsNoTracking()
                .AnyAsync(batch => batch.SourceOrderId == orderId, cancellationToken)
                .ConfigureAwait(false);
            if (hasProductionBatches)
            {
                historyChecks.Add("production batches reference this order");
            }

            // Check ShippedAtUtc IS NOT NULL
            if (order.ShippedAtUtc is not null)
            {
                historyChecks.Add("order has been marked as shipped");
            }

            // Check ShopifyOrderReference IS NOT NULL
            if (order.ShopifyOrderReference is not null)
            {
                historyChecks.Add("order is linked to Shopify order " + order.ShopifyOrderReference);
            }

            // 6. If ANY history exists, return ErrorCode.Validation with detailed message
            if (historyChecks.Count > 0)
            {
                string reasons = string.Join("; ", historyChecks);
                return Result.Failure<Guid>(ErrorCode.Validation, $"Cannot remove order: {reasons}.");
            }

            DateTimeOffset now = clock.GetUtcNow();

            // 7. If excludeAfterRemoval is true, create ExcludedOrder and keep the order
            if (excludeAfterRemoval)
            {
                // Get current user ID from actorContext
                ActorContext? actor = actorContext.Current;
                if (actor is null)
                {
                    return Result.Failure<Guid>(ErrorCode.Forbidden, "No authenticated actor is available.");
                }

                var excludedOrder = new ExcludedOrder
                {
                    Id = ids.NewId(),
                    FaireOrderId = orderId,
                    ExcludedAtUtc = now,
                    ExcludedByUserId = actor.UserId,
                    Reason = "Excluded during removal",
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                };
                context.Set<ExcludedOrder>().Add(excludedOrder);
                
                // Do NOT delete the order when excluding - it stays in the database
                // Save changes to create the exclusion record
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                
                LogOrderRemoved(orderId, order.OrderNumber, excluded: true);
                return Result.Success(orderId);
            }

            // 8. Load and remove all FaireOrderLines (only when removing without exclusion)
            var lines = await context.FaireOrderLines
                .Where(line => line.FaireOrderId == orderId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            context.FaireOrderLines.RemoveRange(lines);

            // 9. Remove FaireOrder (only when removing without exclusion)
            context.FaireOrders.Remove(order);

            // 10. Save changes
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            // 11. Commit transaction
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

            // 12. Log structured removal event
            LogOrderRemoved(orderId, order.OrderNumber, excluded: excludeAfterRemoval);

            // 13. Return Result.Success(orderId)
            return Result.Success(orderId);
        }
        catch (Exception)
        {
            // Rollback transaction on exception (happens automatically with using block, but explicit is clearer)
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<Result<Guid>> ExcludeOrderAsync(Guid orderId, string etag, string? reason, CancellationToken cancellationToken)
    {
        // 1. Verify ETag format
        if (!ETag.TryParse(etag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure<Guid>(ErrorCode.StaleVersion, "Reload the order before excluding it.");
        }

        // 2. Load order by orderId with tracking enabled
        FaireOrder? order = await context.FaireOrders
            .SingleOrDefaultAsync(item => item.Id == orderId, cancellationToken)
            .ConfigureAwait(false);

        // 3. If not found, return ErrorCode.NotFound
        if (order is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The order no longer exists.");
        }

        // 4. Verify ETag matches for concurrency control
        if (!ETag.Matches(version, order.RowVersion))
        {
            return Result.Failure<Guid>(ErrorCode.StaleVersion, "The order was modified by another user. Reload before excluding it.");
        }

        // 5. Check if order is already excluded
        bool alreadyExcluded = await context.Set<ExcludedOrder>()
            .AsNoTracking()
            .AnyAsync(excluded => excluded.FaireOrderId == orderId, cancellationToken)
            .ConfigureAwait(false);

        // 6. If already excluded, return ErrorCode.Validation with message
        if (alreadyExcluded)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "This order is already excluded.");
        }

        // 7. Get current user ID from actorContext
        ActorContext? actor = actorContext.Current;
        if (actor is null)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "No authenticated actor is available.");
        }

        // 8. Create new ExcludedOrder entity
        DateTimeOffset now = clock.GetUtcNow();
        var excludedOrder = new ExcludedOrder
        {
            Id = ids.NewId(),
            FaireOrderId = orderId,
            ExcludedAtUtc = now,
            ExcludedByUserId = actor.UserId,
            Reason = reason,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        // 9. Add ExcludedOrder to context
        context.Set<ExcludedOrder>().Add(excludedOrder);

        // 10. Update order timestamp
        order.UpdatedAtUtc = now;

        // 11. Save changes
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // 12. Log structured exclusion event
        LogOrderExcluded(orderId, order.OrderNumber, reason);

        // 13. Return Result.Success(orderId)
        return Result.Success(orderId);
    }

    public async Task<Result<Guid>> RestoreOrderAsync(Guid orderId, string etag, CancellationToken cancellationToken)
    {
        // 1. Verify ETag format
        if (!ETag.TryParse(etag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure<Guid>(ErrorCode.StaleVersion, "Reload the order before restoring it.");
        }

        // 2. Load order by orderId (no tracking needed, just for validation)
        FaireOrder? order = await context.FaireOrders
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == orderId, cancellationToken)
            .ConfigureAwait(false);

        // 3. If not found, return ErrorCode.NotFound
        if (order is null)
        {
            return Result.Failure<Guid>(ErrorCode.NotFound, "The order no longer exists.");
        }

        // 4. Verify ETag matches for concurrency control
        if (!ETag.Matches(version, order.RowVersion))
        {
            return Result.Failure<Guid>(ErrorCode.StaleVersion, "The order was modified by another user. Reload before restoring it.");
        }

        // 5. Find ExcludedOrder by FaireOrderId
        ExcludedOrder? excludedOrder = await context.Set<ExcludedOrder>()
            .SingleOrDefaultAsync(excluded => excluded.FaireOrderId == orderId, cancellationToken)
            .ConfigureAwait(false);

        // 6. If not found (order not excluded), return ErrorCode.Validation with message
        if (excludedOrder is null)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "This order is not excluded.");
        }

        // 7. Remove ExcludedOrder from context
        context.Set<ExcludedOrder>().Remove(excludedOrder);

        // 8. Save changes
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // 9. Log structured restoration event
        LogOrderRestored(orderId, order.OrderNumber);

        // 10. Return Result.Success(orderId)
        return Result.Success(orderId);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Order excluded: OrderId={OrderId}, OrderNumber={OrderNumber}, Reason={Reason}")]
    private partial void LogOrderExcluded(Guid orderId, string orderNumber, string? reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order restored: OrderId={OrderId}, OrderNumber={OrderNumber}")]
    private partial void LogOrderRestored(Guid orderId, string orderNumber);

    [LoggerMessage(Level = LogLevel.Information, Message = "Order removed: OrderId={OrderId}, OrderNumber={OrderNumber}, Excluded={Excluded}")]
    private partial void LogOrderRemoved(Guid orderId, string orderNumber, bool excluded);
}
