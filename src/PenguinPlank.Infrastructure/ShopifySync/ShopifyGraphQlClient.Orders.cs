using System.Globalization;
using System.Text.Json;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.ShopifySync;

/// <summary>Reads open Shopify orders, their lines and their fulfillment orders. Nothing is written to Shopify.</summary>
public sealed partial class ShopifyGraphQlClient
{
    // Page sizes keep each query's requested cost under Shopify's single-query limit; every page is followed.
    private const string OpenOrdersQuery = """
        query OpenOrders($cursor: String, $query: String!) {
          orders(first: 25, after: $cursor, query: $query, sortKey: CREATED_AT) {
            pageInfo { hasNextPage endCursor }
            nodes {
              id name createdAt cancelledAt closed displayFinancialStatus displayFulfillmentStatus tags sourceName
              lineItems(first: 25) {
                pageInfo { hasNextPage endCursor }
                nodes { id title variantTitle sku currentQuantity unfulfilledQuantity variant { id } }
              }
            }
          }
        }
        """;

    private const string MoreOrderLinesQuery = """
        query MoreOrderLines($id: ID!, $cursor: String) {
          order(id: $id) {
            lineItems(first: 100, after: $cursor) {
              pageInfo { hasNextPage endCursor }
              nodes { id title variantTitle sku currentQuantity unfulfilledQuantity variant { id } }
            }
          }
        }
        """;

    private const string OpenFulfillmentOrdersQuery = """
        query OpenFulfillmentOrders($cursor: String) {
          fulfillmentOrders(first: 25, after: $cursor, includeClosed: false) {
            pageInfo { hasNextPage endCursor }
            nodes {
              id orderId status fulfillBy
              assignedLocation { location { id } }
              fulfillmentHolds { reason }
              lineItems(first: 25) {
                pageInfo { hasNextPage endCursor }
                nodes { remainingQuantity lineItem { id } }
              }
            }
          }
        }
        """;

    private const string MoreFulfillmentLinesQuery = """
        query MoreFulfillmentLines($id: ID!, $cursor: String) {
          fulfillmentOrder(id: $id) {
            lineItems(first: 100, after: $cursor) {
              pageInfo { hasNextPage endCursor }
              nodes { remainingQuantity lineItem { id } }
            }
          }
        }
        """;

    private const string OrderStatusQuery = """
        query OrderStatus($id: ID!) {
          order(id: $id) { id cancelledAt closed displayFulfillmentStatus }
        }
        """;

    // Only the name on the order's own addresses is requested (read_orders scope). Shopify treats it as protected customer data
    // and returns null with an error when the app is not approved, so it is read apart from the orders and never required.
    private const string CustomerNamesQuery = """"
        query OrderCustomerNames($ids: [ID!]!) {
          nodes(ids: $ids) {
            ... on Order { id shippingAddress { name } billingAddress { name } }
          }
        }
        """";

    private const int CustomerNameBatchSize = 50;

    private const int MaxCustomerNameLength = 200;

    private const string OpenOrdersSearch = "status:open";

    private const string OpenOrdersDeniedMessage =
        "Shopify did not allow reading orders. Give the Shopify app the read_orders permission, then refresh.";

    /// <inheritdoc />
    public Task<Result<ShopifyOrderFeed>> ReadOpenOrdersAsync(ShopifyStore store, CancellationToken cancellationToken) =>
        ReadOrdersAsync(store, session => session.ReadOpenOrdersAsync(), cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<ShopifyOrderStatus>>> ReadStatusesAsync(ShopifyStore store, IReadOnlyList<string> orderIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderIds);
        return ReadOrdersAsync(store, session => session.ReadStatusesAsync(orderIds), cancellationToken);
    }

