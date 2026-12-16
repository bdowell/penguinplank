using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>
/// A client for Shopify catalog reads and explicitly requested inventory updates.
/// </summary>
/// <remarks>
/// The access token is resolved on the server, sent only in the <c>X-Shopify-Access-Token</c> header to the
/// connection's <c>*.myshopify.com</c> host, and never appears in a returned error.
/// </remarks>
public sealed partial class ShopifyGraphQlClient : IShopifyAdminClient, IShopifyInventoryWriter, IShopifyOrderReader, IShopifyOpenOrderReader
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
              nodes { item { id } quantities(names: ["available", "committed", "on_hand"]) { name quantity } }
            }
          }
        }
        """;

    private const string ItemLevelsQuery = """
        query ItemLevels($id: ID!, $cursor: String) {
          inventoryItem(id: $id) {
            inventoryLevels(first: 50, after: $cursor) {
              pageInfo { hasNextPage endCursor }
              nodes { location { id name } quantities(names: ["available", "committed", "on_hand"]) { name quantity } }
            }
          }
        }
        """;

    // Five candidates are enough to tell one match from an ambiguous one. 250 lines is Shopify's page limit; an order with
    // more is reported as unreadable rather than counted partly.
    private const string OrdersQuery = """
        query OrdersByReference($query: String!) {
          orders(first: 5, query: $query) {
            nodes {
              id name cancelledAt updatedAt
              lineItems(first: 250) {
                pageInfo { hasNextPage }
                nodes { unfulfilledQuantity currentQuantity variant { id } }
              }
            }
          }
        }
        """;

    private const string OrdersDeniedMessage =
        "Shopify did not allow reading orders. Give the Shopify app the read_orders permission, then refresh.";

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
    public async Task<Result<IReadOnlyList<ShopifyInventoryAtLocation>>> ReadAvailableAsync(
        ShopifyStore store, string inventoryItemId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        Uri? endpoint = BuildEndpoint(store);
        if (endpoint is null)
        {
            return Result.Failure<IReadOnlyList<ShopifyInventoryAtLocation>>(ErrorCode.Validation, "The Shopify connection account or API version is not valid.");
        }

        Result<string> token = await _tokenProvider.GetAccessTokenAsync(endpoint.Host, store.CredentialReference, cancellationToken).ConfigureAwait(false);
        if (token.IsFailure)
        {
            return Result.Failure<IReadOnlyList<ShopifyInventoryAtLocation>>(token.Error);
        }

        try
        {
            IReadOnlyList<ShopifyInventoryAtLocation> levels =
                await new Session(this, endpoint, token.Value, store.CredentialReference, cancellationToken).ReadItemLevelsAsync(inventoryItemId).ConfigureAwait(false);
            return Result.Success(levels);
        }
        catch (ShopifyReadException exception)
        {
            return Result.Failure<IReadOnlyList<ShopifyInventoryAtLocation>>(ErrorCode.ShopifySyncFailed, exception.Message);
        }
        catch (HttpRequestException)
        {
            return Result.Failure<IReadOnlyList<ShopifyInventoryAtLocation>>(ErrorCode.ShopifySyncFailed, "Shopify could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<IReadOnlyList<ShopifyInventoryAtLocation>>(ErrorCode.ShopifySyncFailed, "Shopify did not respond in time.");
        }
        catch (JsonException)
        {
            return Result.Failure<IReadOnlyList<ShopifyInventoryAtLocation>>(ErrorCode.ShopifySyncFailed, "Shopify returned a response that could not be read.");
        }
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ShopifyOrderRead>>> FindAsync(
        ShopifyStore store, ShopifyOrderSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(search);
        Uri? endpoint = BuildEndpoint(store);
        if (endpoint is null)
        {
            return Result.Failure<IReadOnlyList<ShopifyOrderRead>>(ErrorCode.Validation, "The Shopify connection account or API version is not valid.");
        }

        Result<string> token = await _tokenProvider.GetAccessTokenAsync(endpoint.Host, store.CredentialReference, cancellationToken).ConfigureAwait(false);
        if (token.IsFailure)
        {
            return Result.Failure<IReadOnlyList<ShopifyOrderRead>>(token.Error);
        }

        try
        {
            IReadOnlyList<ShopifyOrderRead> orders =
                await new Session(this, endpoint, token.Value, store.CredentialReference, cancellationToken).FindOrdersAsync(search.Query).ConfigureAwait(false);
            return Result.Success(orders);
        }
        catch (ShopifyAccessDeniedException)
        {
            return Result.Failure<IReadOnlyList<ShopifyOrderRead>>(ErrorCode.ShopifySyncFailed, OrdersDeniedMessage);
        }
        catch (ShopifyReadException exception)
        {
            return Result.Failure<IReadOnlyList<ShopifyOrderRead>>(ErrorCode.ShopifySyncFailed, exception.Message);
        }
        catch (HttpRequestException)
        {
            return Result.Failure<IReadOnlyList<ShopifyOrderRead>>(ErrorCode.ShopifySyncFailed, "Shopify could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<IReadOnlyList<ShopifyOrderRead>>(ErrorCode.ShopifySyncFailed, "Shopify did not respond in time.");
        }
        catch (JsonException)
        {
            return Result.Failure<IReadOnlyList<ShopifyOrderRead>>(ErrorCode.ShopifySyncFailed, "Shopify returned a response that could not be read.");
        }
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

        Result<string> token = await _tokenProvider.GetAccessTokenAsync(endpoint.Host, store.CredentialReference, cancellationToken).ConfigureAwait(false);
        if (token.IsFailure)
        {
            return Fail(token.Error.Message);
        }

        var session = new Session(this, endpoint, token.Value, store.CredentialReference, cancellationToken);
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

    /// <inheritdoc />
    public async Task<Result> SetAvailableAsync(
        ShopifyStore store, string inventoryItemId, string locationId, int expected, int quantity,
        string idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        string version = string.IsNullOrWhiteSpace(store.ApiVersion) ? _options.DefaultApiVersion : store.ApiVersion.Trim();
        if (version == "unstable" || !VersionPattern().IsMatch(version))
        {
            return Result.Failure(ErrorCode.Validation, "The Shopify API version is not supported for inventory updates.");
        }

        string writeVersion = string.CompareOrdinal(version, "2026-04") < 0 ? "2026-04" : version;
        Uri? endpoint = BuildEndpoint(store with { ApiVersion = writeVersion });
        if (endpoint is null)
        {
            return Result.Failure(ErrorCode.Validation, "The Shopify connection account or API version is not valid.");
        }

        Result<string> token = await _tokenProvider.GetAccessTokenAsync(endpoint.Host, store.CredentialReference, cancellationToken).ConfigureAwait(false);
        if (token.IsFailure)
        {
            return Result.Failure(token.Error);
        }

        const string mutation = """
                mutation SetAvailable($input: InventorySetQuantitiesInput!, $key: String!) {
                  inventorySetQuantities(input: $input) @idempotent(key: $key) {
                    userErrors { code message }
                  }
                }
                """;
        string body = JsonSerializer.Serialize(new
        {
            query = mutation,
            variables = new
            {
                key = idempotencyKey,
                input = new
                {
                    name = "available",
                    reason = "correction",
                    quantities = new[] { new { inventoryItemId, locationId, quantity, changeFromQuantity = expected } },
                },
            },
        });
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Add(TokenHeader, token.Value);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                _tokenProvider.Forget(endpoint.Host, store.CredentialReference);
            }

            if (!response.IsSuccessStatusCode)
            {
                return Result.Failure(ErrorCode.ShopifySyncFailed, "Shopify did not confirm the update. Check Shopify before trying again.");
            }

            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("errors", out _) ||
                !root.TryGetProperty("data", out JsonElement data) ||
                data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("inventorySetQuantities", out JsonElement payload) ||
                payload.ValueKind != JsonValueKind.Object ||
                !payload.TryGetProperty("userErrors", out JsonElement errors) ||
                errors.ValueKind != JsonValueKind.Array)
            {
                return Result.Failure(ErrorCode.ShopifySyncFailed, "Shopify did not confirm the update. Check Shopify before trying again.");
            }

            if (errors.GetArrayLength() > 0)
            {
                bool stale = errors.EnumerateArray().Any(error =>
                    error.TryGetProperty("code", out JsonElement code) &&
                    code.ValueKind == JsonValueKind.String &&
                    string.Equals(code.GetString(), "CHANGE_FROM_QUANTITY_STALE", StringComparison.Ordinal));
                return stale
                    ? Result.Failure(ErrorCode.StaleVersion, "Shopify inventory changed. Reload the current quantity and try again.")
                    : Result.Failure(ErrorCode.ShopifySyncFailed, "Shopify rejected the update. Check the inventory item, location, and write_inventory permission.");
            }

            return Result.Success();
        }
        catch (HttpRequestException)
        {
            return Result.Failure(ErrorCode.ShopifySyncFailed, "Shopify did not confirm the update. Check Shopify before trying again.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Failure(ErrorCode.ShopifySyncFailed, "Shopify did not confirm the update. Check Shopify before trying again.");
        }
        catch (JsonException)
        {
            return Result.Failure(ErrorCode.ShopifySyncFailed, "Shopify did not confirm the update. Check Shopify before trying again.");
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

    private class ShopifyReadException(string message) : Exception(message);

    // Shopify refused the token or a scope the query needs, for example read_orders.
    private sealed class ShopifyAccessDeniedException(string message) : ShopifyReadException(message);

    private sealed partial class Session(ShopifyGraphQlClient client, Uri endpoint, string token, string credentialReference, CancellationToken cancellationToken)
    {
        public async Task<IReadOnlyList<ShopifyInventoryAtLocation>> ReadItemLevelsAsync(string itemId)
        {
            var levels = new List<ShopifyInventoryAtLocation>();
            string? cursor = null;
            for (int page = 0; page < MaxPages; page++)
            {
                using JsonDocument document = await SendAsync(ItemLevelsQuery, itemId, cursor).ConfigureAwait(false);
                JsonElement item = Property(Property(document.RootElement, "data"), "inventoryItem");
                JsonElement connection = Property(item, "inventoryLevels");
                if (item.ValueKind != JsonValueKind.Object || connection.ValueKind != JsonValueKind.Object ||
                    Property(connection, "nodes").ValueKind != JsonValueKind.Array ||
                    Property(connection, "pageInfo").ValueKind != JsonValueKind.Object)
                {
                    throw new ShopifyReadException("Shopify did not return the inventory item's locations.");
                }

                foreach (JsonElement node in Nodes(connection))
                {
                    JsonElement location = Property(node, "location");
                    string id = Text(location, "id") ?? throw new ShopifyReadException("Shopify returned a location without an id.");
                    string name = Text(location, "name") ?? throw new ShopifyReadException("Shopify returned a location without a name.");
                    JsonElement available = Items(node, "quantities").FirstOrDefault(q => Text(q, "name") == "available");
                    JsonElement value = Property(available, "quantity");
                    if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int quantity))
                    {
                        throw new ShopifyReadException("Shopify returned an inventory level without an available quantity.");
                    }

                    levels.Add(new ShopifyInventoryAtLocation(id, name, quantity, Quantity(node, "committed"), Quantity(node, "on_hand")));
                }

                if (!HasNext(connection, out string? next))
                {
                    if (Property(Property(connection, "pageInfo"), "hasNextPage").ValueKind != JsonValueKind.False)
                    {
                        throw new ShopifyReadException("Shopify returned incomplete inventory pagination.");
                    }

                    return levels;
                }

                if (next == cursor)
                {
                    throw new ShopifyReadException("Shopify returned an invalid inventory cursor.");
                }

                cursor = next;
            }

            throw new ShopifyReadException("Shopify inventory exceeded the pagination limit.");
        }

        public async Task<IReadOnlyList<ShopifyOrderRead>> FindOrdersAsync(string search)
        {
            using JsonDocument document = await SendAsync(OrdersQuery, null, null, search).ConfigureAwait(false);
            JsonElement connection = Property(Property(document.RootElement, "data"), "orders");
            if (Property(connection, "nodes").ValueKind != JsonValueKind.Array)
            {
                throw new ShopifyReadException("Shopify did not return the orders.");
            }

            var orders = new List<ShopifyOrderRead>();
            foreach (JsonElement node in Nodes(connection))
            {
                string id = Text(node, "id") ?? throw new ShopifyReadException("Shopify returned an order without an id.");
                string name = Text(node, "name") ?? throw new ShopifyReadException("Shopify returned an order without a name.");
                if (!DateTimeOffset.TryParse(Text(node, "updatedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset updated))
                {
                    throw new ShopifyReadException("Shopify returned an order without its last change time.");
                }

                JsonElement lineItems = Property(node, "lineItems");
                if (Property(lineItems, "nodes").ValueKind != JsonValueKind.Array
                    || Property(Property(lineItems, "pageInfo"), "hasNextPage").ValueKind != JsonValueKind.False)
                {
                    throw new ShopifyReadException($"Shopify order {name} has too many lines to read.");
                }

                var lines = new List<ShopifyOrderLineRead>();
                foreach (JsonElement line in Nodes(lineItems))
                {
                    JsonElement unfulfilled = Property(line, "unfulfilledQuantity");
                    JsonElement current = Property(line, "currentQuantity");
                    if (unfulfilled.ValueKind != JsonValueKind.Number || !unfulfilled.TryGetInt32(out int unfulfilledQuantity)
                        || current.ValueKind != JsonValueKind.Number || !current.TryGetInt32(out int currentQuantity))
                    {
                        throw new ShopifyReadException($"Shopify order {name} has a line without its quantities.");
                    }

                    lines.Add(new ShopifyOrderLineRead(Text(Property(line, "variant"), "id"), unfulfilledQuantity, currentQuantity));
                }

                orders.Add(new ShopifyOrderRead(id, name, Property(node, "cancelledAt").ValueKind == JsonValueKind.String, updated.ToUniversalTime(), lines));
            }

            return orders;
        }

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

                    int? available = null;
                    foreach (JsonElement quantity in Items(node, "quantities"))
                    {
                        if (Text(quantity, "name") == "available" && quantity.TryGetProperty("quantity", out JsonElement value) && value.TryGetInt32(out int parsed))
                        {
                            available = parsed;
                        }
                    }

                    if (available is null)
                    {
                        throw new ShopifyReadException("Shopify returned an inventory level without an available quantity.");
                    }

                    levels.Add(new ShopifyInventoryLevel(itemId, location.Id, available.Value, Quantity(node, "committed"), Quantity(node, "on_hand")));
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

        private async Task<JsonDocument> SendAsync(string query, string? id, string? cursor, string? search = null, IReadOnlyList<string>? ids = null)
        {
            // Only declared variables are sent: a nullable cursor that is absent reads as null.
            var variables = new Dictionary<string, object?>();
            if (cursor is not null)
            {
                variables["cursor"] = cursor;
            }

            if (id is not null)
            {
                variables["id"] = id;
            }

            if (search is not null)
            {
                variables["query"] = search;
            }

            if (ids is not null)
            {
                variables["ids"] = ids;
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
                    client._tokenProvider.Forget(endpoint.Host, credentialReference);
                    throw new ShopifyAccessDeniedException("Shopify rejected the access token or its scopes.");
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
                    string message = "Shopify reported an error: " + FirstErrorMessage(errors);
                    bool denied = HasErrorCode(errors, "ACCESS_DENIED");
                    if (denied)
                    {
                        // A token issued before new scopes were approved lacks them; the next request gets a new one.
                        client._tokenProvider.Forget(endpoint.Host, credentialReference);
                    }

                    document.Dispose();
                    throw denied ? new ShopifyAccessDeniedException(message) : new ShopifyReadException(message);
                }

                return document;
            }
        }

        private static bool IsThrottled(JsonElement root) =>
            root.TryGetProperty("errors", out JsonElement errors) && HasErrorCode(errors, "THROTTLED");

        private static bool HasErrorCode(JsonElement errors, string code) =>
            errors.ValueKind == JsonValueKind.Array
            && errors.EnumerateArray().Any(error => Text(Property(error, "extensions"), "code") == code);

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

        // A named inventory quantity, or null when Shopify did not report it.
        private static int? Quantity(JsonElement level, string name)
        {
            JsonElement value = Property(Items(level, "quantities").FirstOrDefault(quantity => Text(quantity, "name") == name), "quantity");
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsed) ? parsed : null;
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
