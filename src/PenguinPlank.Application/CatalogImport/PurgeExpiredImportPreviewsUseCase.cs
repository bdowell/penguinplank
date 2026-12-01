namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Deletes the content blobs of previews past their expiry and marks them expired, keeping each header,
/// file name, hash, and outcome counts (requirement 7.14). The operation is idempotent: a second run
/// finds nothing more to purge.
/// </summary>
public sealed class PurgeExpiredImportPreviewsUseCase
{
    private readonly IImportPreviewStore _previewStore;
    private readonly TimeProvider _timeProvider;
    private readonly CatalogImportOptions _options;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="previewStore">Purges the expired previews.</param>
    /// <param name="timeProvider">The clock used to decide which previews have expired.</param>
    /// <param name="options">The import settings, including the purge batch size.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public PurgeExpiredImportPreviewsUseCase(
        IImportPreviewStore previewStore,
        TimeProvider timeProvider,
        CatalogImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(previewStore);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        _previewStore = previewStore;
        _timeProvider = timeProvider;
        _options = options;
    }

    /// <summary>Purges one batch of expired previews.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of previews purged in this batch.</returns>
    /// <exception cref="InvalidOperationException">The options are not valid.</exception>
    public async Task<int> ExecuteAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_options.IsValid())
        {
            throw new InvalidOperationException("CatalogImport options require positive values.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        return await _previewStore
            .PurgeExpiredAsync(now, _options.PurgeBatchSize, cancellationToken)
            .ConfigureAwait(false);
    }
}
