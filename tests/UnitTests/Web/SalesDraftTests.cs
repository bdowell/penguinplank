using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Contracts.Sales;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Sales;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Tests of the sale, return, and lookup input rules that do not need a rendered page (requirements 9, 10, 11).</summary>
public sealed class SalesDraftTests
{
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-111111111111");
    private static readonly Guid s_pieceId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid s_locationId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Theory]
    [InlineData("SKU-1\n", true)]
    [InlineData("SKU-1\r", true)]
    [InlineData("SKU-1\r\n", true)]
    [InlineData("SKU-1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTerminated_ScannerSuffix_DetectsCarriageReturnOrLineFeed(string? text, bool expected)
    {
        Assert.Equal(expected, LookupInput.IsTerminated(text));
    }

    [Theory]
    [InlineData("  SKU-1  ", "SKU-1")]
    [InlineData("SKU-1\r\n", "SKU-1")]
    [InlineData("\r\nSKU-1\r\n\r\n", "SKU-1")]
    [InlineData("SKU-1\nSKU-2\n", "SKU-1")]
    [InlineData("   ", null)]
    [InlineData("\r\n", null)]
    [InlineData(null, null)]
    public void ToQuery_RawText_ReturnsTrimmedFirstCode(string? text, string? expected)
    {
        Assert.Equal(expected, LookupInput.ToQuery(text));
    }

    [Fact]
    public void AddItem_SameVariantTwice_IncreasesQuantity()
    {
        var draft = new SaleDraft();

        bool first = draft.AddItem(Found());
        bool second = draft.AddItem(Found());

        Assert.True(first && second);
        Assert.Equal(2, Assert.Single(draft.Lines).Quantity);
    }

    [Fact]
    public void AddItem_SamePieceTwice_RejectsSecond()
    {
        var draft = new SaleDraft();

        bool first = draft.AddItem(Found(pieceId: s_pieceId));
        bool second = draft.AddItem(Found(pieceId: s_pieceId));

        Assert.True(first);
        Assert.False(second);
        Assert.Single(draft.Lines);
    }

    [Fact]
    public void AddItem_ArchivedOrNotFound_AddsNothing()
    {
        var draft = new SaleDraft();

        bool archived = draft.AddItem(Found(isArchived: true));
        bool missing = draft.AddItem(new ItemLookupResponse { Found = false });

        Assert.False(archived || missing);
        Assert.Empty(draft.Lines);
    }

    [Fact]
    public void Validate_NoLinesAndNoLocation_ListsBothProblems()
    {
        var draft = new SaleDraft { SaleDate = new DateOnly(2026, 3, 1) };

        IReadOnlyList<string> problems = draft.Validate();

        Assert.Contains("Add at least one item to the sale.", problems);
        Assert.Contains(problems, problem => problem.Contains("workshop could not be found", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_DiscountAboveLinePrice_IsRejected()
    {
        SaleDraft draft = ValidDraft();
        draft.Lines[0].Quantity = 2;
        draft.Lines[0].UnitPrice = 10m;
        draft.Lines[0].LineDiscount = 20.01m;

        Assert.Contains(draft.Validate(), problem => problem.Contains("discount cannot exceed", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_NegativeAmountsAndBadPayment_AreRejected()
    {
        SaleDraft draft = ValidDraft();
        draft.PaymentMethod = "4111111111111111";
        draft.Lines[0].UnitPrice = -1m;
        draft.Lines[0].Tax = -0.5m;

        IReadOnlyList<string> problems = draft.Validate();

        Assert.Contains(problems, problem => problem.Contains("Cash or Card", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("unit price", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("tax", StringComparison.Ordinal));
    }

    [Fact]
    public void ToContract_ValidDraft_CarriesTrimmedValues()
    {
        SaleDraft draft = ValidDraft();
        draft.Channel = " Event ";
        draft.PaymentMethod = "Card";

        SaleContract contract = draft.ToContract();

        Assert.Empty(draft.Validate());
        Assert.Equal("Event", contract.Channel);
        Assert.Equal(s_locationId, contract.LocationId);
        Assert.Null(contract.EventId);
        Assert.Equal("Card", contract.PaymentMethod);
        SaleLineContract line = Assert.Single(contract.Lines!);
        Assert.Equal((s_variantId, 1, 12.5m), (line.VariantId, line.Quantity, line.UnitPrice));
    }

    [Fact]
    public void Signature_ChangedPrice_Differs()
    {
        SaleDraft first = ValidDraft();
        SaleDraft second = ValidDraft();
        second.Lines[0].UnitPrice = 13m;

        Assert.NotEqual(first.Signature(), second.Signature());
        Assert.Equal(first.Signature(), ValidDraft().Signature());
    }

    [Fact]
    public void Validate_ReturnScrapWithoutReason_IsRejected()
    {
        var draft = new ReturnDraft { SaleLineId = Guid.NewGuid(), Quantity = 1, RefundAmount = 5m, Disposition = ReturnDraft.Scrap };

        Assert.Contains("A reason is required to scrap a returned item.", draft.Validate());
        draft.Reason = "Cracked";
        Assert.Empty(draft.Validate());
    }

    [Fact]
    public void Validate_ReturnRestockWithoutLocation_IsRejected()
    {
        var draft = new ReturnDraft { SaleLineId = Guid.NewGuid(), Quantity = 1, RefundAmount = 5m, Disposition = ReturnDraft.Restock };

        Assert.Contains(draft.Validate(), problem => problem.Contains("workshop could not be found", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ReturnDraft.Quarantine)]
    [InlineData(ReturnDraft.Scrap)]
    public void ToContract_NonRestock_OmitsLocation(string disposition)
    {
        var draft = new ReturnDraft
        {
            SaleLineId = Guid.NewGuid(),
            Quantity = 1,
            RefundAmount = 5m,
            Disposition = disposition,
            LocationId = s_locationId.ToString(),
            Reason = "Damaged",
        };

        Assert.Null(draft.ToContract().LocationId);
    }

    [Fact]
    public void Describe_InsufficientStock_LeadsWithPlainExplanationAndKeepsServerText()
    {
        var error = new ApiError(ApiErrorKind.Conflict, 409, "InsufficientStock", "Not enough stock", "Only 1 on hand.", "ref-1");

        string text = SalesMessages.Describe(error);

        Assert.StartsWith("There is not enough stock", text, StringComparison.Ordinal);
        Assert.Contains("Only 1 on hand.", text, StringComparison.Ordinal);
        Assert.Contains("ref-1", text, StringComparison.Ordinal);
    }

    private static SaleDraft ValidDraft()
    {
        var draft = new SaleDraft { SaleDate = new DateOnly(2026, 3, 1), LocationId = s_locationId.ToString() };
        draft.AddItem(Found());
        draft.Lines[0].UnitPrice = 12.5m;
        return draft;
    }

    private static ItemLookupResponse Found(Guid? pieceId = null, bool isArchived = false) => new()
    {
        Found = true,
        VariantId = s_variantId,
        PieceId = pieceId,
        Sku = "SKU-1",
        VariantName = "Plank",
        IsArchived = isArchived,
    };
}
