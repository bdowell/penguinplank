using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;
using PenguinPlank.Web.Pages.Operations;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Component tests for <see cref="StageAdvanceButton"/> (requirements 4.13, 4.14, 7.2, 7.3, 7.7, 7.8, 10.1).</summary>
public sealed class StageAdvanceButtonComponentTests : IDisposable
{
    private static readonly Guid s_cut = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid s_sand = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private readonly BunitContext _context = new();
    private readonly FakeLineAdvanceService _service = new();

    public StageAdvanceButtonComponentTests()
    {
        _context.Services.AddSingleton<ILineAdvanceService>(_service);
        _context.Services.AddSingleton<IIdempotencyKeyGenerator>(new SequentialKeys());
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Render_ReadyLine_ShowsAdvanceButtonWithLabelAndTouchTarget()
    {
        IRenderedComponent<StageAdvanceButton> cut = Render(Row(QueueReadiness.Ready));

        AngleSharp.Dom.IElement button = cut.Find("button");
        Assert.Equal("Advance to Sand", button.TextContent.Trim());
        Assert.Equal("Advance SKU-1 Board to Sand", button.GetAttribute("aria-label"));
        Assert.Contains("touch-target", button.ClassName);
        Assert.Contains("btn-primary", button.ClassName);
    }

    [Fact]
    public void Render_CustomButtonClass_UsesIt()
    {
        IRenderedComponent<StageAdvanceButton> cut = _context.Render<StageAdvanceButton>(parameters => parameters
            .Add(component => component.Row, Row(QueueReadiness.Ready))
            .Add(component => component.ButtonClass, "btn btn-secondary btn-sm"));

        Assert.Contains("btn-secondary", cut.Find("button").ClassName);
    }

    [Theory]
    [InlineData(QueueReadiness.Waiting)]
    [InlineData(QueueReadiness.Blocked)]
    [InlineData(QueueReadiness.AtLastStage)]
    public void Render_LineThatCannotAdvance_RendersNothing(QueueReadiness readiness)
    {
        IRenderedComponent<StageAdvanceButton> cut = Render(Row(readiness, hasNext: readiness != QueueReadiness.AtLastStage));

        Assert.Empty(cut.FindAll("button"));
        Assert.Equal(string.Empty, cut.Markup.Trim());
    }

    [Fact]
    public async Task Click_Success_RaisesOnAdvancedAndClearsBusyAsync()
    {
        AdvanceOutcome? raised = null;
        IRenderedComponent<StageAdvanceButton> cut = Render(Row(QueueReadiness.Ready), outcome => raised = outcome);

        await cut.Find("button").ClickAsync();

        Assert.NotNull(raised);
        Assert.True(raised.IsSuccess);
        Assert.Single(_service.Requests);
        Assert.Equal(s_sand, _service.Requests[0].Line.NextStageId);
        Assert.Null(_service.Requests[0].OverrideReason);
        Assert.False(cut.Find("button").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("[role=alert]"));
    }

    [Fact]
    public async Task Click_WhilePending_ShowsBusyAndIgnoresSecondClickAsync()
    {
        var pending = new TaskCompletionSource<AdvanceOutcome>();
        _service.Next = _ => pending.Task;
        IRenderedComponent<StageAdvanceButton> cut = Render(Row(QueueReadiness.Ready));

        Task click = cut.Find("button").ClickAsync();
        AngleSharp.Dom.IElement button = cut.Find("button");

        Assert.Equal("Advancing...", button.TextContent.Trim());
        Assert.True(button.HasAttribute("disabled"));
        Assert.Equal("true", cut.Find(".stage-advance").GetAttribute("aria-busy"));
        Assert.Single(_service.Requests);

        pending.SetResult(Success());
        await click;

        Assert.Equal("Advance to Sand", cut.Find("button").TextContent.Trim());
        Assert.False(cut.Find("button").HasAttribute("disabled"));
    }

    [Fact]
    public async Task TryAgain_AfterConnectivityLoss_ReusesTheSameKeyAndClearsErrorAsync()
    {
        int calls = 0;
        _service.Next = _ => Task.FromResult(++calls == 1 ? Failure(AdvanceFailure.Connectivity, ApiErrorKind.Connectivity) : Success());
        int advanced = 0;
        IRenderedComponent<StageAdvanceButton> cut = Render(Row(QueueReadiness.Ready), _ => advanced++);

        await cut.Find("button").ClickAsync();

        AngleSharp.Dom.IElement alert = cut.Find("[role=alert]");
        Assert.Contains("Try again", alert.TextContent);
        Assert.Equal(0, advanced);

        await alert.QuerySelector("button")!.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Equal(2, _service.Requests.Count);
        Assert.Equal(_service.Requests[0].IdempotencyKey, _service.Requests[1].IdempotencyKey);
        Assert.Equal(1, advanced);
        Assert.Empty(cut.FindAll("[role=alert]"));
    }

    [Fact]
    public async Task Click_StaleVersion_ShowsMessageAndRefreshRaisesOnRefreshAsync()
    {
        _service.Next = _ => Task.FromResult(Failure(AdvanceFailure.Stale, ApiErrorKind.StaleVersion));
        int refreshed = 0;
        IRenderedComponent<StageAdvanceButton> cut = _context.Render<StageAdvanceButton>(parameters => parameters
            .Add(component => component.Row, Row(QueueReadiness.Ready))
            .Add(component => component.OnRefresh, EventCallback.Factory.Create(this, () => refreshed++)));

        await cut.Find("button").ClickAsync();

        AngleSharp.Dom.IElement alert = cut.Find("[role=alert]");
        Assert.Contains("changed", alert.TextContent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Try again", alert.TextContent);
        await alert.QuerySelector("button")!.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Equal(1, refreshed);
    }

    private static AdvanceOutcome Success() => new(null, AdvanceFailure.None, null);

    private static AdvanceOutcome Failure(AdvanceFailure failure, ApiErrorKind kind) =>
        new(null, failure, new ApiError(kind, null, null, "Request failed", null, null));

    private static QueueRow Row(QueueReadiness readiness, bool hasNext = true)
    {
        var line = new BoardLine(
            Guid.NewGuid(), Guid.NewGuid(), "SKU-1 Board", 3, s_cut, "Cut", hasNext ? s_sand : null, hasNext ? "Sand" : null,
            null, "etag-1", 0, null, false, false, false, Guid.NewGuid());
        var batch = new BoardBatch(
            line.BatchId, Guid.NewGuid(), "Boards", "Open", 0, null, 3, 0, false, false, [line],
            [new StageOption(s_cut, "Cut"), new StageOption(s_sand, "Sand")]);
        return new QueueRow(line, batch, "Board", null, "SKU-1", 1, 2, readiness, new WaitStatus(false, string.Empty));
    }

    private IRenderedComponent<StageAdvanceButton> Render(QueueRow row, Action<AdvanceOutcome>? onAdvanced = null) =>
        _context.Render<StageAdvanceButton>(parameters =>
        {
            parameters.Add(component => component.Row, row);
            if (onAdvanced is not null)
            {
                parameters.Add(component => component.OnAdvanced, EventCallback.Factory.Create(this, onAdvanced));
            }
        });

    private sealed class FakeLineAdvanceService : ILineAdvanceService
    {
        public List<AdvanceRequest> Requests { get; } = [];

        public Func<AdvanceRequest, Task<AdvanceOutcome>> Next { get; set; } = _ => Task.FromResult(Success());

        public Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Next(request);
        }
    }

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }
}
