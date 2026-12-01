using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Records a failed apply after its transaction rolled back, in a separate save, so the failure audit
/// survives the rollback (requirement 12.3).
/// </summary>
public interface IImportFailureAuditor
{
    /// <summary>Records the failed apply.</summary>
    /// <param name="previewId">The preview whose apply failed.</param>
    /// <param name="fileSha256">The lowercase hexadecimal SHA-256 of the file.</param>
    /// <param name="code">The stable error code of the failure.</param>
    /// <param name="actor">The Owner who attempted the apply.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the audit entry is saved.</returns>
    Task RecordFailedApplyAsync(
        Guid previewId,
        string fileSha256,
        ErrorCode code,
        ActorContext actor,
        CancellationToken cancellationToken);
}
