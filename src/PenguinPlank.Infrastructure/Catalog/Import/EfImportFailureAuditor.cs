using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Catalog.Import;

/// <summary>
/// The EF Core implementation of <see cref="IImportFailureAuditor"/>. It saves one <c>ImportRunFailed</c>
/// <see cref="AuditEntry"/> in its own <c>SaveChanges</c>, after the apply transaction rolled back. The entry
/// carries only the actor, the file hash, and the stable error code; no row content reaches it. No run exists
/// for a failed apply, so the entry refers to the preview.
/// </summary>
public sealed class EfImportFailureAuditor : IImportFailureAuditor
{
    internal const string ActionName = "ImportRunFailed";
    internal const string PreviewEntityType = "ImportPreview";

    private readonly PenguinPlankDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the auditor over the scoped application database context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <param name="timeProvider">The clock used for the entry timestamp.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public EfImportFailureAuditor(PenguinPlankDbContext dbContext, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContext = dbContext;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task RecordFailedApplyAsync(
        Guid previewId,
        string fileSha256,
        ErrorCode code,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileSha256);
        ArgumentNullException.ThrowIfNull(actor);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        _dbContext.Set<AuditEntry>().Add(new AuditEntry
        {
            Id = Guid.NewGuid(),
            ActorId = actor.UserId,
            Action = ActionName,
            EntityType = PreviewEntityType,
            EntityId = previewId,
            Timestamp = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            PermittedChangeSummary =
                $"Failed; {AuditPermittedDetailKeys.ErrorCode}={code}; {AuditPermittedDetailKeys.FileSha256}={fileSha256}",
        });

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
