using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>A Faire Brand API order returned by the API.</summary>
/// <param name="Token">The unique order identifier.</param>
/// <param name="BrandId">The brand identifier.</param>
/// <param name="Retailer">The retailer who placed the order.</param>
/// <param name="State">The order state (NEW, OPEN, PROCESSING, SHIPPED, etc.).</param>
/// <param name="Items">The order items.</param>
/// <param name="ShipDate">The requested ship date.</param>
/// <param name="CreatedAt">When the order was created.</param>
public sealed record FaireApiOrder(
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("brand_id")] string BrandId,
    [property: JsonPropertyName("retailer")] FaireApiRetailer Retailer,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("items")] IReadOnlyList<FaireApiOrderItem> Items,
    [property: JsonPropertyName("ship_date")] string? ShipDate,
    [property: JsonPropertyName("created_at")] DateTimeOffset CreatedAt);

/// <summary>A Faire retailer.</summary>
/// <param name="BusinessName">The retailer's business name.</param>
public sealed record FaireApiRetailer(
    [property: JsonPropertyName("business_name")] string? BusinessName);

/// <summary>A Faire order item.</summary>
/// <param name="ProductToken">The product identifier.</param>
/// <param name="ProductName">The product name.</param>
/// <param name="Sku">The product SKU.</param>
/// <param name="Quantity">The ordered quantity.</param>
/// <param name="Price">The unit price in cents.</param>
public sealed record FaireApiOrderItem(
    [property: JsonPropertyName("product_token")] string ProductToken,
    [property: JsonPropertyName("product_name")] string? ProductName,
    [property: JsonPropertyName("sku")] string? Sku,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("price")] int Price);

/// <summary>Faire API orders response.</summary>
/// <param name="Orders">The orders.</param>
/// <param name="Page">The current page number.</param>
/// <param name="Limit">The page size.</param>
internal sealed record FaireApiOrdersResponse(
    [property: JsonPropertyName("orders")] IReadOnlyList<FaireApiOrder> Orders,
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("limit")] int Limit);

/// <summary>Boundary for reading orders from the Faire Brand API.</summary>
public interface IFaireBrandApiClient
{
    /// <summary>Reads all open orders from the Faire Brand API.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The open orders, or a failure when the API is unavailable or not configured.</returns>
    Task<Result<IReadOnlyList<FaireApiOrder>>> ListOpenOrdersAsync(CancellationToken cancellationToken);
}

/// <summary>HTTP client for the Faire Brand API v2.</summary>
public sealed partial class FaireBrandApiClient : IFaireBrandApiClient
{
    private const string BaseUrl = "https://www.faire.com/api/v2";
    private const string OpenOrderStates = "NEW,OPEN,PROCESSING";
    private static readonly JsonSerializerOptions s_jsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _httpClient;
    private readonly FaireApiOptions _options;
    private readonly ILogger<FaireBrandApiClient> _logger;

    /// <summary>Creates the Faire Brand API client.</summary>
    /// <param name="httpClient">The HTTP client.</param>
    /// <param name="options">The Faire API options.</param>
    /// <param name="logger">The logger.</param>
    public FaireBrandApiClient(
        HttpClient httpClient,
        IOptions<FaireApiOptions> options,
        ILogger<FaireBrandApiClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        _httpClient.BaseAddress = new Uri(BaseUrl);
        _httpClient.Timeout = TimeSpan.FromSeconds(_options.RequestTimeoutSeconds);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<FaireApiOrder>>> ListOpenOrdersAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            LogApiKeyNotConfigured();
            return Result.Failure<IReadOnlyList<FaireApiOrder>>(
                ErrorCode.Validation,
                "Faire API key is not configured. Set Faire:ApiKey in user secrets or environment.");
        }

        var allOrders = new List<FaireApiOrder>();
        int page = 1;
        const int limit = 50;

        try
        {
            while (true)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v2/orders?state={OpenOrderStates}&page={page}&limit={limit}");
                request.Headers.Add("X-FAIRE-ACCESS-TOKEN", _options.ApiKey);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    string errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    LogApiRequestFailed((int)response.StatusCode, response.ReasonPhrase ?? "Unknown");
                    return Result.Failure<IReadOnlyList<FaireApiOrder>>(
                        ErrorCode.ShopifySyncFailed,
                        $"Faire API returned {response.StatusCode}: {response.ReasonPhrase}");
                }

                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                FaireApiOrdersResponse? responseData = JsonSerializer.Deserialize<FaireApiOrdersResponse>(json, s_jsonOptions);

                if (responseData?.Orders is null)
                {
                    break;
                }

                allOrders.AddRange(responseData.Orders);

                if (responseData.Orders.Count < limit)
                {
                    break;
                }

                page++;
            }

            LogOrdersFetched(allOrders.Count);
            return Result.Success<IReadOnlyList<FaireApiOrder>>(allOrders);
        }
        catch (HttpRequestException exception)
        {
            LogApiRequestException(exception);
            return Result.Failure<IReadOnlyList<FaireApiOrder>>(
                ErrorCode.ShopifySyncFailed,
                "Failed to connect to Faire API. Check network connectivity.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogApiRequestTimeout();
            return Result.Failure<IReadOnlyList<FaireApiOrder>>(
                ErrorCode.ShopifySyncFailed,
                "Faire API request timed out.");
        }
        catch (JsonException exception)
        {
            LogApiResponseParseError(exception);
            return Result.Failure<IReadOnlyList<FaireApiOrder>>(
                ErrorCode.ShopifySyncFailed,
                "Failed to parse Faire API response.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Faire API key is not configured.")]
    private partial void LogApiKeyNotConfigured();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Faire API request failed with status {StatusCode}: {Reason}")]
    private partial void LogApiRequestFailed(int statusCode, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Faire API request threw an exception.")]
    private partial void LogApiRequestException(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Faire API request timed out.")]
    private partial void LogApiRequestTimeout();

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to parse Faire API response.")]
    private partial void LogApiResponseParseError(Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Fetched {Count} orders from Faire API.")]
    private partial void LogOrdersFetched(int count);
}
