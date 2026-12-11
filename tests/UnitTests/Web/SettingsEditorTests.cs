using System.Globalization;
using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Administration;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Placeholders;

namespace PenguinPlank.UnitTests.Web;

public sealed class SettingsEditorTests : IDisposable
{
    private const string NotAppliedHelp = "Saved for later use and not applied yet.";

    private static readonly string[] s_inputIds =
    [
        "settings-timezone", "settings-currency", "settings-unit",
        "settings-labor", "settings-overhead", "settings-waste",
        "settings-image", "settings-video",
    ];

    private readonly BunitContext _context = new();
    private readonly Client _client = new();

    public SettingsEditorTests() => _context.Services.AddSingleton<IBusinessSettingsApiClient>(_client);

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Save_UpdatesAllFieldsUsingLoadedVersion()
    {
        var page = _context.Render<SettingsEditor>();
        page.Find("#settings-waste").Change("12.5");
        page.Find("#settings-labor").Change("25");

        page.Find("form").Submit();

        Assert.Equal(12.5m, _client.Sent!.DefaultRecipeWastePercent);
        Assert.Equal(25m, _client.Sent.DefaultLaborRate);
        Assert.Equal("\"version\"", _client.ETag);
        Assert.Contains("Settings saved.", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_StaleVersion_DisablesEditingUntilReload()
    {
        _client.Error = new ApiError(ApiErrorKind.StaleVersion, 412, null, "stale", null, null);
        var page = _context.Render<SettingsEditor>();

        page.Find("form").Submit();

        Assert.True(page.Find("fieldset").HasAttribute("disabled"));
        Assert.Contains("changed by someone else", page.Markup, StringComparison.Ordinal);
        page.FindAll("button").Single(button => button.TextContent.Contains("Reload settings", StringComparison.Ordinal)).Click();
        Assert.False(page.Find("fieldset").HasAttribute("disabled"));
    }

    [Fact]
    public void Save_StaleVersion_DisabledFieldsetCoversEveryInputInEveryGroup()
    {
        _client.Error = new ApiError(ApiErrorKind.StaleVersion, 412, null, "stale", null, null);
        var page = _context.Render<SettingsEditor>();

        page.Find("form").Submit();

        IElement fieldset = page.Find("fieldset");
        Assert.True(fieldset.HasAttribute("disabled"));
        Assert.Equal(3, fieldset.QuerySelectorAll("section.card").Length);
        Assert.All(s_inputIds, id => Assert.NotNull(fieldset.QuerySelector($"#{id}")));
        Assert.Equal(s_inputIds.Length, page.FindAll("input, select").Count);
    }

    [Fact]
    public void Render_ShowsThreeNamedGroupsInOrderWithTheirFields()
    {
        var page = _context.Render<SettingsEditor>();

        var groups = page.FindAll("section.card");

        Assert.Equal(["Region and units", "Costing defaults", "Media uploads"], groups.Select(group => HeadingFor(page, group)));
        Assert.Equal(["settings-timezone", "settings-currency", "settings-unit"], FieldIds(groups[0]));
        Assert.Equal(["settings-labor", "settings-overhead", "settings-waste"], FieldIds(groups[1]));
        Assert.Equal(["settings-image", "settings-video"], FieldIds(groups[2]));
    }

    [Fact]
    public void Timezone_SavedValueNotInCommonList_IsOfferedAndSavedUnchanged()
    {
        _client.Settings = _client.Settings with { Timezone = "Etc/Penguin_Test" };
        var page = _context.Render<SettingsEditor>();

        var options = page.FindAll("#settings-timezone option").Select(option => option.GetAttribute("value")).ToList();
        page.Find("form").Submit();

        Assert.Equal("SELECT", page.Find("#settings-timezone").TagName);
        Assert.Contains("Etc/Penguin_Test", options);
        Assert.Contains("America/Chicago", options);
        Assert.Equal("Etc/Penguin_Test", _client.Sent!.Timezone);
    }

    [Fact]
    public void Timezone_ChosenFromDropdown_SavesChosenValue()
    {
        var page = _context.Render<SettingsEditor>();

        page.Find("#settings-timezone").Change("America/Chicago");
        page.Find("form").Submit();

        Assert.Equal("America/Chicago", _client.Sent!.Timezone);
    }

    [Theory]
    [InlineData(20971520L, "20")]
    [InlineData(1500000L, "1.43")]
    public void Save_UnchangedImageSize_ShowsMegabytesAndSendsLoadedBytes(long loadedBytes, string shown)
    {
        _client.Settings = _client.Settings with { ImageSizeLimitBytes = loadedBytes };
        var page = _context.Render<SettingsEditor>();

        string? value = page.Find("#settings-image").GetAttribute("value");
        page.Find("form").Submit();

        Assert.Equal(shown, value);
        Assert.Equal(loadedBytes, _client.Sent!.ImageSizeLimitBytes);
        Assert.Equal(209715200L, _client.Sent.VideoSizeLimitBytes);
    }

    [Fact]
    public void Save_ChangedImageSize_SendsMegabytesAsBytes()
    {
        var page = _context.Render<SettingsEditor>();

        page.Find("#settings-image").Change("25");
        page.Find("form").Submit();

        Assert.Equal(26214400L, _client.Sent!.ImageSizeLimitBytes);
    }

    [Theory]
    [InlineData("settings-image", "Enter an image size warning threshold above 0 MB.")]
    [InlineData("settings-video", "Enter a video size warning threshold above 0 MB.")]
    public void Save_ZeroMegabytes_RefusesWithNamedMessage(string inputId, string message)
    {
        var page = _context.Render<SettingsEditor>();

        page.Find($"#{inputId}").Change("0");
        page.Find("form").Submit();

        Assert.Null(_client.Sent);
        Assert.Equal(message, page.Find("[role=alert]").TextContent);
    }

    [Fact]
    public void Save_EmptyOtherField_KeepsCompleteEveryFieldMessage()
    {
        var page = _context.Render<SettingsEditor>();

        page.Find("#settings-labor").Change(string.Empty);
        page.Find("form").Submit();

        Assert.Null(_client.Sent);
        Assert.Equal("Complete every settings field.", page.Find("[role=alert]").TextContent);
    }

    [Theory]
    [InlineData(0, "settings-region-note")]
    [InlineData(2, "settings-media-note")]
    public void Render_NotAppliedGroup_ShowsOneNoteUnderHeadingLinkedToEveryInput(int groupIndex, string noteId)
    {
        var page = _context.Render<SettingsEditor>();

        IElement group = page.FindAll("section.card")[groupIndex];
        IElement note = page.Find($"#{noteId}");

        Assert.True(group.Contains(note));
        Assert.Equal("H2", note.PreviousElementSibling!.TagName);
        Assert.Contains("form-text", note.ClassList);
        Assert.Equal(NotAppliedHelp, note.TextContent);
        Assert.Single(group.QuerySelectorAll(".form-text"));
        Assert.All(group.QuerySelectorAll("input, select"), field => Assert.Equal(noteId, field.GetAttribute("aria-describedby")));
    }

    [Theory]
    [InlineData("settings-labor", NotAppliedHelp)]
    [InlineData("settings-overhead", NotAppliedHelp)]
    [InlineData("settings-waste", "Applies to new recipe parts.")]
    public void Render_CostingField_HasOwnLinkedHelpText(string inputId, string expected)
    {
        var page = _context.Render<SettingsEditor>();

        string helpId = $"{inputId}-help";
        IElement help = page.Find($"#{helpId}");

        Assert.Equal(helpId, page.Find($"#{inputId}").GetAttribute("aria-describedby"));
        Assert.Contains("form-text", help.ClassList);
        Assert.Equal(expected, help.TextContent);
    }

    [Fact]
    public void Render_GroupHeadings_UseLargerBolderClassThanLabels()
    {
        var page = _context.Render<SettingsEditor>();

        var headings = page.FindAll("section.card h2");

        Assert.Equal(3, headings.Count);
        Assert.All(headings, heading =>
        {
            Assert.Contains("h5", heading.ClassList);
            Assert.Contains("fw-semibold", heading.ClassList);
        });
    }

    [Theory]
    [InlineData("0", "0.00")]
    [InlineData("25.5", "25.50")]
    [InlineData("12.123456", "12.123456")]
    public void Render_Rates_ShowTwoToSixDecimals(string loaded, string shown)
    {
        decimal rate = decimal.Parse(loaded, CultureInfo.InvariantCulture);
        _client.Settings = _client.Settings with { DefaultLaborRate = rate, DefaultOverheadRate = rate };
        var page = _context.Render<SettingsEditor>();

        Assert.Equal(shown, page.Find("#settings-labor").GetAttribute("value"));
        Assert.Equal(shown, page.Find("#settings-overhead").GetAttribute("value"));
    }

    [Fact]
    public void Save_UnchangedRates_SendsExactLoadedValues()
    {
        _client.Settings = _client.Settings with { DefaultLaborRate = 12.123456m, DefaultOverheadRate = 12.123456m };
        var page = _context.Render<SettingsEditor>();

        page.Find("form").Submit();

        Assert.Equal(12.123456m, _client.Sent!.DefaultLaborRate);
        Assert.Equal(12.123456m, _client.Sent.DefaultOverheadRate);
    }

    [Fact]
    public void Save_EditedOverheadRate_SendsNewValue()
    {
        var page = _context.Render<SettingsEditor>();

        page.Find("#settings-overhead").Change("3.875");
        page.Find("form").Submit();

        Assert.Equal(3.875m, _client.Sent!.DefaultOverheadRate);
        Assert.Equal(0m, _client.Sent.DefaultLaborRate);
    }

    [Theory]
    [InlineData("settings-labor", "abc")]
    [InlineData("settings-overhead", "12,5")]
    public void Save_UnparsableRate_RefusesWithCompleteEveryFieldMessage(string inputId, string entered)
    {
        var page = _context.Render<SettingsEditor>();

        page.Find($"#{inputId}").Change(entered);
        page.Find("form").Submit();

        Assert.Null(_client.Sent);
        Assert.Equal("Complete every settings field.", page.Find("[role=alert]").TextContent);
    }

    [Theory]
    [InlineData("settings-waste", "%")]
    [InlineData("settings-image", "MB")]
    [InlineData("settings-video", "MB")]
    public void Render_InputShowsUnitSuffix(string inputId, string suffix)
    {
        var page = _context.Render<SettingsEditor>();

        IElement group = page.Find($"#{inputId}").ParentElement!;

        Assert.Contains("input-group", group.ClassList);
        Assert.Equal(suffix, group.QuerySelector(".input-group-text")!.TextContent);
    }

    private static string HeadingFor(IRenderedComponent<SettingsEditor> page, IElement group)
    {
        string headingId = group.GetAttribute("aria-labelledby")!;
        IElement heading = page.Find($"#{headingId}");
        Assert.Equal("H2", heading.TagName);
        Assert.True(group.Contains(heading));
        return heading.TextContent;
    }

    private static string[] FieldIds(IElement group) =>
        [.. group.QuerySelectorAll("input, select").Select(field => field.Id!)];

    private sealed class Client : IBusinessSettingsApiClient
    {
        public BusinessSettingsResponse Settings { get; set; } = new()
        {
            Timezone = "America/Los_Angeles",
            Currency = "USD",
            DefaultLaborRate = 0,
            DefaultOverheadRate = 0,
            DefaultDimensionUnit = "in",
            ImageSizeLimitBytes = 20971520,
            VideoSizeLimitBytes = 209715200,
            DefaultRecipeWastePercent = 0,
            ETag = "\"version\"",
        };

        public UpdateBusinessSettingsContract? Sent { get; private set; }

        public string? ETag { get; private set; }

        public ApiError? Error { get; set; }

        public Task<ApiResult<BusinessSettingsResponse>> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(Settings));

        public Task<ApiResult<BusinessSettingsResponse>> UpdateAsync(UpdateBusinessSettingsContract settings, string eTag, CancellationToken cancellationToken = default)
        {
            Sent = settings;
            ETag = eTag;
            return Task.FromResult(Error is not null ? ApiResult.Failure<BusinessSettingsResponse>(Error) : ApiResult.Success(Settings));
        }
    }
}
