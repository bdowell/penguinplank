using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Administration;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Placeholders;

namespace PenguinPlank.UnitTests.Web;

public sealed class SettingsEditorTests : IDisposable
{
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

    private sealed class Client : IBusinessSettingsApiClient
    {
        private readonly BusinessSettingsResponse _settings = new()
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
            Task.FromResult(ApiResult.Success(_settings));

        public Task<ApiResult<BusinessSettingsResponse>> UpdateAsync(UpdateBusinessSettingsContract settings, string eTag, CancellationToken cancellationToken = default)
        {
            Sent = settings;
            ETag = eTag;
            return Task.FromResult(Error is not null ? ApiResult.Failure<BusinessSettingsResponse>(Error) : ApiResult.Success(_settings));
        }
    }
}
