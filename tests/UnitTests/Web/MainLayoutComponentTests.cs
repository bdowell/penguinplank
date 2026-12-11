using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Layout;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

public sealed class MainLayoutComponentTests : IDisposable
{
    private const string SignOutFailedMessage = "Sign-out failed. You are still signed in; try again.";

    private static readonly ApiError s_offline = new(ApiErrorKind.Connectivity, null, null, "Offline", null, null);

    private readonly BunitContext _context = new();
    private readonly FakeAuthClient _auth = new();

    public MainLayoutComponentTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task Render_SignedIn_ShowsBothUserAreasWithDistinctIdsAsync()
    {
        IRenderedComponent<MainLayout> layout = await RenderSignedInAsync();

        Assert.Contains("owner@example.com (Owner)", layout.Find("#sidebar-signed-in-as").TextContent);
        Assert.Contains("owner@example.com (Owner)", layout.Find("#topbar-signed-in-as").TextContent);
        Assert.Single(layout.FindAll("button#sidebar-sign-out"));
        Assert.Single(layout.FindAll("button#topbar-sign-out"));
        Assert.Equal(2, layout.FindAll(".user-area").Count);
    }

    [Theory]
    [InlineData("#sidebar-sign-out")]
    [InlineData("#topbar-sign-out")]
    public async Task SignOutClick_EitherCopy_CallsSessionSignOutOnceAsync(string selector)
    {
        IRenderedComponent<MainLayout> layout = await RenderSignedInAsync();

        layout.Find(selector).Click();

        Assert.Equal(1, _auth.LogoutCalls);
    }

    [Fact]
    public async Task SignOutClick_ServerFails_ShowsAlertInMainContentAndStaysSignedInAsync()
    {
        _auth.LogoutResult = ApiResult.Failure(s_offline);
        IRenderedComponent<MainLayout> layout = await RenderSignedInAsync();

        layout.Find("#sidebar-sign-out").Click();

        IElement alert = layout.Find("main [role=alert]");
        Assert.Equal(SignOutFailedMessage, alert.TextContent);
        Assert.Contains("alert-danger", alert.ClassName);
        Assert.NotNull(layout.Find("#sidebar-sign-out"));
        Assert.False(layout.Find("#sidebar-sign-out").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Render_SignedIn_SkipLinkIsFirstFocusableElementAsync()
    {
        IRenderedComponent<MainLayout> layout = await RenderSignedInAsync();

        IElement first = layout.Find("a, button, input, select, textarea, [tabindex]");

        Assert.Contains("skip-link", first.ClassName);
        Assert.Equal("Skip to main content", first.TextContent);
        Assert.Equal("-1", layout.Find("main article").GetAttribute("tabindex"));
    }

    private async Task<IRenderedComponent<MainLayout>> RenderSignedInAsync()
    {
        var session = new AuthSession(_auth);
        await session.SignInAsync("owner@example.com", "pw");
        _context.Services.AddSingleton(session);

        return _context.Render<MainLayout>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder => builder.AddContent(0, "page body"))));
    }

    private sealed class FakeAuthClient : IAuthApiClient
    {
        public ApiResult LogoutResult { get; set; } = ApiResult.Success();

        public int LogoutCalls { get; private set; }

        public Task<ApiResult<CurrentActorResponse>> LoginAsync(LoginContract login, CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Success(new CurrentActorResponse
            {
                UserId = Guid.NewGuid(),
                Email = "owner@example.com",
                Role = "Owner",
            }));

        public Task<ApiResult> LogoutAsync(CancellationToken cancellationToken = default)
        {
            LogoutCalls++;
            return Task.FromResult(LogoutResult);
        }

        public Task<ApiResult<CurrentActorResponse>> GetCurrentActorAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(ApiResult.Failure<CurrentActorResponse>(s_offline));
    }
}
