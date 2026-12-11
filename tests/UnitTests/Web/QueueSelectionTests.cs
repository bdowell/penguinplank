using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class QueueSelectionTests
{
    private static readonly Guid s_a = Guid.NewGuid();
    private static readonly Guid s_b = Guid.NewGuid();
    private static readonly Guid s_c = Guid.NewGuid();

    [Fact]
    public void Toggle_TwiceOnSameId_SelectsThenDeselects()
    {
        QueueSelection selected = new QueueSelection().Toggle(s_a);

        Assert.True(selected.Contains(s_a));
        Assert.False(selected.Toggle(s_a).Contains(s_a));
    }

    [Fact]
    public void Toggle_DoesNotChangeOriginalSelection()
    {
        QueueSelection original = new();

        _ = original.Toggle(s_a);

        Assert.Equal(0, original.Count);
    }

    [Fact]
    public void SelectAll_ReplacesSelectionWithShownIds()
    {
        QueueSelection selected = new QueueSelection().Toggle(s_c).SelectAll([s_a, s_b]);

        Assert.Equal(new HashSet<Guid> { s_a, s_b }, selected.Ids.ToHashSet());
    }

    [Fact]
    public void ToggleAll_Twice_SelectsAllThenClears()
    {
        QueueSelection once = new QueueSelection().Toggle(s_a).ToggleAll([s_a, s_b]);
        QueueSelection twice = once.ToggleAll([s_a, s_b]);

        Assert.Equal(2, once.Count);
        Assert.Equal(0, twice.Count);
    }

    [Fact]
    public void ToggleAll_NothingShown_IsEmpty()
    {
        QueueSelection selected = new QueueSelection().Toggle(s_a).ToggleAll([]);

        Assert.Equal(0, selected.Count);
    }

    [Fact]
    public void Prune_KeepsOnlyIdsStillShown()
    {
        QueueSelection selected = new QueueSelection().SelectAll([s_a, s_b]).Prune([s_b, s_c]);

        Assert.Equal([s_b], selected.Ids);
    }

    [Fact]
    public void Remove_DeselectsGivenIdsOnly()
    {
        QueueSelection selected = new QueueSelection().SelectAll([s_a, s_b]).Remove([s_a, s_c]);

        Assert.Equal([s_b], selected.Ids);
    }

    [Fact]
    public void Clear_RemovesEverything()
    {
        Assert.Equal(0, new QueueSelection().SelectAll([s_a, s_b]).Clear().Count);
    }
}
