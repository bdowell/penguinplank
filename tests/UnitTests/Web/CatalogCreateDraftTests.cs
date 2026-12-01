using PenguinPlank.Web.Catalog;

namespace PenguinPlank.UnitTests.Web;

public sealed class CatalogCreateDraftTests
{
    private static readonly Guid s_id = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void Validate_EmptyProductDraft_ReportsMissingName()
    {
        Assert.Equal(["Name is required."], new ProductCreateDraft().Validate());
    }

    [Fact]
    public void Validate_OverlongProductName_ReportsLength()
    {
        var draft = new ProductCreateDraft { Name = new string('a', ProductDraft.MaximumNameLength + 1) };

        Assert.Single(draft.Validate());
    }

    [Fact]
    public void ToContract_ProductWithBlankOptionalText_TrimsAndOmitsBlanks()
    {
        var draft = new ProductCreateDraft { Name = "  Plank ", Category = "  ", PublicDescription = " d " };

        var contract = draft.ToContract();

        Assert.Equal("Plank", contract.Name);
        Assert.Null(contract.Category);
        Assert.Equal("d", contract.PublicDescription);
    }

    [Fact]
    public void Validate_EmptyVariantDraft_ReportsEveryRequiredProblem()
    {
        var problems = new VariantCreateDraft().Validate();

        Assert.Contains("Product is required.", problems);
        Assert.Contains("SKU is required.", problems);
        Assert.Contains("Tracking mode is required.", problems);
        Assert.Contains("Unit of measure is required.", problems);
    }

    [Fact]
    public void FirstInvalidField_VariantDraft_ReturnsFirstFieldInFormOrder()
    {
        var draft = new VariantCreateDraft();
        Assert.Equal(VariantCreateField.Product, draft.FirstInvalidField());

        draft.ProductId = s_id;
        Assert.Equal(VariantCreateField.Sku, draft.FirstInvalidField());

        draft.Sku = "S";
        Assert.Equal(VariantCreateField.TrackingMode, draft.FirstInvalidField());

        draft.TrackingMode = "Quantity";
        draft.UnitOfMeasure = "each";
        Assert.Null(draft.FirstInvalidField());

        draft.Length = 2m;
        Assert.Equal(VariantCreateField.Dimensions, draft.FirstInvalidField());
    }

    [Fact]
    public void Validate_VariantWithInvalidValues_ReportsEachProblem()
    {
        var draft = new VariantCreateDraft
        {
            ProductId = s_id,
            Sku = "S",
            TrackingMode = "Quantity",
            UnitOfMeasure = "each",
            Name = new string('n', VariantCreateDraft.MaximumNameLength + 1),
            RetailPrice = -1m,
            WholesalePrice = -1m,
            Length = -2m,
        };

        var problems = draft.Validate();

        Assert.Contains("Retail price cannot be negative.", problems);
        Assert.Contains("Wholesale price cannot be negative.", problems);
        Assert.Contains("Choose a unit for the dimensions.", problems);
        Assert.Contains("Dimensions must be greater than zero.", problems);
        Assert.Equal(5, problems.Count);
    }

    [Fact]
    public void ToContract_ValidVariant_TrimsTextAndTreatsBlankAsAbsent()
    {
        var draft = new VariantCreateDraft
        {
            ProductId = s_id,
            Sku = " SKU-1 ",
            TrackingMode = "Serialized",
            UnitOfMeasure = " each ",
            Name = "  ",
            Barcode = " 123 ",
            Width = 2m,
            DimensionUnit = " in ",
        };

        Assert.Empty(draft.Validate());
        var contract = draft.ToContract();

        Assert.Equal("SKU-1", contract.Sku);
        Assert.Equal("each", contract.UnitOfMeasure);
        Assert.Null(contract.Name);
        Assert.Equal("123", contract.Barcode);
        Assert.Equal("in", contract.Dimensions?.Unit);
    }

    [Fact]
    public void Validate_PieceWithoutVariantOrDimensionUnit_ReportsBoth()
    {
        var problems = new PieceCreateDraft { Length = 3m }.Validate();

        Assert.Contains("Variant is required.", problems);
        Assert.Contains("Choose a unit for the dimensions.", problems);
    }

    [Fact]
    public void ToContract_ValidPiece_TrimsTextAndTreatsBlankAsAbsent()
    {
        var draft = new PieceCreateDraft { VariantId = s_id, PieceCode = " P1 ", Story = " ", Finish = "oil" };

        var contract = draft.ToContract();

        Assert.Equal(s_id, contract.VariantId);
        Assert.Equal("P1", contract.PieceCode);
        Assert.Null(contract.Story);
        Assert.Null(contract.Dimensions);
    }

    [Fact]
    public void ToContract_InvalidDrafts_Throw()
    {
        Assert.Throws<InvalidOperationException>(() => new VariantCreateDraft().ToContract());
        Assert.Throws<InvalidOperationException>(() => new PieceCreateDraft().ToContract());
    }
}
