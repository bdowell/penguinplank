using CsCheck;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.UnitTests.Web;

/// <summary>
/// Property 26 (requirements 14.2, 15.4, 16.4): <em>Create-form validation.</em> For any product,
/// variant, or piece draft, <c>Validate()</c> returns exactly one problem for each broken rule,
/// returns none for a draft that satisfies every rule, and <c>ToContract()</c> of a valid draft
/// trims text and treats blank optional text as absent. Pure draft test with no dependencies.
/// </summary>
public sealed class CatalogCreateDraftPropertyTests
{
    private const int Iterations = 1000;

    /// <summary>The number of independent variant rules the defect bitmask can break.</summary>
    private const int VariantRuleCount = 9;

    /// <summary>The number of independent piece rules the defect bitmask can break.</summary>
    private const int PieceRuleCount = 3;

    private static readonly Gen<string> s_genBlank = Gen.OneOfConst("", " ", "\t", "  \t ");

    private static readonly Gen<string> s_genPadding = Gen.OneOfConst(string.Empty, " ", "  \t");

    private static readonly Gen<string> s_genText = Gen.String[Gen.Char.AlphaNumeric, 1, 20];

    private static readonly Gen<decimal> s_genPositive = Gen.Int[1, 100000].Select(value => value / 100m);

    private static readonly Gen<Guid> s_genId = Gen.Guid.Where(id => id != Guid.Empty);

    /// <summary>A name longer than the limit once trimmed, with random surrounding whitespace.</summary>
    private static readonly Gen<string> s_genOverlongName =
        Gen.Select(Gen.Int[ProductDraft.MaximumNameLength + 1, ProductDraft.MaximumNameLength + 60], s_genPadding, s_genPadding)
            .Select((length, left, right) => left + new string('n', length) + right);

    /// <summary>A name at or under the limit once trimmed, with random surrounding whitespace.</summary>
    private static readonly Gen<string> s_genValidName =
        Gen.Select(Gen.Int[1, ProductDraft.MaximumNameLength], s_genPadding, s_genPadding)
            .Select((length, left, right) => left + new string('n', length) + right);

    [Fact]
    public void Validate_ProductDraft_ReportsExactlyTheBrokenNameRule()
    {
        Gen.Select(Gen.Int[0, 2], s_genBlank, s_genOverlongName, s_genValidName).Sample(
            (mode, blank, overlong, valid) =>
            {
                var draft = new ProductCreateDraft { Name = mode == 0 ? blank : mode == 1 ? overlong : valid };

                var problems = draft.Validate();

                Assert.Equal(mode == 2 ? 0 : 1, problems.Count);
            },
            iter: Iterations);
    }

    [Fact]
    public void ToContract_ValidProductDraft_TrimsTextAndOmitsBlankOptionalText()
    {
        Gen.Select(s_genText, s_genPadding, s_genBlank, s_genText).Sample(
            (name, padding, blank, description) =>
            {
                var draft = new ProductCreateDraft
                {
                    Name = padding + name + padding,
                    Category = blank,
                    PublicDescription = padding + description + padding,
                    InternalNotes = null,
                };

                Assert.Empty(draft.Validate());
                var contract = draft.ToContract();

                Assert.Equal(name, contract.Name);
                Assert.Null(contract.Category);
                Assert.Equal(description, contract.PublicDescription);
                Assert.Null(contract.InternalNotes);
            },
            iter: Iterations);
    }

