using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.UnitTests.Inventory;

public sealed class SignedMovementTotalsTests
{
    [Fact]
    public void Net_MixedSignedComponents_ReturnsSignedSum()
    {
        var totals = new SignedMovementTotals(10, 5, 2, -7, -3, -1, -2, 4);

        Assert.Equal(8, totals.Net);
    }

    [Fact]
    public void Net_Empty_IsZero()
    {
        Assert.Equal(0, SignedMovementTotals.Empty.Net);
    }
}
