using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>
/// A read-only client for the Shopify GraphQL Admin API. It sends only <c>query</c> operations, so it cannot write to Shopify.
/// </summary>
/// <remarks>
/// The access token is resolved on the server, sent only in the <c>X-Shopify-Access-Token</c> header to the
/// connection's <c>*.myshopify.com</c> host, and never appears in a returned error.
/// </remarks>
public sealed partial class ShopifyGraphQlClient : IShopifyAdminClient
{
    private const string TokenHeader = "X-Shopify-Access-Token";
    private const int MaxPages = 10_000;
    private const int MaxErrorLength = 300;
    private const string ShopifyDomainSuffix = ".myshopify.com";

    private const string ProductsQuery = """
        query Products($cursor: String) {
          products(first: 10, after: $cursor) {
            pageInfo { hasNextPage endCursor }
            nodes {
              id handle title descriptionHtml productType status
              options { name position }
              variants(first: 50) {
                pageInfo { hasNextPage endCursor }
                nodes { id sku barcode price selectedOptions { name value } inventoryItem { id } }
              }
            }
          }
        }
        """;

    private const string MoreVariantsQuery = """
        query MoreVariants($id: ID!, $cursor: String) {
          product(id: $id) {
            variants(first: 50, after: $cursor) {
              pageInfo { hasNextPage endCursor }
              nodes { id sku barcode price selectedOptions { name value } inventoryItem { id } }
            }
          }
        }
        """;

    private const string LocationsQuery = """
        query Locations($cursor: String) {
          locations(first: 50, after: $cursor) {
            pageInfo { hasNextPage endCursor }
            nodes { id name }
          }
        }
        """;

    private const string LevelsQuery = """
        query Levels($id: ID!, $cursor: String) {
          location(id: $id) {
            inventoryLevels(first: 50, after: $cursor) {
              pageInfo { hasNextPage endCursor }
              nodes { item { id } quantities(names: ["available"]) { name quantity } }
            }
          }
        }
        """;

