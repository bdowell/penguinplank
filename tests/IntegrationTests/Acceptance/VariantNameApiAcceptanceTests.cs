using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Verifies the Variant_Name behavior of the catalog API (catalog-csv-import requirements 20.2,
/// 20.3, 20.4, 20.5, 20.7, 20.9): a variant can be created with an optional name of at most 200
/// characters, an edit that omits the name leaves it unchanged, a blank name clears it, a
/// name-only edit changes the ETag and a stale <c>If-Match</c> is refused with 412, Staff see the
/// name, and a request body without <c>Name</c> is still accepted.
/// </summary>
/// <remarks>
/// The tests drive the real API in-process against a real isolated SQL Server database built from
/// the actual migrations (coding-standards §7).
/// </remarks>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class VariantNameApiAcceptanceTests
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";
    private const string StaffPassword = "Staff!Password#2025";
    private const int MaximumNameLength = 200;

    private readonly AcceptanceApiFactory _factory;

    public VariantNameApiAcceptanceTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task CreateVariant_WithName_PersistsTrimmedNameAndReturnsItOnReadAsync()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid productId = await SeedProductAsync();

        // Act
        HttpResponseMessage created = await CreateVariantAsync(client, productId, "  Walnut / Small  ");
        Guid variantId = await ReadCreatedIdAsync(created);
        JsonElement variant = await GetVariantAsync(client, variantId);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("Walnut / Small", variant.GetProperty("name").GetString());
    }

    [Fact]
    public async Task CreateVariant_NameOverMaximumLength_Returns400AndCreatesNothingAsync()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid productId = await SeedProductAsync();
        string sku = NewSku();

        // Act
        using HttpResponseMessage response = await CreateVariantAsync(
            client,
            productId,
            new string('n', MaximumNameLength + 1),
            sku);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(await VariantSkuExistsAsync(sku));
    }

    [Fact]
    public async Task CreateVariant_NameAtMaximumLength_IsAcceptedAsync()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid productId = await SeedProductAsync();

        // Act
        using HttpResponseMessage response = await CreateVariantAsync(client, productId, new string('n', MaximumNameLength));

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task CreateVariant_BodyWithoutName_IsAcceptedWithNoNameAsync()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid productId = await SeedProductAsync();

        // Act
        HttpResponseMessage created = await CreateVariantAsync(client, productId, name: null);
        Guid variantId = await ReadCreatedIdAsync(created);
        JsonElement variant = await GetVariantAsync(client, variantId);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(IsAbsent(variant, "name"));
    }

    [Fact]
    public async Task UpdateVariant_OmittingName_LeavesNameUnchangedAsync()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await CreateNamedVariantAsync(client, "Oak / Large");
        string eTag = await GetETagAsync(client, variantId);

        // Act
        using HttpResponseMessage response = await PatchVariantAsync(client, variantId, new { unitOfMeasure = "set" }, eTag);
        JsonElement variant = await GetVariantAsync(client, variantId);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Oak / Large", variant.GetProperty("name").GetString());
        Assert.Equal("set", variant.GetProperty("unitOfMeasure").GetString());
    }

    [Fact]
    public async Task UpdateVariant_BlankName_ClearsNameAsync()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await CreateNamedVariantAsync(client, "Cherry / Medium");
        string eTag = await GetETagAsync(client, variantId);

        // Act
        using HttpResponseMessage response = await PatchVariantAsync(client, variantId, new { unitOfMeasure = "each", name = "   " }, eTag);
        JsonElement variant = await GetVariantAsync(client, variantId);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(IsAbsent(variant, "name"));
    }

    [Fact]
    public async Task UpdateVariant_NameOverMaximumLength_Returns400AndKeepsNameAsync()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await CreateNamedVariantAsync(client, "Maple / Small");
        string eTag = await GetETagAsync(client, variantId);

        // Act
        using HttpResponseMessage response = await PatchVariantAsync(
            client,
            variantId,
            new { unitOfMeasure = "each", name = new string('n', MaximumNameLength + 1) },
            eTag);
        JsonElement variant = await GetVariantAsync(client, variantId);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Maple / Small", variant.GetProperty("name").GetString());
    }

    [Fact]
    public async Task UpdateVariant_NameOnlyChange_ChangesETagAndStaleIfMatchReturns412Async()
    {
        // Arrange
        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await CreateNamedVariantAsync(client, "Ash / Small");
        string staleETag = await GetETagAsync(client, variantId);

        // Act
        using HttpResponseMessage first = await PatchVariantAsync(client, variantId, new { unitOfMeasure = "each", name = "Ash / Large" }, staleETag);
        string currentETag = await GetETagAsync(client, variantId);
        using HttpResponseMessage stale = await PatchVariantAsync(client, variantId, new { unitOfMeasure = "each", name = "Ash / Medium" }, staleETag);
        JsonElement variant = await GetVariantAsync(client, variantId);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.NotEqual(staleETag, currentETag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal("Ash / Large", variant.GetProperty("name").GetString());
    }

    [Fact]
    public async Task GetVariant_AsStaff_IncludesNameAsync()
    {
        // Arrange
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid variantId = await CreateNamedVariantAsync(owner, "Walnut / Staff visible");
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            _factory,
            $"staff-{Guid.NewGuid():N}@penguinplank.test",
            StaffPassword);

        // Act
        JsonElement variant = await GetVariantAsync(staff, variantId);

        // Assert
        Assert.Equal("Walnut / Staff visible", variant.GetProperty("name").GetString());
    }

    private static bool IsAbsent(JsonElement element, string propertyName) =>
        !element.TryGetProperty(propertyName, out JsonElement value) || value.ValueKind == JsonValueKind.Null;

    private static async Task<HttpResponseMessage> CreateVariantAsync(
        HttpClient client,
        Guid productId,
        string? name,
        string? sku = null)
    {
        string token = await AcceptanceApiSession.FetchCsrfTokenAsync(client);
        Dictionary<string, object?> body = new()
        {
            ["productId"] = productId,
            ["sku"] = sku ?? NewSku(),
            ["trackingMode"] = "Quantity",
            ["unitOfMeasure"] = "each",
        };

        if (name is not null)
        {
            body["name"] = name;
        }

        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/variants")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        request.Headers.Add(CsrfHeaderName, token);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PatchVariantAsync(HttpClient client, Guid variantId, object body, string eTag)
    {
        string token = await AcceptanceApiSession.FetchCsrfTokenAsync(client);
        HttpRequestMessage request = new(HttpMethod.Patch, $"/api/v1/variants/{variantId}")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        request.Headers.Add(CsrfHeaderName, token);
        request.Headers.TryAddWithoutValidation("If-Match", eTag);
        return await client.SendAsync(request);
    }

    private static async Task<Guid> ReadCreatedIdAsync(HttpResponseMessage created)
    {
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using Stream stream = await created.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> GetVariantAsync(HttpClient client, Guid variantId)
    {
        using HttpResponseMessage response = await client.GetAsync($"/api/v1/variants/{variantId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }

    private static async Task<string> GetETagAsync(HttpClient client, Guid variantId)
    {
        using HttpResponseMessage response = await client.GetAsync($"/api/v1/variants/{variantId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(
            response.Headers.NonValidated.TryGetValues("ETag", out var values),
            "The read response carried no ETag header.");
        return values.ToString();
    }

    private static string NewSku() => $"SKU-VN-{Guid.NewGuid():N}";

    private async Task<Guid> CreateNamedVariantAsync(HttpClient client, string name)
    {
        Guid productId = await SeedProductAsync();
        HttpResponseMessage created = await CreateVariantAsync(client, productId, name);
        return await ReadCreatedIdAsync(created);
    }

    private async Task<Guid> SeedProductAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        Product product = new()
        {
            Id = Guid.NewGuid(),
            Name = $"Variant name seed {Guid.NewGuid():N}",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };

        context.Products.Add(product);
        await context.SaveChangesAsync();
        return product.Id;
    }

    private async Task<bool> VariantSkuExistsAsync(string sku)
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return context.ProductVariants.Any(v => v.Sku == sku);
    }
}
