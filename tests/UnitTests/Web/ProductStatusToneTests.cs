using PenguinPlank.Web.Catalog;
using PenguinPlank.Web.Emphasis;
using static PenguinPlank.UnitTests.Web.ProductListTestData;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Example tests for the product status badges (requirement 2.2).</summary>
public sealed class ProductStatusToneTests
{
    [Fact]
    public void For_Draft_ReturnsNeutralDraft()
    {
        IReadOnlyList<StatusBadgeModel> badges = ProductStatusTone.For(Product("Board", publicationState: "Draft"));

        Assert.Equal([new StatusBadgeModel("Draft", Tone.Neutral)], badges);
    }

    [Fact]
    public void For_PublicApproved_ReturnsSuccessPublished()
    {
        IReadOnlyList<StatusBadgeModel> badges = ProductStatusTone.For(Product("Board", publicationState: "PublicApproved"));

        Assert.Equal([new StatusBadgeModel("Published", Tone.Success)], badges);
    }

    [Fact]
    public void For_UnknownState_KeepsRawTextInNeutral()
    {
        IReadOnlyList<StatusBadgeModel> badges = ProductStatusTone.For(Product("Board", publicationState: "Retired"));

        Assert.Equal([new StatusBadgeModel("Retired", Tone.Neutral)], badges);
    }

    [Fact]
    public void For_ArchivedDraft_AddsNeutralArchivedAfterDraft()
    {
        IReadOnlyList<StatusBadgeModel> badges = ProductStatusTone.For(Product("Board", publicationState: "Draft", isActive: false));

        Assert.Equal(
            [new StatusBadgeModel("Draft", Tone.Neutral), new StatusBadgeModel("Archived", Tone.Neutral)],
            badges);
    }

    [Fact]
    public void For_ArchivedPublished_AddsNeutralArchivedAfterPublished()
    {
        IReadOnlyList<StatusBadgeModel> badges = ProductStatusTone.For(Product("Board", publicationState: "PublicApproved", isActive: false));

        Assert.Equal(
            [new StatusBadgeModel("Published", Tone.Success), new StatusBadgeModel("Archived", Tone.Neutral)],
            badges);
    }
}