    [Fact]
    public void Validate_VariantDraft_ReportsExactlyTheBrokenRules()
    {
        Gen.Select(Gen.Int[0, (1 << VariantRuleCount) - 1], s_genId, s_genBlank, s_genText, s_genPositive, s_genOverlongName).Sample(
            (defects, productId, blank, text, amount, overlongName) =>
            {
                bool Has(int bit) => (defects & (1 << bit)) != 0;
                var expected = new List<string>();
                var draft = new VariantCreateDraft
                {
                    ProductId = Has(0) ? null : productId,
                    Sku = Has(1) ? blank : text,
                    TrackingMode = Has(2) ? blank : "Serialized",
                    UnitOfMeasure = Has(3) ? blank : "each",
                    Name = Has(4) ? overlongName : null,
                    RetailPrice = Has(5) ? -amount : amount,
                    WholesalePrice = Has(6) ? -amount : null,
                };
                if (Has(7) || Has(8))
                {
                    draft.Length = Has(7) ? -amount : amount;
                    draft.DimensionUnit = Has(8) ? blank : "in";
                }

                AddIf(Has(0), "Product is required.", expected);
                AddIf(Has(4), $"Variant name must be {VariantCreateDraft.MaximumNameLength} characters or fewer.", expected);
                AddIf(Has(1), "SKU is required.", expected);
                AddIf(Has(2), "Tracking mode is required.", expected);
                AddIf(Has(3), "Unit of measure is required.", expected);
                AddIf(Has(5), "Retail price cannot be negative.", expected);
                AddIf(Has(6), "Wholesale price cannot be negative.", expected);
                AddIf(Has(8), "Choose a unit for the dimensions.", expected);
                AddIf(Has(7), "Dimensions must be greater than zero.", expected);

                var problems = draft.Validate();

                Assert.Equal(expected.Order(StringComparer.Ordinal), problems.Order(StringComparer.Ordinal));
            },
            iter: Iterations);
    }

    [Fact]
    public void ToContract_ValidVariantDraft_TrimsTextAndOmitsBlankOptionalText()
    {
        Gen.Select(s_genId, s_genText, s_genText, s_genPadding, s_genBlank, s_genPositive).Sample(
            (productId, sku, unit, padding, blank, amount) =>
            {
                var draft = new VariantCreateDraft
                {
                    ProductId = productId,
                    Sku = padding + sku + padding,
                    TrackingMode = padding + "Quantity" + padding,
                    UnitOfMeasure = padding + unit + padding,
                    Name = blank,
                    Barcode = blank,
                    Finish = padding + sku + padding,
                    RetailPrice = amount,
                    Width = amount,
                    DimensionUnit = padding + "in" + padding,
                };

                Assert.Empty(draft.Validate());
                var contract = draft.ToContract();

                Assert.Equal(productId, contract.ProductId);
                Assert.Equal(sku, contract.Sku);
                Assert.Equal("Quantity", contract.TrackingMode);
                Assert.Equal(unit, contract.UnitOfMeasure);
                Assert.Null(contract.Name);
                Assert.Null(contract.Barcode);
                Assert.Equal(sku, contract.Finish);
                Assert.Equal("in", contract.Dimensions?.Unit);
                Assert.Equal(amount, contract.Dimensions?.Width);
            },
            iter: Iterations);
    }

    [Fact]
    public void Validate_PieceDraft_ReportsExactlyTheBrokenRules()
    {
        Gen.Select(Gen.Int[0, (1 << PieceRuleCount) - 1], s_genId, s_genBlank, s_genPositive).Sample(
            (defects, variantId, blank, amount) =>
            {
                bool Has(int bit) => (defects & (1 << bit)) != 0;
                var expected = new List<string>();
                var draft = new PieceCreateDraft { VariantId = Has(0) ? null : variantId };
                if (Has(1) || Has(2))
                {
                    draft.Thickness = Has(1) ? -amount : amount;
                    draft.DimensionUnit = Has(2) ? blank : "cm";
                }

                AddIf(Has(0), "Variant is required.", expected);
                AddIf(Has(2), "Choose a unit for the dimensions.", expected);
                AddIf(Has(1), "Dimensions must be greater than zero.", expected);

                var problems = draft.Validate();

                Assert.Equal(expected.Order(StringComparer.Ordinal), problems.Order(StringComparer.Ordinal));
            },
            iter: Iterations);
    }

    [Fact]
    public void ToContract_ValidPieceDraft_TrimsTextAndOmitsBlankOptionalText()
    {
        Gen.Select(s_genId, s_genText, s_genPadding, s_genBlank).Sample(
            (variantId, code, padding, blank) =>
            {
                var draft = new PieceCreateDraft
                {
                    VariantId = variantId,
                    PieceCode = padding + code + padding,
                    Finish = blank,
                    Story = blank,
                };

                Assert.Empty(draft.Validate());
                var contract = draft.ToContract();

                Assert.Equal(variantId, contract.VariantId);
                Assert.Equal(code, contract.PieceCode);
                Assert.Null(contract.Finish);
                Assert.Null(contract.Story);
                Assert.Null(contract.Dimensions);
            },
            iter: Iterations);
    }

    private static void AddIf(bool condition, string problem, List<string> problems)
    {
        if (condition)
        {
            problems.Add(problem);
        }
    }
}
