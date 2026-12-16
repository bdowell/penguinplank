using Microsoft.Extensions.Options;
using PenguinPlank.Application.ShopifySync;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.ShopifySync;

namespace PenguinPlank.Api.Workers;

/// <summary>
/// Reads open Shopify orders into the local snapshot on a schedule (every 15 minutes by default), so Order Planning stays
/// current without the owner pressing Refresh.
/// </summary>
/// <remarks>
/// The sync is read-only toward Shopify and goes through <see cref="ShopifyOrderService"/>, which shares the per-connection
/// sync gate with the manual refresh, so the two never run at once. Each run gets its own DI scope so the scoped database
/// context is never captured by this singleton. Resolving the scoped service per run through
/// <c>scope.ServiceProvider.GetRequiredService</c> is the same documented exception to coding-standards &#167;2 used by the
/// other hosted services. A failed run is recorded in the snapshot's sync state, logged without any credential, and retried at
/// the next interval.
/// </remarks>
public sealed partial class ShopifyOrderSyncHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ShopifyAdminOptions _options;
    private readonly ILogger<ShopifyOrderSyncHostedService> _logger;

    /// <summary>Creates the hosted service.</summary>
    /// <param name="scopeFactory">Creates the per-run scope.</param>
    /// <param name="timeProvider">The time source used to wait between runs.</param>
    /// <param name="options">The Shopify settings, including the sync interval.</param>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public ShopifyOrderSyncHostedService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        IOptions<ShopifyAdminOptions> options,
        ILogger<ShopifyOrderSyncHostedService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>Runs one order read in a fresh scope.</summary>
    /// <param name="cancellationToken">A token to cancel the run.</param>
    /// <returns>The refresh result, or a failure such as Shopify not being connected.</returns>
    public async Task<Result<ShopifyOrderRefreshResult>> RunOnceAsync(CancellationToken cancellationToken)
    {
        AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();

        await using (scope.ConfigureAwait(false))
        {
            ShopifyOrderService service = scope.ServiceProvider.GetRequiredService<ShopifyOrderService>();
            return await service.RefreshScheduledAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.OrderSyncIntervalMinutes <= 0)
        {
            LogDisabled();
            return;
        }

        TimeSpan interval = TimeSpan.FromMinutes(_options.OrderSyncIntervalMinutes);

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(_options.OrderSyncStartDelaySeconds), _timeProvider, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Result<ShopifyOrderRefreshResult> result = await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    LogRunCompleted(result.Value.OpenOrders, result.Value.Closed);
                }
                else
                {
                    LogRunNotCompleted(result.Error.Code.ToString(), result.Error.Message);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogRunFailed(exception);
            }

            try
            {
                await Task.Delay(interval, _timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Automatic Shopify order sync is turned off (Shopify:OrderSyncIntervalMinutes is 0).")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Shopify order sync completed: {OpenOrders} open orders, {ClosedOrders} left planning.")]
    private partial void LogRunCompleted(int openOrders, int closedOrders);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shopify order sync did not complete ({ErrorCode}): {Reason} It will retry at the next interval.")]
    private partial void LogRunNotCompleted(string errorCode, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Shopify order sync failed unexpectedly; it will retry at the next interval.")]
    private partial void LogRunFailed(Exception exception);
}
