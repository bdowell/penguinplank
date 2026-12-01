namespace PenguinPlank.Application.CatalogImport;

/// <summary>The persistence boundary for import runs. A preview has at most one run.</summary>
public interface IImportRunStore
{
    /// <summary>Adds a run inside the apply transaction.</summary>
    /// <param name="run">The run to add.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the run is added.</returns>
    Task AddAsync(NewImportRun run, CancellationToken cancellationToken);

    /// <summary>Reads a run.</summary>
    /// <param name="runId">The run identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The run, or <see langword="null"/> when none exists.</returns>
    Task<ImportRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Finds the run that applied a preview.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The run, or <see langword="null"/> when the preview was not applied.</returns>
    Task<ImportRunRecord?> FindByPreviewAsync(Guid previewId, CancellationToken cancellationToken);

    /// <summary>Finds the run recorded under an apply idempotency key.</summary>
    /// <param name="idempotencyKey">The idempotency key of the apply request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The run, or <see langword="null"/> when none exists.</returns>
    Task<ImportRunRecord?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Finds when the same file was last applied for a connection (requirement 7.15).</summary>
    /// <param name="connectionId">The connection identifier.</param>
    /// <param name="fileSha256">The lowercase hexadecimal SHA-256 of the file.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The latest apply instant, or <see langword="null"/> when the file was never applied.</returns>
    Task<DateTimeOffset?> FindLastAppliedAsync(Guid connectionId, string fileSha256, CancellationToken cancellationToken);
}
