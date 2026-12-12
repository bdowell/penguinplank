using PenguinPlank.Contracts.Inventory;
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

    private static InventoryMovementResponse Movement(string type, Guid? sourceId, Guid? destinationId, int quantity) => new()
    {
        MovementId = Guid.NewGuid(),
        MovementType = type,
        MovementDate = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero),
        SourceLocationId = sourceId,
        DestinationLocationId = destinationId,
        Lines = [new InventoryMovementLineResponse { LineId = Guid.NewGuid(), VariantId = Guid.NewGuid(), Quantity = quantity }],
    };
}
