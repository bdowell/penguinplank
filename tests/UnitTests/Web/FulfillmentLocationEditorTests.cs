using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Placeholders;

namespace PenguinPlank.UnitTests.Web;

public sealed class FulfillmentLocationEditorTests : IDisposable
{
    private readonly BunitContext _context = new();
    private readonly Client _client = new();

    public FulfillmentLocationEditorTests() => _context.Services.AddSingleton<IFulfillmentLocationSettingsApiClient>(_client);
    public void Dispose() => _context.Dispose();

    [Fact]
    public void Selection_SendsVersionAndReloads()
    {
        var page = _context.Render<FulfillmentLocationEditor>();
        page.Find("input[type=checkbox]").Change(true);
        Assert.True(_client.Enabled);
        Assert.Equal("\"version\"", _client.Version);
        Assert.True(page.Find("input[type=checkbox]").HasAttribute("checked"));
    }

    [Fact]
    public void StaleSelection_RequiresReload()
    {
        _client.Error = new ApiError(ApiErrorKind.StaleVersion, 412, null, "stale", null, null);
        var page = _context.Render<FulfillmentLocationEditor>();
        page.Find("input[type=checkbox]").Change(true);
        Assert.True(page.Find("input[type=checkbox]").HasAttribute("disabled"));
        Assert.Contains("changed by someone else", page.Markup, StringComparison.Ordinal);
        page.Find("button").Click();
        Assert.False(page.Find("input[type=checkbox]").HasAttribute("disabled"));
    }

    private sealed class Client : IFulfillmentLocationSettingsApiClient
    {
        private readonly Guid _id = Guid.NewGuid();
        public bool Enabled { get; private set; }
        public string? Version { get; private set; }
        public ApiError? Error { get; set; }

        public Task<ApiResult<IReadOnlyList<FulfillmentLocationSettingResponse>>> ListAsync() =>
            Task.FromResult(ApiResult.Success<IReadOnlyList<FulfillmentLocationSettingResponse>>(
                [new(_id, "Workshop", "WS", "Workshop", Enabled, "\"version\"")]));

        public Task<ApiResult> SetAsync(Guid id, bool enabled, string eTag)
        {
            Version = eTag;
            if (Error is not null)
            {
                return Task.FromResult(ApiResult.Failure(Error));
            }

            Enabled = enabled;
            return Task.FromResult(ApiResult.Success());
        }
    }
}
