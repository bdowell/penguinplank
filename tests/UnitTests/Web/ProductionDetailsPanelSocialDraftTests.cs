using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Web.Operations;
using PenguinPlank.Web.Pages.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>The Owner-only "Create social draft" entry point in the workshop details panel (requirements 1.3, 3.1).</summary>
public sealed class ProductionDetailsPanelSocialDraftTests : IDisposable
{
    private static readonly Guid s_stage = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_batch = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private readonly BunitContext _context = new();

    public ProductionDetailsPanelSocialDraftTests()
    {
        _context.Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero)));
        _context.ComponentFactories.AddStub<ProductionLineActions>();
        _context.ComponentFactories.AddStub<BatchAttachmentsPanel>();
        _context.ComponentFactories.AddStub<BatchPlanEditor>();
        _context.ComponentFactories.AddStub<BatchCompletionPanel>();
        _context.ComponentFactories.AddStub<BatchRemovalPanel>();
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Panel_Owner_ShowsCreateSocialDraftLinkForTheSelectedBatch()
    {
        IRenderedComponent<ProductionDetailsPanel> panel = Render(isOwner: true);

        AngleSharp.Dom.IElement link = panel.Find("a#create-social-draft");
        Assert.Equal("Create social draft", link.TextContent.Trim());
        Assert.Equal($"marketing/content-planner/new?sourceType=Batch&sourceId={s_batch:D}", link.GetAttribute("href"));
    }

    [Fact]
    public void Panel_Staff_ShowsNoCreateSocialDraftLink()
    {
        IRenderedComponent<ProductionDetailsPanel> panel = Render(isOwner: false);

        Assert.Empty(panel.FindAll("#create-social-draft"));
        Assert.DoesNotContain("Create social draft", panel.Markup, StringComparison.Ordinal);
    }

    private static QueueRow Row()
    {
        var line = new BoardLine(
            Guid.NewGuid(), s_batch, "SKU-1 Board", 3, s_stage, "Cut", null, null,
            null, "etag-1", 0, null, false, false, false, Guid.NewGuid());
        var batch = new BoardBatch(
            s_batch, Guid.NewGuid(), "Boards", "Open", 0, null, 3, 0, false, false, [line],
            [new StageOption(s_stage, "Cut")]);
        return new QueueRow(line, batch, "Board", null, "SKU-1", 1, 1, QueueReadiness.AtLastStage, new WaitStatus(false, string.Empty));
    }

    private IRenderedComponent<ProductionDetailsPanel> Render(bool isOwner) =>
        _context.Render<ProductionDetailsPanel>(parameters => parameters
            .Add(component => component.Row, Row())
            .Add(component => component.IsOwner, isOwner));
}