    private readonly HttpClient _httpClient;
    private readonly IShopifyAccessTokenProvider _tokenProvider;
    private readonly ShopifyAdminOptions _options;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the client.</summary>
    /// <param name="httpClient">The HTTP client. Its base address is not used.</param>
    /// <param name="tokenProvider">Resolves access tokens on the server.</param>
    /// <param name="options">The client options.</param>
    /// <param name="timeProvider">The clock used to wait out throttling.</param>
    public ShopifyGraphQlClient(
        HttpClient httpClient,
        IShopifyAccessTokenProvider tokenProvider,
        IOptions<ShopifyAdminOptions> options,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(tokenProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _options = options.Value;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<Result<ShopifyCatalogSnapshot>> FetchCatalogAsync(ShopifyStore store, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);

        Uri? endpoint = BuildEndpoint(store);
        if (endpoint is null)
        {
            return Fail("The Shopify connection account or API version is not valid.");
        }

        string? token = _tokenProvider.GetAccessToken(store.CredentialReference);
        if (token is null)
        {
            return Fail("No Shopify access token is configured for the connection's credential reference.");
        }

        var session = new Session(this, endpoint, token, cancellationToken);
        try
        {
            return await session.FetchAsync().ConfigureAwait(false);
        }
        catch (ShopifyReadException exception)
        {
            return Fail(exception.Message);
        }
        catch (HttpRequestException)
        {
            return Fail("Shopify could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail("Shopify did not respond in time.");
        }
        catch (JsonException)
        {
            return Fail("Shopify returned a response that could not be read.");
        }
    }

    private static Result<ShopifyCatalogSnapshot> Fail(string message)
    {
        return Result.Failure<ShopifyCatalogSnapshot>(ErrorCode.ShopifySyncFailed, message);
    }

    private Uri? BuildEndpoint(ShopifyStore store)
    {
        string account = (store.Account ?? string.Empty).Trim().ToLowerInvariant();
        if (account.Length > 0 && !account.Contains('.', StringComparison.Ordinal))
        {
            account += ShopifyDomainSuffix;
        }

        string version = string.IsNullOrWhiteSpace(store.ApiVersion) ? _options.DefaultApiVersion : store.ApiVersion.Trim();
        if (!AccountPattern().IsMatch(account) || !VersionPattern().IsMatch(version))
        {
            return null;
        }

        return new Uri(string.Create(CultureInfo.InvariantCulture, $"https://{account}/admin/api/{version}/graphql.json"));
    }

    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,60}\.myshopify\.com$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex AccountPattern();

    [GeneratedRegex(@"^(\d{4}-\d{2}|unstable)$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex VersionPattern();

    private sealed class ShopifyReadException(string message) : Exception(message);

    private sealed class Session(ShopifyGraphQlClient client, Uri endpoint, string token, CancellationToken cancellationToken)
    {
        public async Task<Result<ShopifyCatalogSnapshot>> FetchAsync()
        {
            List<ShopifyProduct> products = await ReadProductsAsync().ConfigureAwait(false);
            List<ShopifyLocation> locations = await ReadLocationsAsync().ConfigureAwait(false);
            var levels = new List<ShopifyInventoryLevel>();
            foreach (ShopifyLocation location in locations)
            {
                levels.AddRange(await ReadLevelsAsync(location).ConfigureAwait(false));
            }

            return Result.Success(new ShopifyCatalogSnapshot(products, locations, levels));
        }

        private async Task<List<ShopifyProduct>> ReadProductsAsync()
        {
            var products = new List<ShopifyProduct>();
            await foreach (JsonElement page in PagesAsync(ProductsQuery, null, root => Property(root, "products")).ConfigureAwait(false))
            {
                foreach (JsonElement node in Nodes(page))
                {
                    string productId = Text(node, "id") ?? throw new ShopifyReadException("Shopify returned a product without an id.");
                    string[] optionNames = Items(node, "options")
                        .OrderBy(option => option.TryGetProperty("position", out JsonElement position) && position.TryGetInt32(out int value) ? value : 0)
                        .Select(option => Text(option, "name") ?? string.Empty)
                        .ToArray();

                    JsonElement variantPage = Property(node, "variants");
                    var variants = Nodes(variantPage).Select(variant => ToVariant(variant, optionNames)).ToList();
                    if (HasNext(variantPage, out string? cursor))
                    {
                        await foreach (JsonElement more in PagesAsync(MoreVariantsQuery, cursor, root => Property(Property(root, "product"), "variants"), productId).ConfigureAwait(false))
                        {
                            variants.AddRange(Nodes(more).Select(variant => ToVariant(variant, optionNames)));
                        }
                    }

                    products.Add(new ShopifyProduct(
                        productId,
                        Text(node, "handle") ?? string.Empty,
                        Text(node, "title") ?? string.Empty,
                        Text(node, "descriptionHtml"),
                        Text(node, "productType"),
                        Text(node, "status"),
                        optionNames,
                        variants));
                }
            }

            return products;
        }

        private async Task<List<ShopifyLocation>> ReadLocationsAsync()
        {
            var locations = new List<ShopifyLocation>();
            await foreach (JsonElement page in PagesAsync(LocationsQuery, null, root => Property(root, "locations")).ConfigureAwait(false))
            {
                locations.AddRange(Nodes(page)
                    .Select(node => new ShopifyLocation(
                        Text(node, "id") ?? throw new ShopifyReadException("Shopify returned a location without an id."),
                        Text(node, "name") ?? string.Empty)));
            }

            return locations;
        }

        private async Task<List<ShopifyInventoryLevel>> ReadLevelsAsync(ShopifyLocation location)
        {
            var levels = new List<ShopifyInventoryLevel>();
            await foreach (JsonElement page in PagesAsync(LevelsQuery, null, root => Property(Property(root, "location"), "inventoryLevels"), location.Id).ConfigureAwait(false))
            {
                foreach (JsonElement node in Nodes(page))
                {
                    string? itemId = Text(Property(node, "item"), "id");
                    if (itemId is null)
                    {
                        continue;
                    }

                    int available = 0;
                    foreach (JsonElement quantity in Items(node, "quantities"))
                    {
                        if (Text(quantity, "name") == "available" && quantity.TryGetProperty("quantity", out JsonElement value) && value.TryGetInt32(out int parsed))
                        {
                            available = parsed;
                        }
                    }

                    levels.Add(new ShopifyInventoryLevel(itemId, location.Id, available));
                }
            }

            return levels;
        }

        private static ShopifyVariant ToVariant(JsonElement node, string[] optionNames)
        {
            var selected = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonElement option in Items(node, "selectedOptions"))
            {
                selected[Text(option, "name") ?? string.Empty] = Text(option, "value") ?? string.Empty;
            }

            return new ShopifyVariant(
                Text(node, "id") ?? throw new ShopifyReadException("Shopify returned a variant without an id."),
                Text(node, "sku"),
                Text(node, "barcode"),
                Text(node, "price"),
                optionNames.Select(name => selected.GetValueOrDefault(name, string.Empty)).ToArray(),
                Text(Property(node, "inventoryItem"), "id"));
        }

        // Pages a connection by cursor. The first page of a nested query starts at startCursor.
        private async IAsyncEnumerable<JsonElement> PagesAsync(
            string query,
            string? startCursor,
            Func<JsonElement, JsonElement> select,
            string? id = null)
        {
            string? cursor = startCursor;
            for (int page = 0; page < MaxPages; page++)
            {
                using JsonDocument response = await SendAsync(query, id, cursor).ConfigureAwait(false);
                JsonElement connection = select(Property(response.RootElement, "data"));
                if (connection.ValueKind != JsonValueKind.Object)
                {
                    yield break;
                }

                yield return connection.Clone();
                if (!HasNext(connection, out string? next) || next == cursor)
                {
                    yield break;
                }

                cursor = next;
            }
        }

        private async Task<JsonDocument> SendAsync(string query, string? id, string? cursor)
        {
            var variables = new Dictionary<string, string?> { ["cursor"] = cursor };
            if (id is not null)
            {
                variables["id"] = id;
            }

            string body = JsonSerializer.Serialize(new { query, variables });
            for (int attempt = 0; ; attempt++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                request.Headers.Add(TokenHeader, token);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using HttpResponseMessage response = await client._httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    throw new ShopifyReadException("Shopify rejected the access token or its scopes.");
                }

                bool throttled = response.StatusCode == HttpStatusCode.TooManyRequests;
                JsonDocument? document = null;
                if (!throttled && response.IsSuccessStatusCode)
                {
                    document = JsonDocument.Parse(text);
                    throttled = IsThrottled(document.RootElement);
                }

                if (throttled)
                {
                    document?.Dispose();
                    if (attempt >= client._options.MaxThrottleRetries)
                    {
                        throw new ShopifyReadException("Shopify is throttling requests; try again shortly.");
                    }

                    TimeSpan wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));
                    await Task.Delay(wait, client._timeProvider, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (document is null)
                {
                    throw new ShopifyReadException(string.Create(CultureInfo.InvariantCulture, $"Shopify returned HTTP {(int)response.StatusCode}."));
                }

                if (document.RootElement.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind != JsonValueKind.Null)
                {
                    string message = FirstErrorMessage(errors);
                    document.Dispose();
                    throw new ShopifyReadException("Shopify reported an error: " + message);
                }

                return document;
            }
        }

        private static bool IsThrottled(JsonElement root)
        {
            if (!root.TryGetProperty("errors", out JsonElement errors) || errors.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (JsonElement error in errors.EnumerateArray())
            {
                if (error.TryGetProperty("extensions", out JsonElement extensions) && Text(extensions, "code") == "THROTTLED")
                {
                    return true;
                }
            }

            return false;
        }

        private static string FirstErrorMessage(JsonElement errors)
        {
            string? message = errors.ValueKind == JsonValueKind.Array
                ? errors.EnumerateArray().Select(error => Text(error, "message")).FirstOrDefault(text => text is not null)
                : errors.ValueKind == JsonValueKind.String ? errors.GetString() : null;
            message ??= "unknown error";
            return message.Length <= MaxErrorLength ? message : message[..MaxErrorLength];
        }

        private static bool HasNext(JsonElement connection, out string? cursor)
        {
            cursor = null;
            JsonElement info = Property(connection, "pageInfo");
            if (info.ValueKind == JsonValueKind.Object
                && info.TryGetProperty("hasNextPage", out JsonElement hasNext)
                && hasNext.ValueKind == JsonValueKind.True)
            {
                cursor = Text(info, "endCursor");
                return cursor is not null;
            }

            return false;
        }

        private static JsonElement[] Nodes(JsonElement connection) => Items(connection, "nodes");

        private static JsonElement[] Items(JsonElement element, string name)
        {
            JsonElement array = Property(element, name);
            return array.ValueKind == JsonValueKind.Array ? array.EnumerateArray().ToArray() : [];
        }

        private static JsonElement Property(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value)
                ? value
                : default;
        }

        private static string? Text(JsonElement element, string name)
        {
            JsonElement value = Property(element, name);
            return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
    }
}
