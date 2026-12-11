using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Pages.Markets;

namespace PenguinPlank.UnitTests.Web;

public sealed class PackingSectionComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Render_PartlyCheckedSection_ShowsInfoProgressWithTextAndAriaValues()
    {
        IRenderedComponent<PackingSection> section = Render(products: [Product(10, 2, isChecked: true), Product(4, 0, isChecked: false)]);

        IElement block = section.Find("#packing-progress-products");
        IElement progress = Child(block, ".progress");
        IElement bar = Child(block, ".progress-bar");
        Assert.Equal("progressbar", progress.GetAttribute("role"));
        Assert.Equal("1", progress.GetAttribute("aria-valuenow"));
        Assert.Equal("0", progress.GetAttribute("aria-valuemin"));
        Assert.Equal("2", progress.GetAttribute("aria-valuemax"));
        Assert.Equal("1 of 2 checked off", progress.GetAttribute("aria-label"));
        Assert.Equal("progress-bar bg-info", bar.GetAttribute("class"));
        Assert.Equal("width: 50%", bar.GetAttribute("style"));
        Assert.Contains("1 of 2 checked off", block.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_NothingChecked_ShowsZeroInfoProgress()
    {
        IRenderedComponent<PackingSection> section = Render(consumables: [Consumable(3, 0, isChecked: false)]);

        IElement block = section.Find("#packing-progress-consumables");
        IElement progress = Child(block, ".progress");
        Assert.Equal("0", progress.GetAttribute("aria-valuenow"));
        Assert.Equal("1", progress.GetAttribute("aria-valuemax"));
        Assert.Equal("0 of 1 checked off", progress.GetAttribute("aria-label"));
        Assert.Equal("progress-bar bg-info", Child(block, ".progress-bar").GetAttribute("class"));
        Assert.Equal("width: 0%", Child(block, ".progress-bar").GetAttribute("style"));
    }

    [Fact]
    public void Render_EveryItemChecked_ShowsSuccessProgress()
    {
        IRenderedComponent<PackingSection> section = Render(equipment: [Equipment(isChecked: true), Equipment(isChecked: true)]);

        IElement block = section.Find("#packing-progress-equipment");
        Assert.Equal("2 of 2 checked off", Child(block, ".progress").GetAttribute("aria-label"));
        Assert.Equal("progress-bar bg-success", Child(block, ".progress-bar").GetAttribute("class"));
        Assert.Equal("width: 100%", Child(block, ".progress-bar").GetAttribute("style"));
    }

    [Fact]
    public void Render_EmptySection_ShowsNoneWithoutProgress()
    {
        IRenderedComponent<PackingSection> section = Render(products: [Product(1, 0, isChecked: false)]);

        Assert.Empty(section.FindAll("#packing-progress-consumables"));
        Assert.Empty(section.FindAll("#packing-progress-equipment"));
        Assert.Contains("None.", section.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_ProductPartlyPacked_ShowsWarningLeftToPackBadge()
    {
        IRenderedComponent<PackingSection> section = Render(products: [Product(10, 4, isChecked: false)]);

        IElement badge = Badges(section, "Products").Single();
        Assert.Equal("6 left to pack", badge.TextContent);
        Assert.Equal("badge text-bg-warning", badge.GetAttribute("class"));
    }

    [Fact]
    public void Render_ProductFullyPacked_ShowsSuccessFullyPackedBadgeAndKeepsParagraph()
    {
        IRenderedComponent<PackingSection> section = Render(products: [Product(5, 5, isChecked: false)]);

        IElement badge = Badges(section, "Products").Single();
        Assert.Equal("Fully packed", badge.TextContent);
        Assert.Equal("badge text-bg-success", badge.GetAttribute("class"));
        Assert.Contains(section.FindAll("ul[aria-label='Products'] article p"), paragraph => paragraph.TextContent == "Fully packed.");
    }

    [Fact]
    public void Render_Consumable_ShowsQuantityBadgeAndKeepsChecklistOnlyControls()
    {
        IRenderedComponent<PackingSection> section = Render(consumables: [Consumable(8, 3, isChecked: false)]);

        IElement badge = Badges(section, "Consumables").Single();
        Assert.Equal("5 left to pack", badge.TextContent);
        Assert.Contains("Packed count (checklist only)", section.Markup, StringComparison.Ordinal);
        Assert.Contains("Record packed count (no stock moves)", section.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_Equipment_ShowsNoQuantityBadge()
    {
        IRenderedComponent<PackingSection> section = Render(equipment: [Equipment(isChecked: false)]);

        Assert.Empty(Badges(section, "Equipment"));
    }

    [Fact]
    public void Render_CheckedItem_ShowsCheckedOffBadge()
    {
        EventPackingItemResponse item = Equipment(isChecked: true);
        IRenderedComponent<PackingSection> section = Render(equipment: [item]);

        IElement card = section.Find("ul[aria-label='Equipment'] article");
        IElement badge = Assert.Single(card.QuerySelectorAll("span.badge"));
        Assert.Equal("Checked off", badge.TextContent);
        Assert.Equal("badge text-bg-success", badge.GetAttribute("class"));
        Assert.DoesNotContain("Not checked off", card.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_UncheckedItem_ShowsMutedTextOnceAndKeepsControls()
    {
        EventPackingItemResponse item = Product(3, 1, isChecked: false);
        IRenderedComponent<PackingSection> section = Render(products: [item]);

        IElement card = section.Find("ul[aria-label='Products'] article");
        IElement muted = Assert.Single(card.QuerySelectorAll("span.text-body-secondary.small"));
        Assert.Equal("Not checked off", muted.TextContent);
        Assert.Single(card.QuerySelectorAll("span.badge"));
        Assert.Equal(["Planned", "Packed"], card.QuerySelectorAll("dt").Select(dt => dt.TextContent));
        Assert.NotNull(card.QuerySelector($"#check-{item.ItemId}"));
        Assert.NotNull(card.QuerySelector($"#pack-qty-{item.ItemId}"));
        Assert.Contains("Checked off the list (checklist only, does not move stock)", card.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_StaffMarkup_NeverMentionsCost()
    {
        IRenderedComponent<PackingSection> section = Render(
            products: [Product(10, 4, isChecked: true), Product(2, 2, isChecked: false)],
            consumables: [Consumable(5, 1, isChecked: false)],
            equipment: [Equipment(isChecked: true)]);

        Assert.DoesNotContain("cost", section.Markup, StringComparison.OrdinalIgnoreCase);
    }

    private static IElement Child(IElement parent, string selector) => Assert.Single(parent.QuerySelectorAll(selector));

    private static IEnumerable<IElement> Badges(IRenderedComponent<PackingSection> section, string group) =>
        section.Find($"ul[aria-label='{group}'] article").QuerySelectorAll("span.badge")
            .Where(badge => badge.TextContent != "Checked off");

    private IRenderedComponent<PackingSection> Render(
        IReadOnlyList<EventPackingItemResponse>? products = null,
        IReadOnlyList<EventPackingItemResponse>? consumables = null,
        IReadOnlyList<EventPackingItemResponse>? equipment = null)
    {
        var items = new EventPackingItemsResponse
        {
            EventId = Guid.NewGuid(),
            Products = products ?? [],
            Consumables = consumables ?? [],
            Equipment = equipment ?? [],
        };
        return _context.Render<PackingSection>(parameters => parameters
            .Add(component => component.Items, items)
            .Add(component => component.CanChange, true));
    }

    private static EventPackingItemResponse Product(int planned, int actual, bool isChecked) =>
        Item("Product", planned, actual, isChecked, "Walnut board");

    private static EventPackingItemResponse Consumable(int planned, int actual, bool isChecked) =>
        Item("Consumable", planned, actual, isChecked, "Paper bags");

    private static EventPackingItemResponse Equipment(bool isChecked) =>
        Item("Equipment", 1, 0, isChecked, "Folding table");

    private static EventPackingItemResponse Item(string kind, int planned, int actual, bool isChecked, string label) => new()
    {
        ItemId = Guid.NewGuid(),
        Kind = kind,
        Label = label,
        PlannedQuantity = planned,
        ActualQuantity = actual,
        IsChecked = isChecked,
        ETag = "\"1\"",
    };
}
