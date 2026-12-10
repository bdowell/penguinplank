using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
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
public sealed class EfFaireOrderCatalog(
    PenguinPlankDbContext context, IIdentifierGenerator ids, TimeProvider clock, IConcurrentUpdateExecutor concurrency) : IFaireOrderCatalog
{
    public async Task<IReadOnlyList<FaireOrderView>> ListAsync(CancellationToken cancellationToken)
    {
        List<FaireOrder> orders = await context.FaireOrders.AsNoTracking().OrderByDescending(order => order.OrderDate)
            .ThenBy(order => order.OrderNumber).ToListAsync(cancellationToken).ConfigureAwait(false);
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
        return [.. orders.Select(order => new FaireOrderView(order.Id, order.OrderNumber, order.OrderDate, order.ShipDate,
            [.. lines.Where(row => row.Line.FaireOrderId == order.Id).Select(row =>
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
            ETag.Encode(order.RowVersion),
            order.ShopifyOrderReference,
            order.ShippedAtUtc,
            order.RetailerName,
            order.RetailerNameSetManually,
            order.Source.ToString()))];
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

    private static string VariantLabel(string sku, string? name) => sku + (name == null ? "" : " — " + name);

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
}
