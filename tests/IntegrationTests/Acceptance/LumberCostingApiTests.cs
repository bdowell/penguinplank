using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

[Collection(AcceptanceApiTestGroup.Name)]
public sealed class LumberCostingApiTests(AcceptanceApiFactory factory)
{
    private const string Route = "/api/v1/costing";

    [Fact]
    public async Task Recipes_CreateReplayEstimateAndStaleEdit_PersistAtomicallyAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Guid first = await SeedVariantAsync();
        Guid second = await SeedVariantAsync();
        string maple = $"Maple-{Guid.NewGuid():N}";
        string walnut = $"Walnut-{Guid.NewGuid():N}";
        var firstRecipe = Recipe(10, Strip(maple, 1, 6, 10), Strip(walnut, 1, 6, 20));
        var secondRecipe = Recipe(0, Strip(maple.ToLowerInvariant(), 1, 12, 10));
        string key = Guid.NewGuid().ToString();

        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, $"/recipes/{first}", firstRecipe, key);
        using HttpResponseMessage replay = await SendAsync(owner, HttpMethod.Post, $"/recipes/{first}", firstRecipe, key);
        using HttpResponseMessage createdSecond = await SendAsync(owner, HttpMethod.Post, $"/recipes/{second}", secondRecipe, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, createdSecond.StatusCode);
        using HttpResponseMessage changedReplay = await SendAsync(owner, HttpMethod.Post, $"/recipes/{first}",
            Recipe(0, Strip(maple, 1, 12, 10)), key);
        Assert.Equal(HttpStatusCode.Conflict, changedReplay.StatusCode);

        LumberRecipeResponse saved = (await owner.GetFromJsonAsync<LumberRecipeResponse>($"{Route}/recipes/{first}"))!;
        Assert.Equal(2, saved.Recipe.Parts[0].Strips.Count);
        using HttpResponseMessage estimate = await SendAsync(owner, HttpMethod.Post, "/estimate", new LumberOrderContract
        {
            Items = [new() { VariantId = first, Quantity = 2 }, new() { VariantId = second, Quantity = 3 }],
        });
        Assert.Equal(HttpStatusCode.OK, estimate.StatusCode);
        LumberEstimateResponse result = (await estimate.Content.ReadFromJsonAsync<LumberEstimateResponse>())!;
        Assert.Equal(2, result.Requirements.Count);
        Assert.Equal(4.1m, result.Requirements.Single(item => item.Wood.Equals(maple, StringComparison.OrdinalIgnoreCase)).BoardFeet);
        Assert.Equal(22m, result.Requirements.Single(item => item.Wood.Equals(walnut, StringComparison.OrdinalIgnoreCase)).Cost);

        var edit = Recipe(10, Strip(maple, 1, 6, 11), Strip(walnut, 1, 6, 20));
        using HttpResponseMessage missingVersion = await SendAsync(owner, HttpMethod.Put, $"/recipes/{first}", edit);
        Assert.Equal(HttpStatusCode.BadRequest, missingVersion.StatusCode);
        using HttpResponseMessage updated = await SendAsync(owner, HttpMethod.Put, $"/recipes/{first}", edit, ifMatch: saved.ETag);
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        string uncommitted = $"Stale-{Guid.NewGuid():N}";
        using HttpResponseMessage stale = await SendAsync(owner, HttpMethod.Put, $"/recipes/{first}",
            Recipe(0, Strip(uncommitted, 1, 12, 1)), ifMatch: saved.ETag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        LumberRecipeResponse after = (await owner.GetFromJsonAsync<LumberRecipeResponse>($"{Route}/recipes/{first}"))!;
        Assert.NotEqual(saved.ETag, after.ETag);
        Assert.Equal(11m, after.Recipe.Parts[0].Strips.Single(item => item.Wood.Equals(maple, StringComparison.OrdinalIgnoreCase)).PricePerBoardFoot);
        await using PenguinPlankDbContext context = factory.CreateContext();
        Assert.False(await context.WoodSpecies.AnyAsync(wood => wood.Name == uncommitted));
    }

    [Fact]
    public async Task Recipes_TwoPartBreadBoard_EstimatesEveryPartAndRoundTripsTheOrderAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Guid variant = await SeedVariantAsync();
        string maple = $"Maple-{Guid.NewGuid():N}";
        string walnut = $"Walnut-{Guid.NewGuid():N}";
        var recipe = new LumberRecipeContract
        {
            Parts =
            [
                Part("Catcher base", 1, "Edge", 18, 12, 1, 10, Strip(maple, 2, 6, 10)),
                Part("Cutting top", 2, "End", 18, 12, 0.75m, 0, Strip(walnut, 1, 12, 20)),
            ],
        };

        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, $"/recipes/{variant}", recipe, Guid.NewGuid().ToString());
        LumberRecipeResponse saved = (await owner.GetFromJsonAsync<LumberRecipeResponse>($"{Route}/recipes/{variant}"))!;
        using HttpResponseMessage estimate = await SendAsync(owner, HttpMethod.Post, "/estimate", new LumberOrderContract
        {
            Items = [new() { VariantId = variant, Quantity = 3 }],
        });

        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        Assert.Equal(["Catcher base", "Cutting top"], saved.Recipe.Parts.Select(part => part.Name));
        Assert.Equal(["Edge", "End"], saved.Recipe.Parts.Select(part => part.Grain));
        Assert.Equal([1, 2], saved.Recipe.Parts.Select(part => part.Quantity));
        LumberEstimateResponse result = (await estimate.Content.ReadFromJsonAsync<LumberEstimateResponse>())!;
        LumberRequirementContract mapleRequirement = result.Requirements.Single(item => item.Wood.Equals(maple, StringComparison.OrdinalIgnoreCase));
        LumberRequirementContract walnutRequirement = result.Requirements.Single(item => item.Wood.Equals(walnut, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4.95m, mapleRequirement.BoardFeet);
        Assert.Equal(49.5m, mapleRequirement.Cost);
        Assert.Equal(6.75m, walnutRequirement.BoardFeet);
        Assert.Equal(135m, walnutRequirement.Cost);
    }

    [Fact]
    public async Task Recipes_EditingParts_RenamesReordersAndRemovesThemUnderTheLastVersionAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Guid variant = await SeedVariantAsync();
        string maple = $"Maple-{Guid.NewGuid():N}";
        var original = new LumberRecipeContract
        {
            Parts =
            [
                Part("Base", 1, "Edge", 12, 12, 1, 0, Strip(maple, 1, 12, 10)),
                Part("Top", 1, "End", 12, 12, 1, 0, Strip(maple, 1, 12, 10)),
            ],
        };
        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, $"/recipes/{variant}", original, Guid.NewGuid().ToString());
        LumberRecipeResponse saved = (await owner.GetFromJsonAsync<LumberRecipeResponse>($"{Route}/recipes/{variant}"))!;
        var reordered = new LumberRecipeContract
        {
            Parts =
            [
                Part("Top", 2, "End", 12, 12, 1, 5, Strip(maple, 1, 12, 10)),
                Part("Base", 1, "Edge", 12, 12, 1, 0, Strip(maple, 1, 12, 10)),
            ],
        };

        using HttpResponseMessage reorder = await SendAsync(owner, HttpMethod.Put, $"/recipes/{variant}", reordered, ifMatch: saved.ETag);
        LumberRecipeResponse afterReorder = (await owner.GetFromJsonAsync<LumberRecipeResponse>($"{Route}/recipes/{variant}"))!;
        var single = new LumberRecipeContract { Parts = [Part("Whole", 1, "Face", 12, 12, 1, 0, Strip(maple, 1, 12, 10))] };
        using HttpResponseMessage stale = await SendAsync(owner, HttpMethod.Put, $"/recipes/{variant}", single, ifMatch: saved.ETag);
        using HttpResponseMessage shrink = await SendAsync(owner, HttpMethod.Put, $"/recipes/{variant}", single, ifMatch: afterReorder.ETag);
        LumberRecipeResponse afterShrink = (await owner.GetFromJsonAsync<LumberRecipeResponse>($"{Route}/recipes/{variant}"))!;

        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, reorder.StatusCode);
        Assert.Equal(["Top", "Base"], afterReorder.Recipe.Parts.Select(part => part.Name));
        Assert.Equal(2, afterReorder.Recipe.Parts[0].Quantity);
        Assert.Equal(5m, afterReorder.Recipe.Parts[0].WastePercent);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, shrink.StatusCode);
        LumberPartContract only = Assert.Single(afterShrink.Recipe.Parts);
        Assert.Equal("Whole", only.Name);
        Assert.Equal("Face", only.Grain);
        await using PenguinPlankDbContext context = factory.CreateContext();
        Guid recipeId = await context.LumberRecipes.Where(item => item.VariantId == variant).Select(item => item.Id).SingleAsync();
        Assert.Equal(1, await context.LumberRecipeParts.CountAsync(part => part.LumberRecipeId == recipeId));
        Assert.Equal(1, await context.LumberRecipeStrips.CountAsync(strip => context.LumberRecipeParts.Any(part => part.Id == strip.LumberRecipePartId && part.LumberRecipeId == recipeId)));
    }

    [Fact]
    public async Task Recipes_InvalidPartLists_AreRejectedAndNothingIsSavedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Guid variant = await SeedVariantAsync();
        string maple = $"Maple-{Guid.NewGuid():N}";
        LumberPartContract Valid(string name) => Part(name, 1, "Edge", 12, 12, 1, 0, Strip(maple, 1, 12, 10));
        LumberRecipeContract[] invalid =
        [
            new() { Parts = [] },
            new() { Parts = [Valid("Same"), Valid("same")] },
            new() { Parts = [.. Enumerable.Range(0, 21).Select(index => Valid($"Part {index}"))] },
            new() { Parts = [Part("Zero", 0, "Edge", 12, 12, 1, 0, Strip(maple, 1, 12, 10))] },
            new() { Parts = [Part(" ", 1, "Edge", 12, 12, 1, 0, Strip(maple, 1, 12, 10))] },
            new() { Parts = [Part("Short", 1, "Edge", 12, 12, 1, 0, Strip(maple, 1, 6, 10))] },
            new() { Parts = [Part("Bad grain", 1, "Diagonal", 12, 12, 1, 0, Strip(maple, 1, 12, 10))] },
        ];

        foreach (LumberRecipeContract contract in invalid)
        {
            using HttpResponseMessage response = await SendAsync(owner, HttpMethod.Post, $"/recipes/{variant}", contract, Guid.NewGuid().ToString());
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using HttpResponseMessage missing = await owner.GetAsync($"{Route}/recipes/{variant}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task RecipeLookup_OwnerAsksAboutVariants_ReturnsOnlyThoseWithARecipeAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Guid withRecipe = await SeedVariantAsync();
        Guid withoutRecipe = await SeedVariantAsync();
        using HttpResponseMessage created = await SendAsync(
            owner, HttpMethod.Post, $"/recipes/{withRecipe}", Recipe(0, Strip($"Maple-{Guid.NewGuid():N}", 1, 12, 10)), Guid.NewGuid().ToString());

        LumberRecipeVariantsResponse? found = await owner.GetFromJsonAsync<LumberRecipeVariantsResponse>(
            $"{Route}/recipes/variants?variantIds={withRecipe}&variantIds={withoutRecipe}&variantIds={Guid.NewGuid()}");
        LumberRecipeVariantsResponse? none = await owner.GetFromJsonAsync<LumberRecipeVariantsResponse>($"{Route}/recipes/variants");

        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        Assert.Equal([withRecipe], found!.VariantIds);
        Assert.Empty(none!.VariantIds);
    }

    [Fact]
    public async Task RecipeLookup_StaffOrTooManyVariants_AreRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");
        string tooMany = string.Join('&', Enumerable.Range(0, 101).Select(_ => $"variantIds={Guid.NewGuid()}"));

        using HttpResponseMessage staffLookup = await staff.GetAsync($"{Route}/recipes/variants?variantIds={Guid.NewGuid()}");
        using HttpResponseMessage oversized = await owner.GetAsync($"{Route}/recipes/variants?{tooMany}");

        Assert.Equal(HttpStatusCode.Forbidden, staffLookup.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, oversized.StatusCode);
    }

    [Fact]
    public async Task Estimate_UnpricedWood_IsRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        Guid variant = await SeedVariantAsync();
        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, $"/recipes/{variant}",
            Recipe(0, Strip($"Unpriced-{Guid.NewGuid():N}", 1, 12, null)), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        using HttpResponseMessage estimate = await SendAsync(owner, HttpMethod.Post, "/estimate",
            new LumberOrderContract { Items = [new() { VariantId = variant, Quantity = 1 }] });
        Assert.Equal(HttpStatusCode.BadRequest, estimate.StatusCode);
    }

    [Fact]
    public async Task Costing_StaffAndMissingCsrf_AreRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");
        Guid variant = await SeedVariantAsync();
        using HttpResponseMessage staffRead = await staff.GetAsync($"{Route}/recipes/{variant}");
        using HttpResponseMessage staffWrite = await SendAsync(staff, HttpMethod.Post, $"/recipes/{variant}",
            Recipe(0, Strip("Maple", 1, 12, 10)), Guid.NewGuid().ToString());
        using HttpResponseMessage noCsrf = await SendAsync(owner, HttpMethod.Post, $"/recipes/{variant}",
            Recipe(0, Strip("Maple", 1, 12, 10)), Guid.NewGuid().ToString(), csrf: false);
        Assert.Equal(HttpStatusCode.Forbidden, staffRead.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffWrite.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
    }

    private static LumberRecipeContract Recipe(decimal waste, params LumberStripContract[] strips) => new()
    {
        Parts = [Part("Main", 1, "Edge", 12, 12, 1, waste, strips)],
    };

    private static LumberPartContract Part(string name, int quantity, string grain, decimal length, decimal width, decimal thickness, decimal waste, params LumberStripContract[] strips) => new()
    {
        Name = name,
        Quantity = quantity,
        Grain = grain,
        LengthInches = length,
        WidthInches = width,
        ThicknessInches = thickness,
        WastePercent = waste,
        Strips = strips,
    };

    private static LumberStripContract Strip(string wood, int count, decimal width, decimal? price) =>
        new() { Wood = wood, Count = count, WidthInches = width, PricePerBoardFoot = price };

    private async Task<Guid> SeedVariantAsync()
    {
        await using PenguinPlankDbContext context = factory.CreateContext();
        var product = new Product { Id = Guid.NewGuid(), Name = "Costing board", PublicationState = PublicationState.Draft, ActiveFlag = true };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"COST-{Guid.NewGuid():N}",
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, object body,
        string? key = null, string? ifMatch = null, bool csrf = true)
    {
        using var request = new HttpRequestMessage(method, Route + path) { Content = JsonContent.Create(body) };
        if (csrf)
        {
            request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        }
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }
        return await client.SendAsync(request);
    }
}
