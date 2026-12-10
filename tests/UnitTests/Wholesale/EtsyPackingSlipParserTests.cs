using PenguinPlank.Domain.Wholesale;
using PenguinPlank.Infrastructure.Wholesale;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace PenguinPlank.UnitTests.Wholesale;

/// <summary>
/// Etsy packing slips, built to the layout of a real Etsy slip: the order details in a left column, and the items in a right
/// column with a bold listing title, lighter variation lines and "quantity x $price".
/// </summary>
public sealed class EtsyPackingSlipParserTests
{
    [Fact]
    public void Read_EtsySlip_ReadsTheOrderAndEachItemWithItsVariations()
    {
        PackingSlip slip = PackingSlipReader.Read(Slip(
            ("Handmade Hardwood Phone Stand, Portable", ["Cell Phone Dock"], ["Wood Type: Walnut Zebra Purple"], 1, "$34.00"),
            ("Walnut Bread Board", [], ["Size: 8 x 12", "Personalization: Smith"], 2, "$45.00")));

        Assert.Equal(OrderSource.Etsy, slip.Source);
        Assert.Equal("4271113729", slip.OrderNumber);
        Assert.Equal(new DateOnly(2026, 12, 8), slip.OrderDate);
        Assert.Equal(new DateOnly(2026, 12, 10), slip.ShipDate);
        Assert.Equal(2, slip.Lines.Count);
        Assert.Equal(new FaireSlipLine(null, "Handmade Hardwood Phone Stand, Portable Cell Phone Dock (Wood Type: Walnut Zebra Purple)", 1, 34.00m), slip.Lines[0]);
        Assert.Equal(new FaireSlipLine(null, "Walnut Bread Board (Size: 8 x 12; Personalization: Smith)", 2, 45.00m), slip.Lines[1]);
    }

    [Fact]
    public void Read_ItemTotalDoesNotAddUp_RejectsTheSlip()
    {
        byte[] pdf = Slip(itemTotal: "$99.00", items: ("Phone Stand", [], ["Wood Type: Walnut"], 1, "$34.00"));

        InvalidDataException rejected = Assert.Throws<InvalidDataException>(() => PackingSlipReader.Read(pdf));

        Assert.Contains("item total", rejected.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_TwoOrdersInOnePdf_RejectsAndAsksForOneSlipAtATime()
    {
        byte[] pdf = Slip(secondOrder: true, items: ("Phone Stand", [], [], 1, "$34.00"));

        InvalidDataException rejected = Assert.Throws<InvalidDataException>(() => PackingSlipReader.Read(pdf));

        Assert.Contains("one packing slip at a time", rejected.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_MissingShipByDate_RejectsTheSlip()
    {
        byte[] pdf = Slip(shipBy: null, items: ("Phone Stand", [], [], 1, "$34.00"));

        Assert.Throws<InvalidDataException>(() => PackingSlipReader.Read(pdf));
    }

    [Fact]
    public void Read_NotAPackingSlip_IsRejected()
    {
        var pdf = new PdfDocumentBuilder();
        PdfDocumentBuilder.AddedFont font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        pdf.AddPage(612, 792).AddText("BLACK FRIDAY + CYBER MONDAY", 10, new PdfPoint(80, 700), font);

        InvalidDataException rejected = Assert.Throws<InvalidDataException>(() => PackingSlipReader.Read(pdf.Build()));

        Assert.Contains("Faire or Etsy", rejected.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  Phone Stand  (Wood Type:   Walnut) ", "phone stand (wood type: walnut)")]
    [InlineData("PHONE STAND (Wood Type: Walnut)", "phone stand (wood type: walnut)")]
    public void ListingKey_IgnoresSpacingAndCase(string description, string key) =>
        Assert.Equal(key, EtsyListingKey.From(description));

    [Fact]
    public void ListingKey_BlankOrTooLong_HasNoKey()
    {
        Assert.Null(EtsyListingKey.From("   "));
        Assert.Null(EtsyListingKey.From(new string('a', EtsyListingKey.MaximumLength + 1)));
    }

    [Fact]
    public void ShopifyLink_EtsyOrder_IsRefusedButRemovingALinkIsAllowed()
    {
        Assert.True(OrderSourcePolicy.CheckShopifyLink(OrderSource.Etsy, "#1042").IsFailure);
        Assert.True(OrderSourcePolicy.CheckShopifyLink(OrderSource.Etsy, null).IsSuccess);
        Assert.True(OrderSourcePolicy.CheckShopifyLink(OrderSource.Faire, "#1042").IsSuccess);
    }

    private static byte[] Slip(
        params (string Title, string[] MoreTitle, string[] Variations, int Quantity, string Price)[] items) =>
        Slip(itemTotal: null, items: items);

    private static byte[] Slip(
        string? itemTotal = null,
        bool secondOrder = false,
        string? shipBy = "Dec 10, 2026",
        params (string Title, string[] MoreTitle, string[] Variations, int Quantity, string Price)[] items)
    {
        var pdf = new PdfDocumentBuilder();
        PdfDocumentBuilder.AddedFont regular = pdf.AddStandard14Font(Standard14Font.Helvetica);
        PdfDocumentBuilder.AddedFont bold = pdf.AddStandard14Font(Standard14Font.HelveticaBold);
        PdfPageBuilder page = pdf.AddPage(612, 792);
        void Text(string text, double x, double y, bool isBold = false) => page.AddText(text, 9, new PdfPoint(x, y), isBold ? bold : regular);

        Text("PenguinPlank", 90, 651, true);
        Text("penguinplank.etsy.com", 90, 633);
        Text($"{items.Sum(item => item.Quantity)} item{(items.Sum(item => item.Quantity) == 1 ? string.Empty : "s")}", 174, 588, true);
        Text("Ship to", 36, 585, true);
        Text("Marissa Ledesma", 36, 573);
        if (shipBy is not null)
        {
            Text("Scheduled to ship by", 36, 513, true);
            Text(shipBy, 36, 501);
        }

        Text("Order", 36, 393, true);
        Text("#4271113729", 36, 381);
        Text("Order date", 36, 357, true);
        Text("Dec 8, 2026", 36, 345);
        if (secondOrder)
        {
            Text("Order", 36, 300, true);
            Text("#4271113730", 36, 288);
        }

        double y = 555;
        decimal total = 0;
        foreach ((string title, string[] moreTitle, string[] variations, int quantity, string price) in items)
        {
            Text(title, 228, y, true);
            Text($"{quantity} x {price}", 500, y);
            total += quantity * decimal.Parse(price[1..], System.Globalization.CultureInfo.InvariantCulture);
            foreach (string line in moreTitle)
            {
                y -= 12;
                Text(line, 228, y, true);
            }

            foreach (string line in variations)
            {
                y -= 14;
                Text(line, 228, y);
            }

            y -= 24;
        }

        Text("Item total", 397, y);
        Text(itemTotal ?? "$" + total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), 520, y);
        Text("Shop discount - $6.80", 375, y - 17);
        Text("Order total $29.44", 390, y - 40, true);
        return pdf.Build();
    }
}
