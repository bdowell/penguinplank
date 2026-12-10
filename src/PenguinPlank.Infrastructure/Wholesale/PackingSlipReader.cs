using PenguinPlank.Domain.Wholesale;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>A packing slip of either marketplace, in the shape the order catalog stores.</summary>
/// <param name="Source">The marketplace.</param>
/// <param name="OrderNumber">The order number.</param>
/// <param name="OrderDate">The order date.</param>
/// <param name="ShipDate">The ship-by date.</param>
/// <param name="Lines">The lines: SKU when the slip has one, description, quantity and unit price.</param>
/// <param name="RetailerName">The retailer, when provided by the slip.</param>
public sealed record PackingSlip(OrderSource Source, string OrderNumber, DateOnly OrderDate, DateOnly ShipDate, IReadOnlyList<FaireSlipLine> Lines, string? RetailerName = null);

/// <summary>Reads a Faire or Etsy packing slip, telling them apart by their text.</summary>
public static class PackingSlipReader
{
    /// <summary>The largest PDF accepted.</summary>
    public const int MaximumBytes = 5_000_000;

    /// <summary>Reads the slip.</summary>
    /// <param name="bytes">The PDF.</param>
    /// <returns>The slip.</returns>
    /// <exception cref="InvalidDataException">The file is not a supported, complete packing slip.</exception>
    public static PackingSlip Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length is 0 or > MaximumBytes)
        {
            throw new InvalidDataException("The packing slip must be a PDF no larger than 5 MB.");
        }

        using (PdfDocument document = PdfDocument.Open(bytes))
        {
            string firstPage = document.NumberOfPages > 0 ? ContentOrderTextExtractor.GetText(document.GetPage(1)) : string.Empty;
            if (EtsyPackingSlipParser.IsEtsySlip(firstPage))
            {
                EtsySlip etsy = EtsyPackingSlipParser.Parse(document);
                return new PackingSlip(OrderSource.Etsy, etsy.OrderNumber, etsy.OrderDate, etsy.ShipDate,
                    [.. etsy.Lines.Select(line => new FaireSlipLine(null, line.Description, line.Quantity, line.UnitPrice))]);
            }

            if (!firstPage.Contains("PACKING SLIP", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The file is not a Faire or Etsy packing slip.");
            }
        }

        FaireSlip faire = FairePackingSlipParser.Parse(bytes);
        return new PackingSlip(OrderSource.Faire, faire.OrderNumber, faire.OrderDate, faire.ShipDate, faire.Lines, faire.RetailerName);
    }
}
