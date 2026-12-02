using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// End-to-end tests of the catalog import review over the real HTTP pipeline and an isolated SQL Server database. They
/// cover two regressions: an upload without the optional <c>includeArchived</c> parameter was rejected with an empty 400,
/// and every decision edit was refused as stale because the stored version was compared as text with the unquoted
/// <c>If-Match</c> value.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ImportDecisionsApiTests
{
    private const string PreviewsRoute = "/api/v1/catalog-imports/previews";

    private readonly AcceptanceApiFactory _factory;

    public ImportDecisionsApiTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Upload_WithoutIncludeArchivedParameter_CreatesThePreviewAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await SeedShopifyConnectionAsync();

        using HttpResponseMessage created = await UploadAsync(owner, connectionId);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False((await ReadJsonAsync(created)).GetProperty("includeArchived").GetBoolean());
    }

    [Fact]
    public async Task UpdateDecisions_WithTheVersionFromTheUpload_SavesEveryTypeChoiceAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await SeedShopifyConnectionAsync();
        using HttpResponseMessage created = await UploadAsync(owner, connectionId);
        JsonElement preview = await ReadJsonAsync(created);
        Guid previewId = preview.GetProperty("previewId").GetGuid();
        string[] typeKeys = [.. preview.GetProperty("typeTracking").EnumerateArray().Select(row => row.GetProperty("typeKey").GetString()!)];
        Assert.NotEmpty(typeKeys);

        // Save one choice at a time, as the page does, each with the version the previous response returned.
        string eTag = preview.GetProperty("eTag").GetString()!;
        List<object> choices = [];
        foreach (string typeKey in typeKeys)
        {
            choices.Add(new { typeKey, trackingMode = "Quantity" });
            using HttpRequestMessage put = new(HttpMethod.Put, $"{PreviewsRoute}/{previewId}/decisions")
            {
                Content = JsonContent.Create(new
                {
                    includeArchived = false,
                    typeTracking = choices,
                    acceptedSuggestionRecordNumbers = Array.Empty<int>(),
                    declinedSuggestionRecordNumbers = Array.Empty<int>(),
                    selectionOverrides = new Dictionary<string, bool>(),
                }),
            };
            put.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(owner));
            put.Headers.TryAddWithoutValidation("If-Match", eTag);
            put.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            using HttpResponseMessage saved = await owner.SendAsync(put);

            Assert.True(saved.StatusCode == HttpStatusCode.OK, $"Saving the choice for '{typeKey}' returned {(int)saved.StatusCode}: {await saved.Content.ReadAsStringAsync()}");
            eTag = (await ReadJsonAsync(saved)).GetProperty("eTag").GetString()!;
        }

        using HttpResponseMessage read = await owner.GetAsync($"{PreviewsRoute}/{previewId}");
        JsonElement current = await ReadJsonAsync(read);
        Assert.All(
            current.GetProperty("typeTracking").EnumerateArray(),
            row => Assert.Equal("Quantity", row.GetProperty("confirmedTrackingMode").GetString()));
    }

    private async Task<Guid> SeedShopifyConnectionAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var connection = new IntegrationConnection
        {
            Id = Guid.NewGuid(),
            Platform = "Shopify",
            Account = $"shop-{Guid.NewGuid():N}.myshopify.com",
            Scopes = "read",
            ApiVersion = "v1",
            EnabledCapabilities = "orders",
            CredentialReference = "vault://test/secret",
        };
        context.IntegrationConnections.Add(connection);
        await context.SaveChangesAsync();
        return connection.Id;
    }

    // Matches what the browser sends when "Include archived products" is unticked: no includeArchived parameter.
    private static async Task<HttpResponseMessage> UploadAsync(HttpClient owner, Guid connectionId)
    {
        using HttpRequestMessage upload = new(HttpMethod.Post, $"{PreviewsRoute}?connectionId={connectionId}&unitOfMeasure=each&fileName=export.csv")
        {
            Content = new ByteArrayContent(await File.ReadAllBytesAsync(FindFixture())),
        };
        upload.Content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        upload.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(owner));
        upload.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await owner.SendAsync(upload);
    }

    private static string FindFixture()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "tests", "Fixtures", "CatalogImport", "shopify-products-synthetic.csv");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("The synthetic Shopify export fixture was not found.");
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync();
        using JsonDocument document = await JsonDocument.ParseAsync(stream);
        return document.RootElement.Clone();
    }
}
