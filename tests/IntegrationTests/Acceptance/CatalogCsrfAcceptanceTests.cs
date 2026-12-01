using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Verifies decision D10 of the catalog-csv-import spec (requirements 13.4, 14.10, 19.4): every
/// mutating catalog route validates the CSRF (antiforgery) token before doing any work. A request
/// without a valid token is rejected with the existing 400 ProblemDetails and changes nothing,
/// while a request carrying a valid token still succeeds for both Owner and Staff.
/// </summary>
/// <remarks>
/// The tests drive the real API in-process against a real isolated SQL Server database built from
/// the actual migrations (coding-standards §7). Every route is exercised with a missing token and
/// with a syntactically wrong token, and then with a token fetched from <c>GET /auth/csrf</c> after
/// sign-in. The persisted state is compared before and after each rejected request.
/// </remarks>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class CatalogCsrfAcceptanceTests
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";
    private const string StaffPassword = "Staff!Password#2025";
    private const string InvalidToken = "not-a-valid-csrf-token";

    private readonly AcceptanceApiFactory _factory;

    public CatalogCsrfAcceptanceTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>The mutating catalog routes protected by the CSRF guard.</summary>
    public enum CatalogRoute
    {
        CreateProduct,
        UpdateProduct,
        CreateVariant,
        UpdateVariant,
        CreatePiece,
        AddCareVersion,
    }

    /// <summary>How the CSRF token is presented on a request.</summary>
    public enum TokenMode
    {
        Missing,
        Invalid,
    }

    /// <summary>Every route and role combination for the success case.</summary>
    public static TheoryData<string, CatalogRoute> AcceptedCases => BuildRoleRouteCases();

    /// <summary>Every route, role, and bad-token combination for the rejection case.</summary>
    public static TheoryData<string, CatalogRoute, TokenMode> RejectedCases
    {
        get
        {
            TheoryData<string, CatalogRoute, TokenMode> data = [];
            foreach (string role in new[] { "Owner", "Staff" })
            {
                foreach (CatalogRoute route in Enum.GetValues<CatalogRoute>())
                {
                    foreach (TokenMode mode in Enum.GetValues<TokenMode>())
                    {
                        data.Add(role, route, mode);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RejectedCases))]
    public async Task MutatingRoute_WithoutValidCsrfToken_IsRejectedAndChangesNothingAsync(
        string role,
        CatalogRoute route,
        TokenMode tokenMode)
    {
        // Arrange
        using HttpClient client = await SignInAsync(role);
        Seed seed = await SeedAsync();
        string? ifMatch = await FetchIfMatchAsync(client, route, seed);
        CatalogSnapshot before = await TakeSnapshotAsync(seed);
        string? token = tokenMode == TokenMode.Invalid ? InvalidToken : null;

        // Act
        using HttpRequestMessage request = BuildRequest(route, seed, token, ifMatch);
        using HttpResponseMessage response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await ReadJsonAsync(response);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Contains("CSRF", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(before, await TakeSnapshotAsync(seed));
    }

    [Theory]
    [MemberData(nameof(AcceptedCases))]
    public async Task MutatingRoute_WithValidCsrfToken_SucceedsAsync(string role, CatalogRoute route)
    {
        // Arrange
        using HttpClient client = await SignInAsync(role);
        Seed seed = await SeedAsync();
        string? ifMatch = await FetchIfMatchAsync(client, route, seed);
        string token = await AcceptanceApiSession.FetchCsrfTokenAsync(client);

        // Act
        using HttpRequestMessage request = BuildRequest(route, seed, token, ifMatch);
        using HttpResponseMessage response = await client.SendAsync(request);

        // Assert
        HttpStatusCode expected = ExpectedSuccessStatus(route);
        Assert.True(
            response.StatusCode == expected,
            $"Expected {expected} but received {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static TheoryData<string, CatalogRoute> BuildRoleRouteCases()
    {
        TheoryData<string, CatalogRoute> data = [];
        foreach (string role in new[] { "Owner", "Staff" })
        {
            foreach (CatalogRoute route in Enum.GetValues<CatalogRoute>())
            {
                data.Add(role, route);
            }
        }

        return data;
    }

    private static HttpStatusCode ExpectedSuccessStatus(CatalogRoute route) => route switch
    {
        CatalogRoute.UpdateProduct or CatalogRoute.UpdateVariant => HttpStatusCode.NoContent,
        _ => HttpStatusCode.Created,
    };

    private static HttpRequestMessage BuildRequest(CatalogRoute route, Seed seed, string? token, string? ifMatch)
    {
        string suffix = Guid.NewGuid().ToString("N");
        (HttpMethod method, string uri, object body) = route switch
        {
            CatalogRoute.CreateProduct => (HttpMethod.Post, "/api/v1/products", (object)new { name = $"Csrf product {suffix}" }),
            CatalogRoute.UpdateProduct => (HttpMethod.Patch, $"/api/v1/products/{seed.ProductId}", new { name = $"Csrf renamed {suffix}" }),
            CatalogRoute.CreateVariant => (HttpMethod.Post, "/api/v1/variants", new
            {
                productId = seed.ProductId,
                sku = $"SKU-CSRF-{suffix}",
                trackingMode = "Quantity",
                unitOfMeasure = "each",
            }),
            CatalogRoute.UpdateVariant => (HttpMethod.Patch, $"/api/v1/variants/{seed.VariantId}", new { unitOfMeasure = "set" }),
            CatalogRoute.CreatePiece => (HttpMethod.Post, "/api/v1/pieces", new { variantId = seed.VariantId, pieceCode = $"PC-CSRF-{suffix}" }),
            CatalogRoute.AddCareVersion => (HttpMethod.Post, $"/api/v1/care-profiles/{seed.CareProfileId}/versions", new { guidance = $"Care {suffix}" }),
            _ => throw new ArgumentOutOfRangeException(nameof(route), route, "Unknown catalog route."),
        };

        HttpRequestMessage request = new(method, uri) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        if (token is not null)
        {
            request.Headers.Add(CsrfHeaderName, token);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return request;
    }

    private static async Task<string?> FetchIfMatchAsync(HttpClient client, CatalogRoute route, Seed seed)
    {
        string? uri = route switch
        {
            CatalogRoute.UpdateProduct => $"/api/v1/products/{seed.ProductId}",
            CatalogRoute.UpdateVariant => $"/api/v1/variants/{seed.VariantId}",
            _ => null,
        };

        if (uri is null)
        {
            return null;
        }

        using HttpResponseMessage response = await client.GetAsync(uri);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(
            response.Headers.NonValidated.TryGetValues("ETag", out HeaderStringValues values),
            "The read response carried no ETag header.");
        return values.ToString();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private async Task<HttpClient> SignInAsync(string role) => role == "Owner"
        ? await AcceptanceApiSession.AuthenticateOwnerAsync(_factory)
        : await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            StaffPassword);

    private async Task<Seed> SeedAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();

        CareProfile careProfile = new()
        {
            Id = Guid.NewGuid(),
            Name = $"Csrf care {Guid.NewGuid():N}",
            ActiveFlag = true,
        };

        Product product = new()
        {
            Id = Guid.NewGuid(),
            Name = $"Csrf seed {Guid.NewGuid():N}",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };

        ProductVariant variant = new()
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-CSRF-SEED-{Guid.NewGuid():N}",
            TrackingMode = TrackingMode.Serialized,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };

        context.CareProfiles.Add(careProfile);
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();

        return new Seed(product.Id, variant.Id, careProfile.Id);
    }

    private async Task<CatalogSnapshot> TakeSnapshotAsync(Seed seed)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();

        return new CatalogSnapshot(
            await context.Products.CountAsync(),
            await context.ProductVariants.CountAsync(),
            await context.ProductPieces.CountAsync(),
            await context.CareProfileVersions.CountAsync(),
            await context.Products.Where(p => p.Id == seed.ProductId).Select(p => p.Name).SingleAsync(),
            await context.ProductVariants.Where(v => v.Id == seed.VariantId).Select(v => v.UnitOfMeasure).SingleAsync());
    }

    private sealed record Seed(Guid ProductId, Guid VariantId, Guid CareProfileId);

    private sealed record CatalogSnapshot(
        int ProductCount,
        int VariantCount,
        int PieceCount,
        int CareVersionCount,
        string ProductName,
        string VariantUnitOfMeasure);
}
