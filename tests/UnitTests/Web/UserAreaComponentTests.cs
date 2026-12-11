using AngleSharp.Dom;
using Bunit;
using PenguinPlank.Web.Layout;

namespace PenguinPlank.UnitTests.Web;

public sealed class UserAreaComponentTests : IDisposable
{
    private readonly BunitContext _context = new();

    public void Dispose() => _context.Dispose();

    [Fact]
    public void Render_ShowsEmailRoleAndPrefixedSignOutButton()
    {
        IRenderedComponent<UserArea> area = _context.Render<UserArea>(parameters => parameters
            .Add(p => p.Email, "owner@example.com")
            .Add(p => p.Role, "Owner")
            .Add(p => p.IdPrefix, "sidebar"));

        Assert.Contains("owner@example.com (Owner)", area.Find("#sidebar-signed-in-as").TextContent);
        IElement button = area.Find("button#sidebar-sign-out");
        Assert.Equal("Sign out", button.TextContent);
        Assert.Contains("touch-target", button.ClassName);
        Assert.False(button.HasAttribute("disabled"));
    }

    [Fact]
    public void SignOutClick_RaisesCallbackOnce()
    {
        int calls = 0;
        IRenderedComponent<UserArea> area = _context.Render<UserArea>(parameters => parameters
            .Add(p => p.OnSignOut, () => { calls++; }));

        area.Find("button").Click();

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Render_WhileSigningOut_DisablesTheButton()
    {
        IRenderedComponent<UserArea> area = _context.Render<UserArea>(parameters => parameters
            .Add(p => p.IsSigningOut, true));

        Assert.True(area.Find("button").HasAttribute("disabled"));
    }
}