    private async Task<Result<T>> ReadOrdersAsync<T>(ShopifyStore store, Func<Session, Task<T>> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        Uri? endpoint = BuildEndpoint(store);
        if (endpoint is null)
        {
            return Result.Failure<T>(ErrorCode.Validation, "The Shopify connection account or API version is not valid.");
        }

        Result<string> token = await _tokenProvider.GetAccessTokenAsync(endpoint.Host, store.CredentialReference, cancellationToken).ConfigureAwait(false);
        if (token.IsFailure)
        {
            return Result.Failure<T>(token.Error);
        }

        try
        {
            return Result.Success(await read(new Session(this, endpoint, token.Value, store.CredentialReference, cancellationToken)).ConfigureAwait(false));
        }
        catch (ShopifyAccessDeniedException)
        {
            return Result.Failure<T>(ErrorCode.ShopifySyncFailed, OpenOrdersDeniedMessage);
        }
        catch (ShopifyReadException exception)
        {
            return Result.Failure<T>(ErrorCode.ShopifySyncFailed, exception.Message);
        }
        catch (HttpRequestException)
        {
            return Result.Failure<T>(ErrorCode.ShopifySyncFailed, "Shopify could not be reached.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Failure<T>(ErrorCode.ShopifySyncFailed, "Shopify did not respond in time.");
        }
        catch (JsonException)
        {
            return Result.Failure<T>(ErrorCode.ShopifySyncFailed, "Shopify returned a response that could not be read.");
        }
    }

    private sealed partial class Session
    {
        public async Task<ShopifyOrderFeed> ReadOpenOrdersAsync()
        {
            var orders = new List<ShopifyFeedOrder>();
            await foreach (JsonElement page in CompletePagesAsync(OpenOrdersQuery, null, null, OpenOrdersSearch, root => Property(root, "orders"), "open orders").ConfigureAwait(false))
            {
                foreach (JsonElement node in Nodes(page))
                {
                    orders.Add(await ToOrderAsync(node).ConfigureAwait(false));
                }
            }

            IReadOnlyDictionary<string, string> names = await ReadCustomerNamesAsync([.. orders.Select(order => order.Id)]).ConfigureAwait(false);
            for (int index = 0; index < orders.Count; index++)
            {
                if (names.TryGetValue(orders[index].Id, out string? customerName))
                {
                    orders[index] = orders[index] with { CustomerName = customerName };
                }
            }

            Dictionary<string, List<ShopifyFeedAssignment>>? assignments = await ReadAssignmentsAsync().ConfigureAwait(false);
            if (assignments is null)
            {
                return new ShopifyOrderFeed([.. orders.Select(order => order with { Assignments = null })], false);
            }

            return new ShopifyOrderFeed(
                [.. orders.Select(order => order with { Assignments = assignments.TryGetValue(order.Id, out List<ShopifyFeedAssignment>? items) ? items : [] })],
                true);
        }

        public async Task<IReadOnlyList<ShopifyOrderStatus>> ReadStatusesAsync(IReadOnlyList<string> orderIds)
        {
            var statuses = new List<ShopifyOrderStatus>();
            foreach (string id in orderIds.Distinct(StringComparer.Ordinal))
            {
                using JsonDocument document = await SendAsync(OrderStatusQuery, id, null).ConfigureAwait(false);
                JsonElement data = Property(document.RootElement, "data");
                if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("order", out JsonElement order))
                {
                    throw new ShopifyReadException("Shopify did not return the order's status.");
                }

                statuses.Add(order.ValueKind == JsonValueKind.Object
                    ? new ShopifyOrderStatus(id, true, Time(order, "cancelledAt"), Property(order, "closed").ValueKind == JsonValueKind.True, Text(order, "displayFulfillmentStatus"))
                    : new ShopifyOrderStatus(id, false, null, false, null));
            }

            return statuses;
        }

        // Customer names are optional. Any failure (not approved for protected customer data, a throttled or malformed
        // response) leaves names unread and never fails the order read. No name is logged or put in an error message.
        private async Task<IReadOnlyDictionary<string, string>> ReadCustomerNamesAsync(IReadOnlyList<string> orderIds)
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (string[] batch in orderIds.Chunk(CustomerNameBatchSize))
                {
                    using JsonDocument document = await SendAsync(CustomerNamesQuery, null, null, null, batch).ConfigureAwait(false);
                    foreach (JsonElement node in Items(Property(document.RootElement, "data"), "nodes"))
                    {
                        string? id = Text(node, "id");
                        string? name = Text(Property(node, "shippingAddress"), "name") ?? Text(Property(node, "billingAddress"), "name");
                        if (id is not null && !string.IsNullOrWhiteSpace(name))
                        {
                            string trimmed = name.Trim();
                            names[id] = trimmed.Length <= MaxCustomerNameLength ? trimmed : trimmed[..MaxCustomerNameLength];
                        }
                    }
                }
            }
            catch (ShopifyReadException)
            {
                // Names stay as last stored; the orders themselves are unaffected.
            }
            catch (JsonException)
            {
                // A response that cannot be read leaves names unread.
            }

