using Microsoft.Extensions.Options;
using PenguinPlank.Application.Wholesale;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Wholesale;

namespace PenguinPlank.Api.Workers;

/// <summary>
/// Reads Willaphant order notification emails from the configured IMAP mailbox on a schedule (every 15 minutes by default),
/// so the unified Orders screen and Order Planning stay current without manual refresh.
/// </summary>
/// <remarks>
/// The sync polls the mailbox read-only and goes through <see cref="WillaphantOrderSyncService"/>, which uses a sync gate
/// to prevent concurrent executions. Each run gets its own DI scope so the scoped database context and IMAP client are never
/// captured by this singleton. Resolving the scoped service per run through <c>scope.ServiceProvider.GetRequiredService</c> is
/// the same documented exception to coding-standards §2 used by other hosted services. A failed run is recorded in the
/// sync state, logged without any credential, and retried at the next interval.
/// </remarks>
public sealed partial class WillaphantOrderSyncHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly WillaphantImapOptions _options;
    private readonly ILogger<WillaphantOrderSyncHostedService> _logger;

    /// <summary>Creates the hosted service.</summary>
    /// <param name="scopeFactory">Creates the per-run scope.</param>
    /// <param name="timeProvider">The time source used to wait between runs.</param>
    /// <param name="options">The Willaphant IMAP settings, including the sync interval.</param>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public WillaphantOrderSyncHostedService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        IOptions<WillaphantImapOptions> options,
        ILogger<WillaphantOrderSyncHostedService> logger)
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

    /// <summary>Runs one Willaphant order sync in a fresh scope.</summary>
    /// <param name="cancellationToken">A token to cancel the run.</param>
    /// <returns>The refresh result, or a failure such as IMAP credentials not being configured.</returns>
    public async Task<Result<WillaphantOrderRefreshResult>> RunOnceAsync(CancellationToken cancellationToken)
    {
        AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            IWillaphantOrderSync service = scope.ServiceProvider.GetRequiredService<IWillaphantOrderSync>();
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

        if (!_options.HasCredentials())
        {
            LogCredentialsNotConfigured();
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
                Result<WillaphantOrderRefreshResult> result = await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    LogRunCompleted(result.Value.NewOrders, result.Value.ReviewQueued, result.Value.UnparseableEmails);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Automatic Willaphant order sync is turned off (Willaphant:OrderSyncIntervalMinutes is 0).")]
    private partial void LogDisabled();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Automatic Willaphant order sync is disabled: IMAP credentials not configured. Run the credential setup script to enable automatic sync.")]
    private partial void LogCredentialsNotConfigured();

    [LoggerMessage(Level = LogLevel.Information, Message = "Willaphant order sync completed: {NewOrders} new orders imported, {ReviewQueued} queued for review, {UnparseableCount} unparseable.")]
    private partial void LogRunCompleted(int newOrders, int reviewQueued, int unparseableCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Willaphant order sync did not complete ({ErrorCode}): {Reason} It will retry at the next interval.")]
    private partial void LogRunNotCompleted(string errorCode, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Willaphant order sync failed unexpectedly; it will retry at the next interval.")]
    private partial void LogRunFailed(Exception exception);
}

