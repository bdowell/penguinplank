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

    [Fact]
    public void Render_EachInputHasLinkedHelpText()
    {
        var page = _context.Render<SettingsEditor>();

        Assert.All(s_inputIds, id =>
        {
            string helpId = $"{id}-help";
            Assert.Equal(helpId, page.Find($"#{id}").GetAttribute("aria-describedby"));
            IElement help = page.Find($"#{helpId}");
            Assert.Contains("form-text", help.ClassList);
            string expected = id == "settings-waste" ? "Applies to new recipe parts." : NotAppliedHelp;
            Assert.Equal(expected, help.TextContent);
        });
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
