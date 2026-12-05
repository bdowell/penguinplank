using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Placeholders;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Settings: choosing the Shopify location that holds the workshop's stock.</summary>
public sealed class WorkshopLocationEditorTests : IDisposable
{
    private static readonly Guid s_connection = Guid.NewGuid();
    private readonly BunitContext _context = new();
    private readonly FakeClient _client = new();

    public WorkshopLocationEditorTests() => _context.Services.AddSingleton<IWorkshopLocationApiClient>(_client);

    public void Dispose() => _context.Dispose();

    private static ShopifyLocationChoiceResponse Choice(string id, string name, bool workshop, int units) => new(s_connection, id, name, workshop, units);

    [Fact]
    public void Render_ListsShopifyLocationsWithUnitsAndChecksTheCurrentWorkshop()
    {
        _client.Choices = [Choice("gid://shopify/Location/1", "2288 Starflower Drive", true, 172), Choice("gid://shopify/Location/2", "Tracy Local Delivery - Free", false, 7)];

        IRenderedComponent<WorkshopLocationEditor> editor = _context.Render<WorkshopLocationEditor>();

        Assert.Equal(2, editor.FindAll("input[type=radio]").Count);
        Assert.Contains("172 units in Shopify, current workshop", editor.Markup, StringComparison.Ordinal);
        Assert.True(editor.FindAll("input[type=radio]")[0].HasAttribute("checked"));
        Assert.True(editor.Find("#workshop-location-save").HasAttribute("disabled"));
    }

    [Fact]
    public void Save_AnotherLocation_SendsTheChoiceAndConfirms()
    {
        _client.Choices = [Choice("gid://shopify/Location/1", "2288 Starflower Drive", false, 172), Choice("gid://shopify/Location/2", "Tracy Local Delivery - Free", false, 7)];
        IRenderedComponent<WorkshopLocationEditor> editor = _context.Render<WorkshopLocationEditor>();

        editor.FindAll("input[type=radio]")[0].Change(true);
        editor.Find("#workshop-location-save").Click();

        Assert.Equal((s_connection, "gid://shopify/Location/1"), _client.Saved);
        Assert.Contains("2288 Starflower Drive is now the workshop's Shopify location", editor.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_Fails_ShowsTheErrorAndDoesNotClaimSuccess()
    {
        _client.Choices = [Choice("gid://shopify/Location/1", "2288 Starflower Drive", false, 172)];
        _client.SaveError = new ApiError(ApiErrorKind.Validation, 400, null, "There is no active Workshop location.", null, null);
        IRenderedComponent<WorkshopLocationEditor> editor = _context.Render<WorkshopLocationEditor>();

        editor.Find("input[type=radio]").Change(true);
        editor.Find("#workshop-location-save").Click();

        Assert.Contains("alert-danger", editor.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("is now the workshop's Shopify location", editor.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_NoShopifyLocationsYet_ExplainsToRunASyncFirst()
    {
        IRenderedComponent<WorkshopLocationEditor> editor = _context.Render<WorkshopLocationEditor>();

        Assert.Contains("Run a Shopify sync", editor.Find("#workshop-location-none").TextContent, StringComparison.Ordinal);
    }

    private sealed class FakeClient : IWorkshopLocationApiClient
    {
        public IReadOnlyList<ShopifyLocationChoiceResponse> Choices { get; set; } = [];

        public (Guid, string)? Saved { get; private set; }

        public ApiError? SaveError { get; set; }

        public Task<ApiResult<IReadOnlyList<ShopifyLocationChoiceResponse>>> ListAsync() => Task.FromResult(ApiResult.Success(Choices));

        public Task<ApiResult> SetAsync(Guid connectionId, string shopifyLocationId)
        {
            if (SaveError is not null)
            {
                return Task.FromResult(ApiResult.Failure(SaveError));
            }

            Saved = (connectionId, shopifyLocationId);
            Choices = [.. Choices.Select(choice => choice with { IsWorkshop = choice.ShopifyLocationId == shopifyLocationId })];
            return Task.FromResult(ApiResult.Success());
        }
    }
}
