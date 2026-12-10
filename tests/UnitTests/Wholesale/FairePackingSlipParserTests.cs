using PenguinPlank.Infrastructure.Wholesale;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace PenguinPlank.UnitTests.Wholesale;

public sealed class FairePackingSlipParserTests
{
    [Fact]
    public void Parse_MultipageSlipWithMissingSku_RetainsEveryLine()
    {
        FaireSlip slip = FairePackingSlipParser.Parse(Slip(3));

        Assert.Equal("TEST123", slip.OrderNumber);
        Assert.Equal(new DateOnly(2026, 12, 2), slip.OrderDate);
        Assert.Equal(2, slip.Lines.Count);
        Assert.Null(slip.Lines[0].Sku);
        Assert.Equal("Cherry cutting board", slip.Lines[0].Description);
        Assert.Equal("BB-WAL-01", slip.Lines[1].Sku);
        Assert.Equal("Walnut bread board 8 x 12", slip.Lines[1].Description);
        Assert.Equal(2, slip.Lines[1].Quantity);
    }

    [Fact]
    public void Parse_ShipToBlock_ReadsTheRetailerName()
    {
        FaireSlip slip = FairePackingSlipParser.Parse(Slip(3, retailer: "Cedar & Pine Goods"));

        Assert.Equal("Cedar & Pine Goods", slip.RetailerName);
        Assert.Equal("TEST123", slip.OrderNumber);
    }

    [Fact]
    public void Parse_NoShipToBlock_HasNoRetailerName()
    {
        Assert.Null(FairePackingSlipParser.Parse(Slip(3)).RetailerName);
    }

    [Fact]
    public void Parse_QuantityDoesNotMatchTotal_RejectsEntireSlip()
    {
        Assert.Throws<InvalidDataException>(() => FairePackingSlipParser.Parse(Slip(4)));
    }

    [Fact]
    public void Parse_LineSubtotalDoesNotMatch_RejectsEntireSlip()
    {
        Assert.Throws<InvalidDataException>(() => FairePackingSlipParser.Parse(Slip(3, "$20.00")));
    }

    private static byte[] Slip(int totalQuantity, string subtotal = "$21.00", string? retailer = null)
    {
        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        var page = pdf.AddPage(612, 792);
        void Text(string text, double x, double y) => page.AddText(text, 10, new PdfPoint(x, y), font);

        Text("PACKING SLIP", 80, 740);
        Text("Order #", 80, 700);
        Text("TEST123", 80, 680);
        Text("Order Date", 80, 660);
        Text("Dec 2, 2026", 80, 640);
        Text("Ship Date", 80, 620);
        Text("Dec 10, 2026", 80, 600);
        if (retailer is not null)
        {
            Text("Ship To", 300, 700);
            Text(retailer, 300, 680);
            Text("12 Main St", 300, 660);
        }
        Text("SKU", 80, 550);
        Text("Item", 150, 550);
        Text("Qty.", 350, 550);
        Text("WSP", 380, 550);
        Text("Subtotal", 500, 550);
        Text("Cherry cutting board", 150, 520);
        Text("1", 355, 520);
        Text("$15.00", 380, 520);
        Text("$15.00", 500, 520);
        Text("SRP $30.00", 380, 505);
        Text("BB-WAL-01", 80, 480);
        Text("Walnut bread board", 150, 480);
        Text("2", 355, 480);
        Text("$10.50", 380, 480);
        Text(subtotal, 500, 480);
        Text("8 x 12", 150, 465);
        Text("SRP $20.00", 380, 465);
        Text("Item Subtotals", 80, 430);
        Text(totalQuantity.ToString(System.Globalization.CultureInfo.InvariantCulture), 355, 430);
        var review = pdf.AddPage(612, 792);
        review.AddText("Scan to write a review", 10, new PdfPoint(80, 700), font);
        return pdf.Build();
    }
}
