using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

[Collection(AcceptanceApiTestGroup.Name)]
public sealed class WoodTypeApiTests(AcceptanceApiFactory factory)
{
    private const string CostingRoute = "/api/v1/costing";
    private const string Route = CostingRoute + "/wood-types";

    [Fact]
    public async Task WoodTypes_CreateListReplayEditArchiveAndStaleEdit_PersistAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        string name = $"Maple-{Guid.NewGuid():N}";
        string key = Guid.NewGuid().ToString();
        var body = new WoodTypeContract { Name = $"  {name}  ", PricePerBoardFoot = 9.5m };

        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, string.Empty, body, key);
        using HttpResponseMessage replay = await SendAsync(owner, HttpMethod.Post, string.Empty, body, key);
        using HttpResponseMessage changedReplay = await SendAsync(owner, HttpMethod.Post, string.Empty, body with { PricePerBoardFoot = 10m }, key);
        using HttpResponseMessage duplicate = await SendAsync(owner, HttpMethod.Post, string.Empty, body, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changedReplay.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        WoodTypeResponse saved = Assert.Single(await ListAsync(owner, includeArchived: false), item => item.Name == name);
        Assert.Equal(9.5m, saved.PricePerBoardFoot);
        Assert.True(saved.IsActive);
        await using (PenguinPlankDbContext context = factory.CreateContext())
        {
            Assert.Equal(1, await context.WoodSpecies.CountAsync(wood => wood.Name == name));
        }

        var edit = new WoodTypeContract { Name = name, PricePerBoardFoot = 11.25m, IsActive = true };
        using HttpResponseMessage missingVersion = await SendAsync(owner, HttpMethod.Put, $"/{saved.Id}", edit);
        using HttpResponseMessage updated = await SendAsync(owner, HttpMethod.Put, $"/{saved.Id}", edit, ifMatch: saved.ETag);
        using HttpResponseMessage stale = await SendAsync(
            owner, HttpMethod.Put, $"/{saved.Id}", edit with { PricePerBoardFoot = 1m }, ifMatch: saved.ETag);

        Assert.Equal(HttpStatusCode.BadRequest, missingVersion.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        WoodTypeResponse edited = Assert.Single(await ListAsync(owner, includeArchived: false), item => item.Name == name);
        Assert.Equal(11.25m, edited.PricePerBoardFoot);
        Assert.NotEqual(saved.ETag, edited.ETag);

        using HttpResponseMessage archived = await SendAsync(
            owner, HttpMethod.Put, $"/{saved.Id}", edit with { IsActive = false }, ifMatch: edited.ETag);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        Assert.DoesNotContain(await ListAsync(owner, includeArchived: false), item => item.Name == name);
        Assert.False(Assert.Single(await ListAsync(owner, includeArchived: true), item => item.Name == name).IsActive);
    }

    [Fact]
    public async Task WoodTypes_RenameToExistingNameOrInvalidValues_AreRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        string first = $"First-{Guid.NewGuid():N}";
        string second = $"Second-{Guid.NewGuid():N}";
        await CreateAsync(owner, first, 5m);
        await CreateAsync(owner, second, 6m);
        WoodTypeResponse target = Assert.Single(await ListAsync(owner, includeArchived: false), item => item.Name == second);

        using HttpResponseMessage rename = await SendAsync(
            owner, HttpMethod.Put, $"/{target.Id}", new WoodTypeContract { Name = first, PricePerBoardFoot = 6m }, ifMatch: target.ETag);
        using HttpResponseMessage negative = await SendAsync(
            owner, HttpMethod.Post, string.Empty, new WoodTypeContract { Name = $"Neg-{Guid.NewGuid():N}", PricePerBoardFoot = -1m }, Guid.NewGuid().ToString());
        using HttpResponseMessage unpriced = await SendAsync(
            owner, HttpMethod.Post, string.Empty, new WoodTypeContract { Name = $"None-{Guid.NewGuid():N}" }, Guid.NewGuid().ToString());
        using HttpResponseMessage blank = await SendAsync(
            owner, HttpMethod.Post, string.Empty, new WoodTypeContract { Name = " ", PricePerBoardFoot = 1m }, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.BadRequest, rename.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unpriced.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Equal(second, Assert.Single(await ListAsync(owner, includeArchived: false), item => item.Id == target.Id).Name);
    }

    [Fact]
    public async Task WoodTypes_StaffMissingCsrfAndMissingKey_AreRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");
        var body = new WoodTypeContract { Name = $"Walnut-{Guid.NewGuid():N}", PricePerBoardFoot = 14m };

        using HttpResponseMessage staffRead = await staff.GetAsync(Route);
        using HttpResponseMessage staffWrite = await SendAsync(staff, HttpMethod.Post, string.Empty, body, Guid.NewGuid().ToString());
        using HttpResponseMessage noCsrf = await SendAsync(owner, HttpMethod.Post, string.Empty, body, Guid.NewGuid().ToString(), csrf: false);
        using HttpResponseMessage noKey = await SendAsync(owner, HttpMethod.Post, string.Empty, body);

        Assert.Equal(HttpStatusCode.Forbidden, staffRead.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffWrite.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.DoesNotContain(await ListAsync(owner, includeArchived: true), item => item.Name == body.Name);
    }

    [Fact]
    public async Task Recipes_UsingAListedWoodType_ReuseItAndArchivedWoodIsRefusedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        string name = $"Cherry-{Guid.NewGuid():N}";
        await CreateAsync(owner, name, 8m);
        Guid variant = await SeedVariantAsync();

        using HttpResponseMessage recipe = await SendAsync(
            owner, HttpMethod.Post, $"/recipes/{variant}", Recipe(name.ToLowerInvariant()), Guid.NewGuid().ToString(), baseRoute: CostingRoute);

        Assert.Equal(HttpStatusCode.NoContent, recipe.StatusCode);
        await using (PenguinPlankDbContext context = factory.CreateContext())
        {
            Assert.Equal(1, await context.WoodSpecies.CountAsync(wood => wood.Name == name));
        }

        WoodTypeResponse listed = Assert.Single(await ListAsync(owner, includeArchived: false), item => item.Name == name);
        using HttpResponseMessage archive = await SendAsync(
            owner, HttpMethod.Put, $"/{listed.Id}", new WoodTypeContract { Name = name, PricePerBoardFoot = 8m, IsActive = false }, ifMatch: listed.ETag);
        Guid another = await SeedVariantAsync();
        using HttpResponseMessage refused = await SendAsync(
            owner, HttpMethod.Post, $"/recipes/{another}", Recipe(name), Guid.NewGuid().ToString(), baseRoute: CostingRoute);

        Assert.Equal(HttpStatusCode.NoContent, archive.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }

    private static LumberRecipeContract Recipe(string wood) => new()
    {
        Parts =
        [
            new()
            {
                Name = "Main", Quantity = 1, Grain = "Edge", LengthInches = 12, WidthInches = 12, ThicknessInches = 1,
                Strips = [new() { Wood = wood, Count = 1, WidthInches = 12, PricePerBoardFoot = 8m }],
            },
        ],
    };

    private static async Task CreateAsync(HttpClient client, string name, decimal price)
    {
        using HttpResponseMessage response = await SendAsync(
            client, HttpMethod.Post, string.Empty, new WoodTypeContract { Name = name, PricePerBoardFoot = price }, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<IReadOnlyList<WoodTypeResponse>> ListAsync(HttpClient client, bool includeArchived)
    {
        WoodTypeListResponse? list = await client.GetFromJsonAsync<WoodTypeListResponse>($"{Route}?includeArchived={includeArchived.ToString().ToLowerInvariant()}");
        return list!.Items;
    }

    private async Task<Guid> SeedVariantAsync()
    {
        await using PenguinPlankDbContext context = factory.CreateContext();
        var product = new Product { Id = Guid.NewGuid(), Name = "Wood type board", PublicationState = PublicationState.Draft, ActiveFlag = true };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"WOOD-{Guid.NewGuid():N}",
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
        string? key = null, string? ifMatch = null, bool csrf = true, string baseRoute = Route)
    {
        using var request = new HttpRequestMessage(method, baseRoute + path) { Content = JsonContent.Create(body) };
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
