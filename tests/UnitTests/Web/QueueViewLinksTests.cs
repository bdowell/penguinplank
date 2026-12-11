using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class QueueViewLinksTests
{
    [Theory]
    [InlineData("board")]
    [InlineData("BOARD")]
    [InlineData(" board ")]
    public void Parse_BoardInAnyForm_ReturnsBoard(string value)
    {
        Assert.Equal(QueueView.Board, QueueViewLinks.Parse(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("table")]
    [InlineData("garbage")]
    public void Parse_MissingOrUnknown_ReturnsTable(string? value)
    {
        Assert.Equal(QueueView.Table, QueueViewLinks.Parse(value));
    }

    [Fact]
    public void Format_Board_ReturnsBoard()
    {
        Assert.Equal("board", QueueViewLinks.Format(QueueView.Board));
    }

    [Fact]
    public void Format_Table_ReturnsNull()
    {
        Assert.Null(QueueViewLinks.Format(QueueView.Table));
    }

    [Fact]
    public void WithView_NoQueryString_AddsView()
    {
        Assert.Equal("/workshop?view=board", QueueViewLinks.WithView("/workshop", QueueView.Board));
    }

    [Fact]
    public void WithView_NoQueryStringTable_ReturnsUnchanged()
    {
        Assert.Equal("/workshop", QueueViewLinks.WithView("/workshop", QueueView.Table));
    }

    [Fact]
    public void WithView_ExistingParameters_AppendsViewAndKeepsOrder()
    {
        string result = QueueViewLinks.WithView("/workshop?show=ready&order=A%201&line=x&batch=y", QueueView.Board);

        Assert.Equal("/workshop?show=ready&order=A%201&line=x&batch=y&view=board", result);
    }

    [Fact]
    public void WithView_ExistingView_ReplacesInPlace()
    {
        string result = QueueViewLinks.WithView("/workshop?show=ready&view=table&line=x", QueueView.Board);

        Assert.Equal("/workshop?show=ready&view=board&line=x", result);
    }

    [Fact]
    public void WithView_Table_RemovesViewAndKeepsOthers()
    {
        string result = QueueViewLinks.WithView("/workshop?show=ready&view=board&batch=y", QueueView.Table);

        Assert.Equal("/workshop?show=ready&batch=y", result);
    }

    [Fact]
    public void WithView_TableOnlyViewParameter_RemovesQueryString()
    {
        Assert.Equal("/workshop", QueueViewLinks.WithView("/workshop?view=board", QueueView.Table));
    }
}
