using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Operations;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Component tests for the stage stepper and the workflow list columns that show it.</summary>
public sealed class WorkflowListStepperComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Stepper_Stages_RendersNamedOrderedListWithAriaHiddenArrowsBetweenPills()
    {
        IRenderedComponent<StageStepper> stepper = RenderStepper(Stage("Cut", 1), Stage("Dry", 2), Stage("Finish", 3));

        IElement list = stepper.Find("ol.stage-stepper");
        Assert.Equal("Stages in order", list.GetAttribute("aria-label"));
        Assert.Equal(3, stepper.FindAll("li .stage-pill").Count);
        IReadOnlyList<IElement> arrows = stepper.FindAll(".stage-arrow");
        Assert.Equal(2, arrows.Count);
        Assert.All(arrows, arrow => Assert.Equal("true", arrow.GetAttribute("aria-hidden")));
        Assert.Equal(["Cut", "Dry", "Finish"], stepper.FindAll(".stage-pill-name").Select(name => name.TextContent));
        Assert.Empty(stepper.FindAll("li:last-child .stage-arrow"));
        Assert.All(stepper.FindAll("li:not(:last-child)"), item => Assert.NotNull(item.QuerySelector(".stage-arrow")));
    }

    [Fact]
    public void Stepper_OptionalStage_ShowsDashedClassAndVisibleOptionalText()
    {
        IRenderedComponent<StageStepper> stepper = RenderStepper(Stage("Cut", 1), Stage("Oil", 2, isOptional: true));

        IReadOnlyList<IElement> pills = stepper.FindAll(".stage-pill");
        Assert.DoesNotContain("is-optional", pills[0].ClassList);
        Assert.Contains("is-optional", pills[1].ClassList);
        Assert.Contains("optional", pills[1].TextContent);
        Assert.DoesNotContain("optional", pills[0].TextContent);
    }

    [Fact]
    public void Stepper_TimedStage_ShowsLabelledIconAndHiddenText()
    {
        IRenderedComponent<StageStepper> stepper = RenderStepper(Stage("Cut", 1), Stage("Dry", 2, waitHours: 24), Stage("Cure", 3, waitHours: 1));

        IReadOnlyList<IElement> pills = stepper.FindAll(".stage-pill");
        Assert.Null(pills[0].QuerySelector("svg"));
        Assert.Equal("waits 24 hours", pills[1].QuerySelector("svg")!.GetAttribute("aria-label"));
        Assert.Equal("waits 24 hours", pills[1].QuerySelector(".visually-hidden")!.TextContent);
        Assert.Equal("waits 1 hour", pills[2].QuerySelector("svg")!.GetAttribute("aria-label"));
        Assert.Equal("waits 1 hour", pills[2].QuerySelector(".visually-hidden")!.TextContent);
    }

    [Fact]
    public void Stepper_OptionalAndTimedStage_ShowsBoth()
    {
        IRenderedComponent<StageStepper> stepper = RenderStepper(Stage("Oil", 1, isOptional: true, waitHours: 72));

        IElement pill = stepper.Find(".stage-pill");
        Assert.Contains("is-optional", pill.ClassList);
        Assert.Contains("optional", pill.TextContent);
        Assert.NotNull(pill.QuerySelector("svg"));
        Assert.Equal("waits 72 hours", pill.QuerySelector(".visually-hidden")!.TextContent);
    }

    [Fact]
    public async Task WorkflowList_Workflows_ShowsTotalStagesColumnAfterOptionalAsync()
    {
        IRenderedComponent<WorkflowList> page = await RenderListAsync(Workflow("Plank", Stage("Cut", 1), Stage("Oil", 2, isOptional: true), Stage("Finish", 3)));

        string[] headers = [.. page.FindAll("thead th").Select(header => header.TextContent.Trim())];
        int optional = Array.IndexOf(headers, "Optional");
        Assert.True(optional >= 0);
        Assert.Equal("Total stages", headers[optional + 1]);
        IElement total = page.Find("td[data-label='Total stages']");
        Assert.Equal("3", total.TextContent.Trim());
        Assert.Contains("text-end", total.ClassList);
        Assert.Equal("1", page.Find("td[data-label='Optional']").TextContent.Trim());
        Assert.Equal(2, page.FindAll(".stage-arrow").Count);
    }

    private IRenderedComponent<StageStepper> RenderStepper(params WorkflowStageResponse[] stages) =>
        _context.Render<StageStepper>(parameters => parameters.Add(component => component.Stages, stages));

    private async Task<IRenderedComponent<WorkflowList>> RenderListAsync(params WorkflowResponse[] workflows)
    {
        _context.Services.AddSingleton<IProductionApiClient>(new FakeWorkflowListClient(workflows));
        var session = new AuthSession(new FixedRoleAuthClient("Owner"));
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
        IRenderedComponent<WorkflowList> page = _context.Render<WorkflowList>();
        page.WaitForState(() => page.FindAll("table").Count > 0);
        return page;
    }

    private static WorkflowResponse Workflow(string name, params WorkflowStageResponse[] stages) => new()
    {
        WorkflowId = Guid.NewGuid(),
        Name = name,
        ActiveFlag = true,
        ETag = "w",
        Stages = stages,
    };

    private static WorkflowStageResponse Stage(string name, int order, bool isOptional = false, int? waitHours = null) => new()
    {
        StageId = Guid.NewGuid(),
        Name = name,
        SequenceOrder = order,
        IsOptional = isOptional,
        ExpectedWaitHours = waitHours,
    };
}
