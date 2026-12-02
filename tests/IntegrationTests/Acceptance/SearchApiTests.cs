using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of <c>GET /api/v1/search</c> over the real HTTP pipeline and an isolated SQL Server database:
/// matching by SKU, piece code, product name, and Event name, literal handling of LIKE metacharacters, server-side
/// paging with a total count, stable order, Staff safety, validation, and rate limiting (requirements 13.6 to 13.8).
/// </summary>
/// <remarks>The database is shared by the collection, so every test searches for its own unique token.</remarks>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class SearchApiTests
{
    private const string Password = "Staff!Member#2025";
    private const string Route = "/api/v1/search";
    private static readonly string[] s_ownerOnlyNameParts = ["fee", "cost", "price", "margin", "profit", "note"];

    private readonly AcceptanceApiFactory _factory;

    public SearchApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Search_AsStaff_FindsEachKindAndReturnsNoOwnerOnlyFieldsAsync()
    {
        string token = NewToken();
        using HttpClient staff = await NewStaffAsync();
        var product = NewProduct($"{token} walnut board");
        ProductVariant variant = NewVariant(product.Id, $"{token}-SKU");
        var piece = new ProductPiece { Id = Guid.NewGuid(), VariantId = variant.Id, PieceCode = $"{token}-P1", PublicationState = PublicationState.Draft };
        Event market = NewEvent($"{token} pier market");
        await using (PenguinPlankDbContext context = _factory.CreateContext())
        {
            context.Products.Add(product);
            context.ProductVariants.Add(variant);
            context.ProductPieces.Add(piece);
            context.Events.Add(market);
            await context.SaveChangesAsync();
        }

        JsonElement body = await GetOkAsync(staff, $"{Route}?q={token}");

        JsonElement[] items = [.. body.GetProperty("items").EnumerateArray()];
        Assert.Equal(4, body.GetProperty("totalCount").GetInt64());
        Assert.Equal(["Product", "Variant", "Piece", "Event"], items.Select(item => item.GetProperty("kind").GetString()));
        Assert.Equal([product.Id, variant.Id, piece.Id, market.Id], items.Select(item => item.GetProperty("id").GetGuid()));
        Assert.Equal($"/api/v1/events/{market.Id}", items[3].GetProperty("link").GetString());
        Assert.Equal("Pier 39", items[3].GetProperty("subtitle").GetString());
        Assert.Empty(OwnerOnlyPropertyNames(body));
    }

    [Fact]
    public async Task Search_AsOwner_IsAllowedAsync()
    {
        string token = NewToken();
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        await SeedProductsAsync($"{token} oak", 1);

        JsonElement body = await GetOkAsync(owner, $"{Route}?q={token}");

        Assert.Equal(1, body.GetProperty("totalCount").GetInt64());
    }

    [Fact]
    public async Task Search_PercentAndUnderscore_MatchLiterallyAsync()
    {
        string token = NewToken();
        using HttpClient staff = await NewStaffAsync();
        var percent = NewProduct($"{token} 50% off");
        var percentDecoy = NewProduct($"{token} 50X off");
        var underscore = NewProduct($"{token} a_b");
        var underscoreDecoy = NewProduct($"{token} aXb");
        var bracket = NewProduct($"{token} [x]");
        var bracketDecoy = NewProduct($"{token} x");
        await using (PenguinPlankDbContext context = _factory.CreateContext())
        {
            context.Products.AddRange(percent, percentDecoy, underscore, underscoreDecoy, bracket, bracketDecoy);
            await context.SaveChangesAsync();
        }

        Assert.Equal([percent.Id], await IdsAsync(staff, $"{Route}?q={Uri.EscapeDataString(token + " 50%")}"));
        Assert.Equal([underscore.Id], await IdsAsync(staff, $"{Route}?q={Uri.EscapeDataString(token + " a_b")}"));
        Assert.Equal([bracket.Id], await IdsAsync(staff, $"{Route}?q={Uri.EscapeDataString(token + " [x]")}"));
        Assert.Empty(await IdsAsync(staff, $"{Route}?q={Uri.EscapeDataString(token + " %%")}"));
    }

    [Fact]
    public async Task Search_SqlInjectionText_IsTreatedAsLiteralAsync()
    {
        using HttpClient staff = await NewStaffAsync();

        JsonElement body = await GetOkAsync(staff, $"{Route}?q={Uri.EscapeDataString("'; DROP TABLE Products; --")}");

        Assert.Equal(0, body.GetProperty("totalCount").GetInt64());
    }

    [Fact]
    public async Task Search_Paging_DefaultsTo50ClampsTo200AndKeepsAStableOrderAsync()
    {
        string token = NewToken();
        using HttpClient staff = await NewStaffAsync();
        await SeedProductsAsync($"{token} item", 205);

        JsonElement first = await GetOkAsync(staff, $"{Route}?q={token}");
        JsonElement clamped = await GetOkAsync(staff, $"{Route}?q={token}&pageSize=5000");
        JsonElement rest = await GetOkAsync(staff, $"{Route}?q={token}&pageSize=200&page=2");
        JsonElement second = await GetOkAsync(staff, $"{Route}?q={token}&page=2");

        Assert.Equal((205L, 1, 50, 50), Paging(first));
        Assert.Equal((205L, 1, 200, 200), Paging(clamped));
        Assert.Equal((205L, 2, 200, 5), Paging(rest));
        Guid[] firstIds = Ids(first);
        Guid[] secondIds = Ids(second);
        Assert.Empty(firstIds.Intersect(secondIds));
        Assert.Equal(Ids(clamped).Take(50), firstIds);
        Assert.Equal(Ids(clamped).Skip(50).Take(50), secondIds);
        Assert.Equal(205, Ids(clamped).Concat(Ids(rest)).Distinct().Count());
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=")]
    [InlineData("?q=%20%20")]
    public async Task Search_MissingOrBlankTerm_ReturnsValidationProblemAsync(string query)
    {
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage response = await staff.GetAsync(Route + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_TermOverMaximumLength_ReturnsValidationProblemAsync()
    {
        using HttpClient staff = await NewStaffAsync();

        using HttpResponseMessage response = await staff.GetAsync($"{Route}?q={new string('a', 101)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Search_WithoutASession_IsUnauthorizedAsync()
    {
        using HttpClient anonymous = _factory.CreateApiClient();

        using HttpResponseMessage response = await anonymous.GetAsync($"{Route}?q=x");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Search_Route_IsRateLimited()
    {
        RouteEndpoint endpoint = Assert.Single(
            _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            candidate => candidate.RoutePattern.RawText == Route);

        Assert.Equal("costly", endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
    }

    private static string NewToken() => $"zq{Guid.NewGuid():N}";

    private static (long Total, int Page, int Size, int Count) Paging(JsonElement body) =>
        (
            body.GetProperty("totalCount").GetInt64(),
            body.GetProperty("pageNumber").GetInt32(),
            body.GetProperty("pageSize").GetInt32(),
            body.GetProperty("items").GetArrayLength());

    private static Guid[] Ids(JsonElement body) =>
        [.. body.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

    private static async Task<Guid[]> IdsAsync(HttpClient client, string url) => Ids(await GetOkAsync(client, url));

    private static async Task<JsonElement> GetOkAsync(HttpClient client, string url)
    {
        using HttpResponseMessage response = await client.GetAsync(url);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static List<string> OwnerOnlyPropertyNames(JsonElement element)
    {
        List<string> found = [];
        Collect(element, found);
        return found;

        static void Collect(JsonElement node, List<string> found)
        {
            switch (node.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (JsonProperty property in node.EnumerateObject())
                    {
                        if (s_ownerOnlyNameParts.Any(part => property.Name.Contains(part, StringComparison.OrdinalIgnoreCase)))
                        {
                            found.Add(property.Name);
                        }

                        Collect(property.Value, found);
                    }

                    break;
                case JsonValueKind.Array:
                    foreach (JsonElement item in node.EnumerateArray())
                    {
                        Collect(item, found);
                    }

                    break;
            }
        }
    }

    private Task<HttpClient> NewStaffAsync() =>
        AcceptanceApiSession.AuthenticateNewStaffAsync(_factory, $"staff-{Guid.NewGuid():N}@penguinplank.test", Password);

    private async Task SeedProductsAsync(string namePrefix, int count)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        context.Products.AddRange(Enumerable.Range(0, count).Select(index => NewProduct($"{namePrefix} {index:D3}")));
        await context.SaveChangesAsync();
    }

    private static Product NewProduct(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, PublicationState = PublicationState.Draft, ActiveFlag = true };

    private static ProductVariant NewVariant(Guid productId, string sku) =>
        new()
        {
            Id = Guid.NewGuid(),
            ProductId = productId,
            Sku = sku,
            Name = "Large",
            TrackingMode = TrackingMode.Serialized,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };

    private static Event NewEvent(string name) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = name,
            Venue = "Pier 39",
            Timezone = "America/Los_Angeles",
            StartDate = DateTimeOffset.UtcNow.AddDays(5),
            EndDate = DateTimeOffset.UtcNow.AddDays(5).AddHours(8),
            ApplicationFee = 25m,
            BoothFee = 150m,
            Notes = "internal",
        };
}
