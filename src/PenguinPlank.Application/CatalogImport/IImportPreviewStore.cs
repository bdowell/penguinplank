using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// The persistence boundary for catalog import previews: the header row and the two content blobs
/// (retained records and computed plan). No query type, database context, or entity crosses it.
/// </summary>
public interface IImportPreviewStore
{
    /// <summary>Stores the header and both blobs in one save.</summary>
    /// <param name="preview">The preview to store.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stored preview identifier.</returns>
    Task<Guid> SaveAsync(NewImportPreview preview, CancellationToken cancellationToken);

    /// <summary>Reads the header of a preview, without its blobs.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The header, or <see langword="null"/> when no such preview exists.</returns>
    Task<StoredImportPreview?> GetAsync(Guid previewId, CancellationToken cancellationToken);

    /// <summary>Reads the retained-records blob of a preview.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The content, or <see langword="null"/> when the preview is unknown, expired, or applied.</returns>
    Task<ImportContent?> GetContentAsync(Guid previewId, CancellationToken cancellationToken);

    /// <summary>Reads the computed-plan blob of a preview.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The plan, or <see langword="null"/> when the preview is unknown, expired, or applied.</returns>
    Task<ImportPlan?> GetPlanAsync(Guid previewId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves new decisions and the plan recomputed from them, provided the preview still has the expected version.
    /// </summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="expectedVersion">The <see cref="StoredImportPreview.ETagToken"/> the caller read (<c>If-Match</c>).</param>
    /// <param name="decisions">The new decisions.</param>
    /// <param name="plan">The plan recomputed with <paramref name="decisions"/>.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// Success, or a failure: <see cref="ErrorCode.ImportPreviewNotFound"/> when the preview is unknown or no longer
    /// active, or <see cref="ErrorCode.StaleVersion"/> when the version is stale.
    /// </returns>
    Task<Result> SaveDecisionsAsync(
        Guid previewId,
        string expectedVersion,
        ImportDecisions decisions,
        ImportPlan plan,
        CancellationToken cancellationToken);

    /// <summary>
    /// Atomically moves an active, unexpired preview to <see cref="ImportPreviewStatus.Applying"/>.
    /// </summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="nowUtc">The current instant; a preview at or past its expiry cannot be claimed.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true"/> when this call claimed the preview.</returns>
    Task<bool> TryClaimForApplyAsync(Guid previewId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Marks a claimed preview applied and deletes its blobs. The header is kept.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="runId">The import run that applied it.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the change is saved.</returns>
    Task MarkAppliedAsync(Guid previewId, Guid runId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the blobs of up to <paramref name="batchSize"/> previews whose expiry has passed and marks them
    /// expired. Header, file name, hash, and outcome counts are kept. Calling it again changes nothing more.
    /// </summary>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="batchSize">The largest number of previews to purge in this call.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of previews purged.</returns>
    Task<int> PurgeExpiredAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken);
}
