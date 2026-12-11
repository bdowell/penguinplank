using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class PackingToneTests
{
    [Fact]
    public void ForQuantity_Equipment_ReturnsNull()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Equipment", planned: 2, actual: 0));

        Assert.Null(badge);
    }

    [Fact]
    public void ForQuantity_ProductWithUnitsLeft_ReturnsWarningWithRemaining()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Product", planned: 5, actual: 2));

        Assert.Equal(new StatusBadgeModel("3 left to pack", Tone.Warning), badge);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(4, 6)]
    public void ForQuantity_ProductNothingLeft_ReturnsFullyPacked(int planned, int actual)
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Product", planned, actual));

        Assert.Equal(new StatusBadgeModel("Fully packed", Tone.Success), badge);
    }

    [Fact]
    public void ForQuantity_ConsumableWithUnitsLeft_ReturnsWarningWithRemaining()
    {
        StatusBadgeModel? badge = PackingTone.ForQuantity(Item("Consumable", planned: 10, actual: 9));

        Assert.Equal(new StatusBadgeModel("1 left to pack", Tone.Warning), badge);
    }

    private static EventPackingItemResponse Item(string kind, int planned, int actual) => new()
    {
        ItemId = Guid.NewGuid(),
        Kind = kind,
        PlannedQuantity = planned,
        ActualQuantity = actual,
        IsChecked = false,
        ETag = "\"1\"",
    };
}
