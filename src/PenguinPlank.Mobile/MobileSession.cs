using System.Net;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.Mobile;

/// <summary>In-memory authenticated mobile session and read-only views of the API.</summary>
public sealed class MobileSession : IDisposable
{
    private readonly Func<HttpMessageHandler> _handlerFactory;
    private readonly TimeProvider _timeProvider;
    private HttpClient? _http;
    private ApiRequestSender? _sender;
    private AuthApiClient? _auth;

    public MobileSession(TimeProvider timeProvider) : this(() => new HttpClientHandler
    {
        CookieContainer = new CookieContainer(),
        AllowAutoRedirect = false,
    }, timeProvider)
    {
    }

    internal MobileSession(Func<HttpMessageHandler> handlerFactory, TimeProvider timeProvider)
    {
        _handlerFactory = handlerFactory;
        _timeProvider = timeProvider;
    }

    public CurrentActorResponse? Actor { get; private set; }

    public async Task SignInAsync(string address, string email, string password)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)
            || uri.AbsolutePath != "/" || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException("Enter the HTTPS server origin, for example https://example.com.");
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException("Enter your email and password.");
        }

        _http?.Dispose();
        Actor = null;
        _http = new HttpClient(_handlerFactory()) { BaseAddress = uri };
        _sender = new ApiRequestSender(_http, new GuidIdempotencyKeyGenerator());
        _auth = new AuthApiClient(_sender);
        ApiResult<CurrentActorResponse> result = await _auth.LoginAsync(new LoginContract { Email = email.Trim(), Password = password });
        if (!result.IsSuccess || result.Value is null)
        {
            throw new InvalidOperationException(result.Error?.Kind switch
            {
                ApiErrorKind.Connectivity => "Cannot reach the server. Check your connection and server address.",
                ApiErrorKind.RateLimited => "Too many attempts. Wait a moment and try again.",
                _ => "Sign-in failed. Check your credentials and try again.",
            });
        }

        Actor = result.Value;
    }

    public async Task SignOutAsync()
    {
        if (_auth is not null)
        {
            ApiResult result = await _auth.LogoutAsync();
            if (!result.IsSuccess && result.Error?.Kind != ApiErrorKind.Unauthenticated)
            {
                throw new InvalidOperationException(result.Error?.Detail ?? "Sign-out failed. Try again.");
            }
        }

        _http?.Dispose();
        _http = null;
        _sender = null;
        _auth = null;
        Actor = null;
    }

    public Task<DashboardResponse> DashboardAsync() =>
        ReadAsync(Sender.GetAsync<DashboardResponse>("api/v1/dashboard", CancellationToken.None));

    public async Task<IReadOnlyList<EventResponse>> EventsAsync()
    {
        IReadOnlyList<EventResponse> events = await PagesAsync<EventResponse>("api/v1/events");
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return events.Where(e => !string.Equals(e.Status, "Canceled", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(e.Status, "Closed", StringComparison.OrdinalIgnoreCase))
            .Select(e => (Event: e, Start: EventStart(e)))
            .Where(item => item.Start >= now)
            .OrderBy(item => item.Start)
            .ThenBy(item => item.Event.EventId)
            .Select(item => item.Event).ToList();
    }

    public async Task<WorkshopBoardView> WorkshopAsync()
    {
        IReadOnlyList<WorkflowResponse> workflows = await PagesAsync<WorkflowResponse>("api/v1/production-workflows?includeInactive=true");
        IReadOnlyList<ProductionBatchResponse> batches = await PagesAsync<ProductionBatchResponse>("api/v1/production-batches");
        IReadOnlyList<VariantResponse> variants = await PagesAsync<VariantResponse>("api/v1/variants");
        DashboardResponse dashboard = await DashboardAsync();
        ProductionBatchDetailResponse[] details = await Task.WhenAll(batches.Where(WorkshopBoardBuilder.IsOpenBatch)
            .Select(batch => ReadAsync(Sender.GetAsync<ProductionBatchDetailResponse>($"api/v1/production-batches/{batch.BatchId:D}", CancellationToken.None))));
        Dictionary<Guid, string> labels = variants.ToDictionary(v => v.VariantId,
            v => string.IsNullOrWhiteSpace(v.Name) ? v.Sku : $"{v.Sku} {v.Name}");
        return WorkshopBoardBuilder.Build(workflows, details, dashboard.ProductionDeadlines, labels);
    }

    public void Dispose() => _http?.Dispose();

    private ApiRequestSender Sender => _sender ?? throw new InvalidOperationException("Sign in first.");

    private static DateTimeOffset EventStart(EventResponse item)
    {
        try
        {
            TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(item.Timezone);
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(item.Start, DateTimeKind.Unspecified), zone));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            throw new InvalidOperationException($"The time zone for {item.Name} could not be interpreted.", ex);
        }
    }

    private static async Task<T> ReadAsync<T>(Task<ApiResult<T>> request)
    {
        ApiResult<T> result = await request;
        if (!result.IsSuccess || result.Value is null)
        {
            string message = result.Error?.Kind switch
            {
                ApiErrorKind.Connectivity => "Cannot reach the server. Check your connection and try again.",
                ApiErrorKind.Unauthenticated => "Your session has expired. Sign out and sign in again.",
                _ => result.Error?.Detail ?? result.Error?.Title ?? "The server returned an unreadable response.",
            };
            throw new InvalidOperationException(message);
        }

        return result.Value;
    }

    private async Task<IReadOnlyList<T>> PagesAsync<T>(string path)
    {
        var items = new List<T>();
        int page = 1;
        while (true)
        {
            string separator = path.Contains('?', StringComparison.Ordinal) ? "&" : "?";
            PagedResponse<T> result = await ReadAsync(Sender.GetAsync<PagedResponse<T>>(
                $"{path}{separator}page={page}&pageSize=200", CancellationToken.None));
            items.AddRange(result.Items);
            if (items.Count >= result.TotalCount)
            {
                return items;
            }

            if (result.Items.Count == 0)
            {
                throw new InvalidOperationException("The server returned an incomplete list. Try again.");
            }

            page++;
        }
    }
}
