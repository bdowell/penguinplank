using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Emphasis;

namespace PenguinPlank.UnitTests.Web;

public sealed class PackingProgressTests
{
    [Fact]
    public void For_NoItems_ReturnsZeroPercentInfo()
    {
        PackingProgressModel progress = PackingProgress.For(Items(0, 0));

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

    [Fact]
    public void For_NoListLines_ReturnsZeroPercentInfo()
    {
        PackingProgressModel progress = PackingProgress.For(Lines(0, 0));

        Assert.Equal(new PackingProgressModel(0, 0, 0, Tone.Info, "0 of 0 checked off"), progress);
    }

    [Fact]
    public void For_SomeListLinesChecked_ReturnsRoundedPercentInfo()
    {
        PackingProgressModel progress = PackingProgress.For(Lines(2, 3));

        Assert.Equal(new PackingProgressModel(2, 3, 67, Tone.Info, "2 of 3 checked off"), progress);
    }

    [Fact]
    public void For_AllListLinesChecked_ReturnsFullPercentSuccess()
    {
        PackingProgressModel progress = PackingProgress.For(Lines(2, 2));

        Assert.Equal(new PackingProgressModel(2, 2, 100, Tone.Success, "2 of 2 checked off"), progress);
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

    private static List<PackingListLineResponse> Lines(int checkedCount, int total) =>
    [
        .. Enumerable.Range(0, total).Select(index => new PackingListLineResponse
        {
            ItemId = Guid.NewGuid(),
            Kind = "Product",
            PlannedQuantity = 1,
            AllocatedQuantity = 0,
            PackedQuantity = 0,
            IsChecked = index < checkedCount,
            ShortageQuantity = 0,
            IsMissingEquipment = false,
            IsUnfinishedProduct = false,
        }),
    ];
}
