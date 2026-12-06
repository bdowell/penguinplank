using Bunit;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Pages.Catalog;
using PenguinPlank.Web.Shell;

namespace PenguinPlank.UnitTests.Web;

public sealed class VariantRecipeLinkComponentTests : IDisposable
{
    private readonly FakeShopifyStockClient _stock = new();
    private readonly BunitContext _context = new();
    private readonly Guid _withRecipe = Guid.NewGuid();
    private readonly Guid _withoutRecipe = Guid.NewGuid();
    private readonly Guid _archived = Guid.NewGuid();
    private readonly RecipeLookupCostingClient _costing = new();
    private readonly List<VariantResponse> _variants;

    public VariantRecipeLinkComponentTests()
    {
        _variants =
        [
            Variant(_withRecipe, "WITH", isActive: true),
            Variant(_withoutRecipe, "WITHOUT", isActive: true),
            Variant(_archived, "OLD", isActive: false),
        ];
        _costing.Recipes.Add(_withRecipe);
        _context.Services.AddSingleton<ICatalogApiClient>(new VariantListCatalogClient(_variants));
        _context.Services.AddSingleton<ICostingApiClient>(_costing);
        _context.Services.AddSingleton<IFulfillmentApiClient>(_stock);
    }

    public void Dispose() => _context.Dispose();

    [Fact]
    public async Task RecipeLink_OwnerVariantWithRecipe_OffersEditRecipeToTheWorkshopEditorAsync()
    {
        await SignInAsync("Owner");

        IRenderedComponent<RecipeLink> link = _context.Render<RecipeLink>(parameters => parameters
            .Add(component => component.Variant, _variants[0])
            .Add(component => component.Recipes, new HashSet<Guid> { _withRecipe }));

        AngleSharp.Dom.IElement anchor = link.Find("a");
        Assert.Equal("Edit recipe", anchor.TextContent.Trim());
        Assert.Contains("btn-outline-secondary", anchor.ClassList);
        Assert.DoesNotContain("btn-warning", anchor.ClassList);
        Assert.Equal($"workshop/recipes?variantId={_withRecipe}", anchor.GetAttribute("href"));
        Assert.Equal("Edit recipe for variant WITH", anchor.GetAttribute("aria-label"));
    }

    [Fact]
    public async Task RecipeLink_OwnerVariantWithoutRecipe_OffersAddRecipeAsync()
    {
        await SignInAsync("Owner");

        IRenderedComponent<RecipeLink> link = _context.Render<RecipeLink>(parameters => parameters
            .Add(component => component.Variant, _variants[1])
            .Add(component => component.Recipes, new HashSet<Guid> { _withRecipe }));

        Assert.Equal("Add recipe", link.Find("a").TextContent.Trim());
        Assert.Contains("btn-warning", link.Find("a").ClassList);
    }

    [Fact]
    public async Task RecipeLink_Staff_ShowsNothingAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<RecipeLink> link = _context.Render<RecipeLink>(parameters => parameters
            .Add(component => component.Variant, _variants[1])
            .Add(component => component.Recipes, new HashSet<Guid>()));

        Assert.Empty(link.FindAll("a"));
    }

    [Fact]
    public async Task RecipeLink_ArchivedVariantOrUnknownLookup_ShowsNothingAsync()
    {
        await SignInAsync("Owner");

        IRenderedComponent<RecipeLink> archived = _context.Render<RecipeLink>(parameters => parameters
            .Add(component => component.Variant, _variants[2])
            .Add(component => component.Recipes, new HashSet<Guid>()));
        IRenderedComponent<RecipeLink> unknown = _context.Render<RecipeLink>(parameters => parameters
            .Add(component => component.Variant, _variants[1])
            .Add(component => component.Recipes, null));

        Assert.Empty(archived.FindAll("a"));
        Assert.Empty(unknown.FindAll("a"));
    }

    [Fact]
    public async Task ProductVariantsSection_Owner_ShowsAddOrEditRecipePerActiveVariantAsync()
    {
        await SignInAsync("Owner");

        IRenderedComponent<ProductVariantsSection> section = _context.Render<ProductVariantsSection>(parameters => parameters
            .Add(component => component.ProductId, Guid.NewGuid()));

        string[] labels = [.. section.FindAll("a[aria-label*='recipe']").Select(anchor => anchor.TextContent.Trim())];
        Assert.Equal(["Edit recipe", "Add recipe"], labels);
        Assert.Equal([_withRecipe, _withoutRecipe, _archived], Assert.Single(_costing.LookupCalls));
    }

    [Fact]
    public async Task ProductVariantsSection_Staff_NeitherShowsRecipeActionsNorAsksTheServerAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<ProductVariantsSection> section = _context.Render<ProductVariantsSection>(parameters => parameters
            .Add(component => component.ProductId, Guid.NewGuid()));

        Assert.Empty(section.FindAll("a[aria-label*='recipe']"));
        Assert.Empty(_costing.LookupCalls);
        Assert.NotEmpty(section.FindAll("a[aria-label^='Edit variant']"));
    }

    [Fact]
    public async Task ProductVariantsSection_LookupFails_StillListsVariantsWithoutRecipeActionsAsync()
    {
        await SignInAsync("Owner");
        _costing.LookupFails = true;

        IRenderedComponent<ProductVariantsSection> section = _context.Render<ProductVariantsSection>(parameters => parameters
            .Add(component => component.ProductId, Guid.NewGuid()));

        Assert.Empty(section.FindAll("a[aria-label*='recipe']"));
        Assert.Equal(3, section.FindAll("a[aria-label^='Edit variant']").Count);
    }

    [Fact]
    public async Task VariantList_Owner_ShowsAddOrEditRecipePerActiveVariantAsync()
    {
        await SignInAsync("Owner");

        IRenderedComponent<VariantList> page = _context.Render<VariantList>();

        string[] labels = [.. page.FindAll("a[aria-label*='recipe']").Select(anchor => anchor.TextContent.Trim())];
        Assert.Equal(["Edit recipe", "Add recipe"], labels);
    }

    [Fact]
    public async Task VariantList_Staff_ShowsNoRecipeActionsAsync()
    {
        await SignInAsync("Staff");

        IRenderedComponent<VariantList> page = _context.Render<VariantList>();

        Assert.Empty(page.FindAll("a[aria-label*='recipe']"));
        Assert.Empty(_costing.LookupCalls);
    }

    private async Task SignInAsync(string role)
    {
        var session = new AuthSession(new FixedRoleAuthClient(role));
        await session.RefreshAsync();
        _context.Services.AddSingleton(session);
    }

    private static VariantResponse Variant(Guid id, string sku, bool isActive) => new()
    {
        VariantId = id,
        ProductId = Guid.NewGuid(),
        Sku = sku,
        TrackingMode = "Quantity",
        UnitOfMeasure = "each",
        Currency = "USD",
        IsActive = isActive,
        ETag = "\"variant\"",
    };
}
