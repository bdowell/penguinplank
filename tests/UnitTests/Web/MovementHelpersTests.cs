using System.Globalization;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Emphasis;
using PenguinPlank.Web.Stock;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the Movements view helpers (requirements 4.1 and 4.2).</summary>
public sealed class MovementHelpersTests
{
    private static readonly Guid s_workshopId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_otherId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Theory]
    [InlineData("Receipt", "Receipt", Tone.Success)]
    [InlineData("Return", "Return", Tone.Success)]
    [InlineData("Sale", "Sale", Tone.Info)]
    [InlineData("Transfer", "Transfer", Tone.Neutral)]
    [InlineData("Damage", "Damage", Tone.Warning)]
    [InlineData("Donation", "Donation", Tone.Warning)]
    [InlineData("Correction", "Correction", Tone.Neutral)]
    [InlineData(" receipt ", "Receipt", Tone.Success)]
    public void For_KnownType_ReturnsItsBadge(string type, string text, Tone tone)
    {
        Assert.Equal(new StatusBadgeModel(text, tone), MovementTypeTone.For(type));
    }

    [Fact]
    public void For_UnknownType_IsNeutralWithTheRawText()
    {
        Assert.Equal(new StatusBadgeModel("Recount", Tone.Neutral), MovementTypeTone.For(" Recount "));
        Assert.Equal(new StatusBadgeModel(MovementTypeTone.UnknownText, Tone.Neutral), MovementTypeTone.For(" "));
    }

    [Theory]
    [InlineData("Receipt", false, true, 3)]
    [InlineData("Return", false, true, 3)]
    [InlineData("Sale", true, false, -3)]
    [InlineData("Damage", true, false, -3)]
    [InlineData("Donation", true, false, -3)]
    public void For_OneSidedMovementAtTheWorkshop_SignsByDirection(
        string type, bool fromWorkshop, bool toWorkshop, int expected)
    {
        InventoryMovementResponse movement = Movement(type, fromWorkshop ? s_workshopId : null, toWorkshop ? s_workshopId : null, 3);

        Assert.Equal(expected, MovementLineSign.For(movement, movement.Lines[0], s_workshopId));
    }

    [Fact]
    public void For_TransferIntoTheWorkshop_IsPositive()
    {
        InventoryMovementResponse movement = Movement("Transfer", s_otherId, s_workshopId, 2);

        Assert.Equal(2, MovementLineSign.For(movement, movement.Lines[0], s_workshopId));
    }

    [Fact]
    public void For_TransferOutOfTheWorkshop_IsNegative()
    {
        InventoryMovementResponse movement = Movement("Transfer", s_workshopId, s_otherId, 2);

        Assert.Equal(-2, MovementLineSign.For(movement, movement.Lines[0], s_workshopId));
    }

    [Fact]
    public void For_NegativeCorrection_IsNegative()
    {
        // A decrease is stored with a positive line quantity and only the source set.
        InventoryMovementResponse movement = Movement("Correction", s_workshopId, null, 4);

        Assert.Equal(-4, MovementLineSign.For(movement, movement.Lines[0], s_workshopId));
    }

    [Fact]
    public void For_PositiveCorrection_IsPositive()
    {
        // An increase is stored with a positive line quantity and only the destination set.
        InventoryMovementResponse movement = Movement("Correction", null, s_workshopId, 4);

        Assert.Equal(4, MovementLineSign.For(movement, movement.Lines[0], s_workshopId));
    }

    [Fact]
    public void For_WorkshopNotKnown_SignsByTheMovementsOwnDirection()
    {
        InventoryMovementResponse damage = Movement("Damage", s_workshopId, null, 1);
        InventoryMovementResponse receipt = Movement("Receipt", null, s_workshopId, 1);

        Assert.Equal(-1, MovementLineSign.For(damage, damage.Lines[0], Guid.Empty));
        Assert.Equal(1, MovementLineSign.For(receipt, receipt.Lines[0], Guid.Empty));
    }

    [Theory]
    [InlineData(3, "+3", "added 3", MovementLineText.AddedClass)]
    [InlineData(-2, "\u22122", "removed 2", MovementLineText.RemovedClass)]
    [InlineData(0, "0", "no change", MovementLineText.UnchangedClass)]
    [InlineData(int.MinValue, "\u22122,147,483,648", "removed 2,147,483,648", MovementLineText.RemovedClass)]
    public void QuantityText_SignedQuantity_UsesSignWordsAndColour(int signedQuantity, string text, string words, string toneClass)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            Assert.Equal(text, MovementLineText.QuantityText(signedQuantity));
            Assert.Equal(words, MovementLineText.AccessibleText(signedQuantity));
            Assert.Equal(toneClass, MovementLineText.ToneClass(signedQuantity));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Build_KnownVariant_NamesProductVariantAndSku()
    {
        VariantResponse variant = Variant("SKU-1", "Plank");
        InventoryMovementResponse movement = Movement("Damage", s_workshopId, null, 2, variant.VariantId);

        MovementLineModel line = MovementLineText.Build(
            movement, movement.Lines[0], ById(variant), [variant], new Dictionary<Guid, string> { [variant.ProductId] = " Serving board " }, s_workshopId);

        Assert.Equal(
            new MovementLineModel(true, "Serving board", "Plank", "SKU-1", -2, "\u22122", "removed 2", MovementLineText.RemovedClass),
            line);
    }

    [Fact]
    public void Build_UnnamedVariantOfUnknownProduct_UsesDefaultAndTheSku()
    {
        VariantResponse variant = Variant("SKU-2", null);
        InventoryMovementResponse movement = Movement("Receipt", null, s_workshopId, 1, variant.VariantId);

        MovementLineModel line = MovementLineText.Build(
            movement, movement.Lines[0], ById(variant), [variant], new Dictionary<Guid, string>(), s_workshopId);

        Assert.Equal(("SKU-2", VariantNameText.DefaultName, "SKU-2"), (line.ProductName, line.VariantName, line.Sku));
    }

    [Fact]
    public void Build_UnknownVariant_FallsBackToTheVariantLabel()
    {
        InventoryMovementResponse movement = Movement("Receipt", null, s_workshopId, 1);
        Guid variantId = movement.Lines[0].VariantId;

        MovementLineModel line = MovementLineText.Build(
            movement, movement.Lines[0], new Dictionary<Guid, VariantResponse>(), [], new Dictionary<Guid, string>(), s_workshopId);

        Assert.False(line.IsKnownVariant);
        Assert.Equal(StockMessages.VariantLabel(variantId, []), line.ProductName);
        Assert.Equal((string.Empty, string.Empty), (line.VariantName, line.Sku));
    }

    [Theory]
    [InlineData(2026, 12, 12, 22, 44, "Sat 12 Dec 2026, 14:44")]
    [InlineData(2026, 7, 1, 2, 5, "Tue 30 Jun 2026, 19:05")]
    public void Format_Instant_IsShownInTheBusinessTimeZone(int year, int month, int day, int hour, int minute, string expected)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            Assert.Equal(expected, MovementDateText.Format(new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Format_UnknownZone_ShowsUtcAndSaysSo()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            Assert.Equal(
                "Sat 12 Dec 2026, 22:44 UTC",
                MovementDateText.Format(new DateTimeOffset(2026, 12, 12, 22, 44, 0, TimeSpan.Zero), "Not/AZone"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static Dictionary<Guid, VariantResponse> ById(VariantResponse variant) => new() { [variant.VariantId] = variant };

    private static VariantResponse Variant(string sku, string? name) => new()
    {
        VariantId = Guid.NewGuid(),
        ProductId = Guid.NewGuid(),
        Sku = sku,
        Name = name,
        TrackingMode = "Quantity",
        UnitOfMeasure = "each",
        Currency = "USD",
        IsActive = true,
        ETag = "v1",
    };

    private static InventoryMovementResponse Movement(string type, Guid? sourceId, Guid? destinationId, int quantity, Guid? variantId = null) => new()
    {
        MovementId = Guid.NewGuid(),
        MovementType = type,
        MovementDate = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero),
        SourceLocationId = sourceId,
        DestinationLocationId = destinationId,
        Lines = [new InventoryMovementLineResponse { LineId = Guid.NewGuid(), VariantId = variantId ?? Guid.NewGuid(), Quantity = quantity }],
    };
}
