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

/// <summary>Stores Faire packing-slip orders without changing stock.</summary>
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
            orderby line.Position
            select new { Line = line, Variant = variant })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. orders.Select(order => new FaireOrderView(order.Id, order.OrderNumber, order.OrderDate, order.ShipDate,
            [.. lines.Where(row => row.Line.FaireOrderId == order.Id).Select(row => new FaireOrderLineView(
                row.Line.Id, row.Line.Sku, row.Line.Description, row.Line.Quantity, row.Line.UnitPrice, row.Line.VariantId,
                row.Variant is null ? null : row.Variant.Sku + (row.Variant.Name == null ? "" : " — " + row.Variant.Name),
                ETag.Encode(row.Line.RowVersion)))]))];
    }

    public async Task<Result<Guid>> ImportAsync(byte[] pdf, CancellationToken cancellationToken)
    {
        FaireSlip slip;
        try
        {
            slip = FairePackingSlipParser.Parse(pdf);
        }
        catch (InvalidDataException exception)
        {
            return Result.Failure<Guid>(ErrorCode.ImportFileRejected, exception.Message);
        }
        catch (PdfDocumentFormatException)
        {
            return Result.Failure<Guid>(ErrorCode.ImportFileRejected, "The file is not a readable PDF.");
        }
        catch (PdfDocumentEncryptedException)
        {
            return Result.Failure<Guid>(ErrorCode.ImportFileRejected, "Password-protected PDFs cannot be imported.");
        }

        if (await context.FaireOrders.AnyAsync(order => order.OrderNumber == slip.OrderNumber, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure<Guid>(ErrorCode.ImportAlreadyApplied, "This Faire order is already cataloged.");
        }

        DateTimeOffset now = clock.GetUtcNow();
        var order = new FaireOrder
        {
            Id = ids.NewId(),
            OrderNumber = slip.OrderNumber,
            OrderDate = slip.OrderDate,
            ShipDate = slip.ShipDate,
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
            return Result.Failure<Guid>(ErrorCode.ImportAlreadyApplied, "This Faire order is already cataloged.");
        }

        return Result.Success(order.Id);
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
        line.UpdatedAtUtc = clock.GetUtcNow();
        context.Entry(line).Property(item => item.UpdatedAtUtc).IsModified = true;
        return await concurrency.ExecuteAsync(line, version, cancellationToken).ConfigureAwait(false);
    }
}