            return names;
        }

        // Null when the app may not read fulfillment orders; locations, deadlines and holds are then unknown.
        private async Task<Dictionary<string, List<ShopifyFeedAssignment>>?> ReadAssignmentsAsync()
        {
            var byOrder = new Dictionary<string, List<ShopifyFeedAssignment>>(StringComparer.Ordinal);
            try
            {
                await foreach (JsonElement page in CompletePagesAsync(OpenFulfillmentOrdersQuery, null, null, null, root => Property(root, "fulfillmentOrders"), "fulfillment orders").ConfigureAwait(false))
                {
                    foreach (JsonElement node in Nodes(page))
                    {
                        string id = Text(node, "id") ?? throw new ShopifyReadException("Shopify returned a fulfillment order without an id.");
                        string orderId = Text(node, "orderId") ?? throw new ShopifyReadException("Shopify returned a fulfillment order without its order.");
                        string status = Text(node, "status") ?? throw new ShopifyReadException("Shopify returned a fulfillment order without a status.");
                        string locationId = Text(Property(Property(node, "assignedLocation"), "location"), "id") ?? string.Empty;
                        DateTimeOffset? fulfillBy = Time(node, "fulfillBy");
                        string[] holds = [.. Items(node, "fulfillmentHolds").Select(hold => Text(hold, "reason")).OfType<string>()];
                        string? hold = holds.Length == 0 ? null : string.Join(", ", holds.Distinct(StringComparer.Ordinal));
                        var list = byOrder.TryGetValue(orderId, out List<ShopifyFeedAssignment>? existing) ? existing : byOrder[orderId] = [];
                        JsonElement lineItems = Property(node, "lineItems");
                        await foreach (JsonElement line in AllNodesAsync(lineItems, MoreFulfillmentLinesQuery, id, root => Property(Property(root, "fulfillmentOrder"), "lineItems"), "fulfillment order lines").ConfigureAwait(false))
                        {
                            string lineItemId = Text(Property(line, "lineItem"), "id") ?? throw new ShopifyReadException("Shopify returned a fulfillment order line without its order line.");
                            list.Add(new ShopifyFeedAssignment(lineItemId, locationId, Count(line, "remainingQuantity", "fulfillment order line"), status, fulfillBy, hold));
                        }
                    }
                }
            }
            catch (ShopifyAccessDeniedException)
            {
                return null;
            }

            return byOrder;
        }

        private async Task<ShopifyFeedOrder> ToOrderAsync(JsonElement node)
        {
            string id = Text(node, "id") ?? throw new ShopifyReadException("Shopify returned an order without an id.");
            string name = Text(node, "name") ?? throw new ShopifyReadException("Shopify returned an order without a name.");
            DateTimeOffset created = Time(node, "createdAt") ?? throw new ShopifyReadException($"Shopify order {name} has no creation time.");
            var lines = new List<ShopifyFeedLine>();
            await foreach (JsonElement line in AllNodesAsync(Property(node, "lineItems"), MoreOrderLinesQuery, id, root => Property(Property(root, "order"), "lineItems"), $"order {name} lines").ConfigureAwait(false))
            {
                lines.Add(new ShopifyFeedLine(
                    Text(line, "id") ?? throw new ShopifyReadException($"Shopify order {name} has a line without an id."),
                    Text(line, "title") ?? string.Empty,
                    Text(line, "variantTitle"),
                    Text(line, "sku"),
                    Text(Property(line, "variant"), "id"),
                    Count(line, "currentQuantity", $"order {name} line"),
                    Count(line, "unfulfilledQuantity", $"order {name} line")));
            }

            // GetString is non-null for a JSON string, the only kind kept.
            string[] tags = [.. Items(node, "tags").Where(tag => tag.ValueKind == JsonValueKind.String).Select(tag => tag.GetString()!)];
            return new ShopifyFeedOrder(
                id,
                name,
                created,
                Time(node, "cancelledAt"),
                Property(node, "closed").ValueKind == JsonValueKind.True,
                Text(node, "displayFinancialStatus"),
                Text(node, "displayFulfillmentStatus"),
                tags.Length == 0 ? null : string.Join(", ", tags),
                Text(node, "sourceName"),
                lines,
                []);
        }

        // The nodes of a nested connection: the first page as returned, then every further page read by the follow-up query.
        private async IAsyncEnumerable<JsonElement> AllNodesAsync(JsonElement firstPage, string moreQuery, string id, Func<JsonElement, JsonElement> select, string what)
        {
            RequireConnection(firstPage, what);
            foreach (JsonElement node in Nodes(firstPage))
            {
                yield return node;
            }

            string? cursor = NextCursor(firstPage, null, what);
            if (cursor is null)
            {
                yield break;
            }

            await foreach (JsonElement page in CompletePagesAsync(moreQuery, cursor, id, null, select, what).ConfigureAwait(false))
            {
                foreach (JsonElement node in Nodes(page))
                {
                    yield return node;
                }
            }
        }

        // Like PagesAsync, but a missing connection or unclear pagination is an error, so a partly read list is never used.
        private async IAsyncEnumerable<JsonElement> CompletePagesAsync(
            string query, string? startCursor, string? id, string? search, Func<JsonElement, JsonElement> select, string what)
        {
            string? cursor = startCursor;
            for (int page = 0; page < MaxPages; page++)
            {
                using JsonDocument response = await SendAsync(query, id, cursor, search).ConfigureAwait(false);
                JsonElement connection = select(Property(response.RootElement, "data"));
                RequireConnection(connection, what);
                yield return connection.Clone();
                string? next = NextCursor(connection, cursor, what);
                if (next is null)
                {
                    yield break;
                }

                cursor = next;
            }

            throw new ShopifyReadException($"Shopify {what} exceeded the pagination limit.");
        }

        private static void RequireConnection(JsonElement connection, string what)
        {
            if (connection.ValueKind != JsonValueKind.Object
                || Property(connection, "nodes").ValueKind != JsonValueKind.Array
                || Property(connection, "pageInfo").ValueKind != JsonValueKind.Object)
            {
                throw new ShopifyReadException($"Shopify did not return the {what}.");
            }
        }

        private static string? NextCursor(JsonElement connection, string? current, string what)
        {
            JsonElement hasNext = Property(Property(connection, "pageInfo"), "hasNextPage");
            if (hasNext.ValueKind == JsonValueKind.False)
            {
                return null;
            }

            string? next = hasNext.ValueKind == JsonValueKind.True ? Text(Property(connection, "pageInfo"), "endCursor") : null;
            if (next is null || next == current)
            {
                throw new ShopifyReadException($"Shopify returned incomplete pagination for the {what}.");
            }

            return next;
        }

        private static int Count(JsonElement element, string name, string what)
        {
            JsonElement value = Property(element, name);
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsed) && parsed >= 0
                ? parsed
                : throw new ShopifyReadException($"Shopify returned a {what} without its quantities.");
        }

        private static DateTimeOffset? Time(JsonElement element, string name) =>
            DateTimeOffset.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value)
                ? value.ToUniversalTime()
                : null;
    }
}
