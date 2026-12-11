using PenguinPlank.Application.CatalogImport;

namespace PenguinPlank.Api.Workers;

/// <summary>
/// Periodically purges the content of expired catalog import previews (requirement 7.14).
/// </summary>
/// <remarks>
/// Each run gets its own DI scope so the scoped database context is never captured by this
/// singleton. A failed run is logged and the loop continues; the purge is idempotent, so the next
/// run retries. Log events carry counts only, never a cell value (requirement 13.8).
/// </remarks>
/// <remarks>
/// Resolving the scoped use case per run through <c>scope.ServiceProvider.GetRequiredService</c> is
/// a deliberate, documented exception to coding-standards &#167;2. A singleton
/// <see cref="BackgroundService"/> cannot constructor-inject a scoped use case and its scoped
/// database context without capturing them; creating a scope per run and resolving from it is the
/// framework-sanctioned host pattern. Business decisions stay in the injected
/// <see cref="PurgeExpiredImportPreviewsUseCase"/>.
/// </remarks>
public sealed partial class ImportPreviewRetentionHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly CatalogImportOptions _options;
    private readonly ILogger<ImportPreviewRetentionHostedService> _logger;

    /// <summary>Creates the hosted service.</summary>
    /// <param name="scopeFactory">Creates the per-run scope.</param>
    /// <param name="timeProvider">The time source used to wait between runs.</param>
    /// <param name="options">The import settings, including the purge interval.</param>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the options are not valid.</exception>
    public ImportPreviewRetentionHostedService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        CatalogImportOptions options,
        ILogger<ImportPreviewRetentionHostedService> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        if (!options.IsValid())
        {
            throw new InvalidOperationException("CatalogImport options require positive values.");
        }

        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _options = options;
        _logger = logger;
    }

    /// <summary>Runs one purge in a fresh scope.</summary>
    /// <param name="cancellationToken">A token to cancel the run.</param>
    /// <returns>The number of previews purged.</returns>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();

        await using (scope.ConfigureAwait(false))
        {
            PurgeExpiredImportPreviewsUseCase useCase =
                scope.ServiceProvider.GetRequiredService<PurgeExpiredImportPreviewsUseCase>();

            return await useCase.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan interval = TimeSpan.FromMinutes(_options.PurgeIntervalMinutes);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int purged = await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                LogRunCompleted(purged);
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

    [LoggerMessage(Level = LogLevel.Debug, Message = "Import preview purge run completed: purged {PurgedCount}.")]
    private partial void LogRunCompleted(int purgedCount);

    [LoggerMessage(Level = LogLevel.Error, Message = "Import preview purge run failed; it will retry at the next interval.")]
    private partial void LogRunFailed(Exception exception);
}
