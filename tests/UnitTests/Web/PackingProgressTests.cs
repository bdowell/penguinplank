using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class PackingProgressTests
{
    [Fact]
    public void For_NoItems_ReturnsZeroPercentInfo()
    {
        PackingProgressModel progress = PackingProgress.For([]);

        Assert.Equal(new PackingProgressModel(0, 0, 0, Tone.Info, "0 of 0 checked off"), progress);
    }

    [Theory]
    [InlineData(1, 3, 33)]
    [InlineData(2, 3, 67)]
    [InlineData(1, 8, 13)]
    public void For_SomeChecked_ReturnsRoundedPercentInfo(int checkedCount, int total, int expectedPercent)
    {
        PackingProgressModel progress = PackingProgress.For(Items(checkedCount, total));

        Assert.Equal(checkedCount, progress.Checked);
        Assert.Equal(total, progress.Total);
        Assert.Equal(expectedPercent, progress.Percent);
        Assert.Equal(Tone.Info, progress.Tone);
        Assert.Equal($"{checkedCount} of {total} checked off", progress.Text);
    }

    [Fact]
    public void For_AllChecked_ReturnsFullPercentSuccess()
    {
        PackingProgressModel progress = PackingProgress.For(Items(3, 3));

        Assert.Equal(new PackingProgressModel(3, 3, 100, Tone.Success, "3 of 3 checked off"), progress);
    }

    private static List<EventPackingItemResponse> Items(int checkedCount, int total) =>
    [
        .. Enumerable.Range(0, total).Select(index => new EventPackingItemResponse
        {
            ItemId = Guid.NewGuid(),
            Kind = "Product",
            PlannedQuantity = 1,
            ActualQuantity = 0,
            IsChecked = index < checkedCount,
            ETag = "\"1\"",
        }),
    ];
}
