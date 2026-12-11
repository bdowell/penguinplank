using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
namespace PenguinPlank.Application.Production;

/// <summary>Validated options for production attachments.</summary>
public sealed class ProductionAttachmentOptions
{
    /// <summary>The configuration section, for example <c>ProductionAttachments:MaxBytes</c>.</summary>
    public const string SectionName = "ProductionAttachments";

    /// <summary>Gets or sets the largest file accepted, in bytes. Defaults to 25 MB.</summary>
    public long MaxBytes { get; set; } = AttachmentFilePolicy.DefaultMaximumBytes;

    /// <summary>Checks the options.</summary>
    /// <returns>Whether the limit is between 1 byte and 1 GB.</returns>
    public bool IsValid() => MaxBytes is > 0 and <= 1024L * 1024 * 1024;
}

/// <summary>A file written to the attachment area of the file store.</summary>
/// <param name="StorageKey">The randomized key, never derived from the file name.</param>
/// <param name="SizeBytes">The bytes written.</param>
/// <param name="Checksum">The SHA-256 checksum, as lower-case hex.</param>
public sealed record StoredAttachmentFile(string StorageKey, long SizeBytes, string Checksum);

/// <summary>Stores attachment content outside the database and the web root. Callers authorize every read.</summary>
public interface IAttachmentFileStore
{
    /// <summary>Writes the content under a new random key.</summary>
    /// <param name="content">The content, read to the end.</param>
    /// <param name="maximumBytes">The size limit; a longer stream is rejected and nothing is kept.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stored file, or an <see cref="ErrorCode.UploadRejected"/> failure when it is too large.</returns>
    Task<Result<StoredAttachmentFile>> SaveAsync(Stream content, long maximumBytes, CancellationToken cancellationToken);

    /// <summary>Opens stored content for an already authorized read.</summary>
    /// <param name="storageKey">The key.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A stream the caller disposes, or <see langword="null"/> when the file is missing.</returns>
    Task<Stream?> OpenAsync(string storageKey, CancellationToken cancellationToken);

    /// <summary>Deletes stored content; deleting a missing file succeeds.</summary>
    /// <param name="storageKey">The key.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the file is gone.</returns>
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken);
}

/// <summary>One uploaded file of an attachment.</summary>
/// <param name="Id">The version.</param>
/// <param name="VersionNumber">Its number, from 1.</param>
/// <param name="FileName">The uploaded file name.</param>
/// <param name="ContentType">The content type it is served with.</param>
/// <param name="SizeBytes">Its size.</param>
/// <param name="UploadedAtUtc">When it was uploaded.</param>
/// <param name="CanViewInline">Whether a browser may show it in place.</param>
public sealed record AttachmentVersionView(Guid Id, int VersionNumber, string FileName, string ContentType, long SizeBytes, DateTimeOffset UploadedAtUtc, bool CanViewInline);

/// <summary>An attachment, where it applies, and its versions, newest first.</summary>
public sealed record AttachmentView(
    Guid Id,
    AttachmentKind Kind,
    AttachmentScope Scope,
    string Title,
    Guid? ProductId,
    string? ProductName,
    Guid? VariantId,
    string? VariantLabel,
    Guid? WorkflowId,
    string? WorkflowName,
    Guid? StageId,
    string? StageName,
    bool IsArchived,
    string ETag,
    IReadOnlyList<AttachmentVersionView> Versions)
{
    /// <summary>Gets the newest version.</summary>
    public AttachmentVersionView? Current => Versions.Count == 0 ? null : Versions[0];
}

/// <summary>An attachment of a batch: the version assigned to it, if any, and whether it applies to new batches.</summary>
/// <param name="Attachment">The attachment with all of its versions.</param>
/// <param name="AssignedVersion">The version assigned to the batch, or <see langword="null"/> when none is.</param>
/// <param name="AssignedAtUtc">When it was assigned.</param>
/// <param name="AssignedByUserId">Who assigned it, or <see langword="null"/> when it was given when the batch was created.</param>
/// <param name="IsExplicit">Whether an owner assigned it explicitly.</param>
/// <param name="Scope">Where it applies for this batch's product and variant.</param>
/// <param name="Applies">Whether a new batch of the same product, variant and workflow would get it now.</param>
public sealed record BatchAttachmentView(
    AttachmentView Attachment,
    AttachmentVersionView? AssignedVersion,
    DateTimeOffset? AssignedAtUtc,
    Guid? AssignedByUserId,
    bool IsExplicit,
    AttachmentScope Scope,
    bool Applies = true)
{
    /// <summary>Gets a value indicating whether a newer version than the assigned one exists.</summary>
    public bool HasNewerVersion => AssignedVersion is not null && Attachment.Current is { } current && current.VersionNumber > AssignedVersion.VersionNumber;
}

/// <summary>A batch's attachments: those assigned to it, and current ones that apply but are not assigned yet.</summary>
/// <param name="BatchId">The batch.</param>
/// <param name="ProductName">The batch product's name.</param>
/// <param name="VariantLabel">The batch variant's label.</param>
/// <param name="Items">The attachments.</param>
public sealed record BatchAttachmentsView(Guid BatchId, string ProductName, string VariantLabel, IReadOnlyList<BatchAttachmentView> Items)
{
    /// <summary>Gets a value indicating whether any version is assigned to the batch.</summary>
    public bool HasAssignments => Items.Any(item => item.AssignedVersion is not null);
}

/// <summary>What the file store holds for a version.</summary>
/// <param name="FileName">The uploaded file name.</param>
/// <param name="ContentType">The content type to serve.</param>
/// <param name="StorageKey">The file store key.</param>
/// <param name="CanViewInline">Whether a browser may show it in place.</param>
public sealed record StoredAttachmentVersion(string FileName, string ContentType, string StorageKey, bool CanViewInline);

/// <summary>An uploaded file.</summary>
/// <param name="FileName">The name the browser sent.</param>
/// <param name="Content">The content; it must support seeking so its first bytes can be checked before it is stored.</param>
/// <param name="SizeBytes">Its size.</param>
public sealed record AttachmentUpload(string? FileName, Stream Content, long SizeBytes);

/// <summary>The metadata and versions of production attachments, and their assignment to batches.</summary>
public interface IProductionAttachmentStore
{
    /// <summary>Checks that the product, variant and stage exist and belong together.</summary>
    /// <param name="placement">The requested place.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stage's workflow, or <see langword="null"/> for a whole-product SOP; or a failure.</returns>
    Task<Result<Guid?>> CheckPlacementAsync(AttachmentPlacement placement, CancellationToken cancellationToken);

    /// <summary>Adds an attachment with its first version.</summary>
    /// <param name="attachment">The attachment.</param>
    /// <param name="version">Its first version.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when both are saved.</returns>
    Task AddAsync(ProductionAttachment attachment, ProductionAttachmentVersion version, CancellationToken cancellationToken);

    /// <summary>Gets an attachment's kind.</summary>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Its kind, or a not-found failure.</returns>
    Task<Result<AttachmentKind>> GetKindAsync(Guid attachmentId, CancellationToken cancellationToken);

    /// <summary>Adds the next version of an attachment, if it has not changed since it was read.</summary>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="expectedRowVersion">The version the owner saw.</param>
    /// <param name="version">The new version; its number is set here.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a stale-version or not-found failure.</returns>
    Task<Result> AddVersionAsync(Guid attachmentId, byte[] expectedRowVersion, ProductionAttachmentVersion version, CancellationToken cancellationToken);

    /// <summary>Renames, archives or restores an attachment, if it has not changed since it was read.</summary>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="expectedRowVersion">The version the owner saw.</param>
    /// <param name="title">The new title, or <see langword="null"/> to keep it.</param>
    /// <param name="archived">Whether to archive or restore it, or <see langword="null"/> to keep it as is.</param>
    /// <param name="actorId">Who made the change.</param>
    /// <param name="nowUtc">When.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a stale-version or not-found failure.</returns>
    Task<Result> UpdateAsync(Guid attachmentId, byte[] expectedRowVersion, string? title, bool? archived, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Lists attachments of a product (its own and the shared SOPs of the workflows it could use) or of a workflow.</summary>
    /// <param name="productId">The product, or <see langword="null"/>.</param>
    /// <param name="workflowId">The workflow whose shared stage SOPs to list, or <see langword="null"/>.</param>
    /// <param name="includeArchived">Whether to include archived attachments.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The attachments.</returns>
    Task<IReadOnlyList<AttachmentView>> ListAsync(Guid? productId, Guid? workflowId, bool includeArchived, CancellationToken cancellationToken);

    /// <summary>Gets what the file store holds for a version, archived or not.</summary>
    /// <param name="versionId">The version.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stored version, or <see langword="null"/>.</returns>
    Task<StoredAttachmentVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>Gets a batch's assigned attachments and the current ones that apply to it.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The view, or <see langword="null"/> when the batch does not exist.</returns>
    Task<BatchAttachmentsView?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken);

    /// <summary>Assigns a version of an attachment to an open batch, replacing the version it had.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="versionId">The version, or <see langword="null"/> for the newest.</param>
    /// <param name="actorId">Who assigned it.</param>
    /// <param name="nowUtc">When.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a failure saying why it cannot be assigned.</returns>
    Task<Result> AssignAsync(Guid batchId, Guid attachmentId, Guid? versionId, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken);

    /// <summary>Assigns the newest version of every current attachment that applies to an open batch and has none yet.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="actorId">Who assigned them.</param>
    /// <param name="nowUtc">When.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number assigned, or a failure.</returns>
    Task<Result<int>> AssignCurrentAsync(Guid batchId, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken);
}

/// <summary>
/// Uploads, versions, renames and archives production attachments, and assigns their versions to batches. Owners change
/// them; staff and owners read them. A file is validated before it is stored, and a stored file whose record cannot be
/// saved is deleted again, so a failed upload leaves no attachment behind.
/// </summary>
public sealed class ProductionAttachmentService
{
    private readonly IProductionAttachmentStore _store;
    private readonly IAttachmentFileStore _files;
    private readonly IIdentifierGenerator _ids;
    private readonly TimeProvider _clock;
    private readonly long _maximumBytes;

    /// <summary>Creates the service.</summary>
    /// <param name="store">The attachment records.</param>
    /// <param name="files">The file content.</param>
    /// <param name="ids">Creates identifiers.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="options">The size limit.</param>
    public ProductionAttachmentService(
        IProductionAttachmentStore store,
        IAttachmentFileStore files,
        IIdentifierGenerator ids,
        TimeProvider clock,
        ProductionAttachmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(options);
        _store = store;
        _files = files;
        _ids = ids;
        _clock = clock;
        _maximumBytes = options.MaxBytes;
    }

    /// <summary>Gets the largest file accepted, in bytes.</summary>
    public long MaximumBytes => _maximumBytes;

    /// <summary>Adds an attachment with its first file.</summary>
    /// <param name="placement">Where it applies.</param>
    /// <param name="title">Its title.</param>
    /// <param name="upload">The file.</param>
    /// <param name="actor">The owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new attachment, or a failure saying why nothing was added.</returns>
    public async Task<Result<Guid>> CreateAsync(AttachmentPlacement placement, string? title, AttachmentUpload upload, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(placement);
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<Guid>(ErrorCode.Forbidden, "Only an owner can add attachments.");
        }

        Result<AttachmentScope> scope = AttachmentScopePolicy.Decide(placement);
        Result<string> normalizedTitle = AttachmentScopePolicy.NormalizeTitle(title);
        if (scope.IsFailure || normalizedTitle.IsFailure)
        {
            return Result.Failure<Guid>(scope.IsFailure ? scope.Error : normalizedTitle.Error);
        }

        Result<(string FileName, AttachmentFileType Type)> file = await CheckFileAsync(placement.Kind, upload, cancellationToken).ConfigureAwait(false);
        if (file.IsFailure)
        {
            return Result.Failure<Guid>(file.Error);
        }

        Result<Guid?> workflow = await _store.CheckPlacementAsync(placement, cancellationToken).ConfigureAwait(false);
        if (workflow.IsFailure)
        {
            return Result.Failure<Guid>(workflow.Error);
        }

        DateTimeOffset now = _clock.GetUtcNow();
        var attachment = new ProductionAttachment
        {
            Id = _ids.NewId(),
            Kind = placement.Kind,
            Title = normalizedTitle.Value,
            ProductId = placement.ProductId,
            VariantId = placement.VariantId,
            ProductionWorkflowId = workflow.Value,
            WorkflowStageId = placement.WorkflowStageId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        Result stored = await StoreAsync(upload, file.Value, attachment.Id, actor, now,
            async version =>
            {
                await _store.AddAsync(attachment, version, cancellationToken).ConfigureAwait(false);
                return Result.Success();
            }, cancellationToken).ConfigureAwait(false);
        return stored.IsFailure ? Result.Failure<Guid>(stored.Error) : Result.Success(attachment.Id);
    }

    /// <summary>Replaces an attachment's file with a new version; earlier versions are kept unchanged.</summary>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="eTag">The attachment version the owner saw.</param>
    /// <param name="upload">The file.</param>
    /// <param name="actor">The owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a failure saying why no version was added.</returns>
    public async Task<Result> AddVersionAsync(Guid attachmentId, string? eTag, AttachmentUpload upload, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only an owner can replace attachments.");
        }

        if (!TryVersion(eTag, out byte[] expected))
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the attachment before replacing its file.");
        }

        Result<AttachmentKind> kind = await _store.GetKindAsync(attachmentId, cancellationToken).ConfigureAwait(false);
        if (kind.IsFailure)
        {
            return Result.Failure(kind.Error);
        }

        Result<(string FileName, AttachmentFileType Type)> file = await CheckFileAsync(kind.Value, upload, cancellationToken).ConfigureAwait(false);
        if (file.IsFailure)
        {
            return Result.Failure(file.Error);
        }

        return await StoreAsync(upload, file.Value, attachmentId, actor, _clock.GetUtcNow(),
            version => _store.AddVersionAsync(attachmentId, expected, version, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Renames, archives or restores an attachment.</summary>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="eTag">The attachment version the owner saw.</param>
    /// <param name="title">The new title, or <see langword="null"/> to keep it.</param>
    /// <param name="archived">Whether to archive or restore it, or <see langword="null"/>.</param>
    /// <param name="actor">The owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a failure.</returns>
    public async Task<Result> UpdateAsync(Guid attachmentId, string? eTag, string? title, bool? archived, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only an owner can change attachments.");
        }

        if (!TryVersion(eTag, out byte[] expected))
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the attachment before changing it.");
        }

        string? normalized = null;
        if (title is not null)
        {
            Result<string> checkedTitle = AttachmentScopePolicy.NormalizeTitle(title);
            if (checkedTitle.IsFailure)
            {
                return Result.Failure(checkedTitle.Error);
            }

            normalized = checkedTitle.Value;
        }

        return await _store.UpdateAsync(attachmentId, expected, normalized, archived, actor.UserId, _clock.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lists attachments.</summary>
    /// <param name="productId">The product, or <see langword="null"/>.</param>
    /// <param name="workflowId">The workflow, or <see langword="null"/>.</param>
    /// <param name="includeArchived">Whether to include archived ones.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The attachments.</returns>
    public Task<IReadOnlyList<AttachmentView>> ListAsync(Guid? productId, Guid? workflowId, bool includeArchived, CancellationToken cancellationToken) =>
        _store.ListAsync(productId, workflowId, includeArchived, cancellationToken);

    /// <summary>Opens a version's file for an authorized reader; archived versions stay readable.</summary>
    /// <param name="versionId">The version.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The version and an open stream the caller disposes, or a not-found failure.</returns>
    public async Task<Result<(StoredAttachmentVersion Version, Stream Content)>> OpenAsync(Guid versionId, CancellationToken cancellationToken)
    {
        StoredAttachmentVersion? version = await _store.GetVersionAsync(versionId, cancellationToken).ConfigureAwait(false);
        Stream? content = version is null ? null : await _files.OpenAsync(version.StorageKey, cancellationToken).ConfigureAwait(false);
        return version is null || content is null
            ? Result.Failure<(StoredAttachmentVersion, Stream)>(ErrorCode.NotFound, "The attachment file was not found.")
            : Result.Success((version, content));
    }

    /// <summary>Gets a batch's attachments.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The view, or a not-found failure.</returns>
    public async Task<Result<BatchAttachmentsView>> GetBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        BatchAttachmentsView? view = await _store.GetBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        return view is null ? Result.Failure<BatchAttachmentsView>(ErrorCode.NotFound, "The batch was not found.") : Result.Success(view);
    }

    /// <summary>Assigns an attachment version to a batch, explicitly, recording who did it and when.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="attachmentId">The attachment.</param>
    /// <param name="versionId">The version, or <see langword="null"/> for the newest.</param>
    /// <param name="actor">The owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Success, or a failure.</returns>
    public Task<Result> AssignAsync(Guid batchId, Guid attachmentId, Guid? versionId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return actor.Role != Role.Owner
            ? Task.FromResult(Result.Failure(ErrorCode.Forbidden, "Only an owner can change a batch's attachments."))
            : _store.AssignAsync(batchId, attachmentId, versionId, actor.UserId, _clock.GetUtcNow(), cancellationToken);
    }

    /// <summary>Assigns the current version of every applicable attachment a batch has none of, for batches made before attachments.</summary>
    /// <param name="batchId">The batch.</param>
    /// <param name="actor">The owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number assigned, or a failure.</returns>
    public Task<Result<int>> AssignCurrentAsync(Guid batchId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return actor.Role != Role.Owner
            ? Task.FromResult(Result.Failure<int>(ErrorCode.Forbidden, "Only an owner can change a batch's attachments."))
            : _store.AssignCurrentAsync(batchId, actor.UserId, _clock.GetUtcNow(), cancellationToken);
    }

    private static bool TryVersion(string? eTag, out byte[] version)
    {
        version = [];
        return eTag is not null && ETag.TryParse(eTag, out version) && version.Length == 8;
    }

    // Checks the name, size and first bytes before anything is stored.
    private async Task<Result<(string FileName, AttachmentFileType Type)>> CheckFileAsync(AttachmentKind kind, AttachmentUpload upload, CancellationToken cancellationToken)
    {
        Result<string> name = AttachmentScopePolicy.NormalizeFileName(upload.FileName);
        if (name.IsFailure)
        {
            return Result.Failure<(string, AttachmentFileType)>(name.Error);
        }

        if (!upload.Content.CanSeek)
        {
            throw new ArgumentException("The upload stream must support seeking.", nameof(upload));
        }

        byte[] probe = new byte[AttachmentFilePolicy.ProbeLength];
        int read = 0;
        while (read < probe.Length)
        {
            int count = await upload.Content.ReadAsync(probe.AsMemory(read), cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            read += count;
        }

        upload.Content.Position = 0;
        Result<AttachmentFileType> type = AttachmentFilePolicy.Validate(kind, name.Value, upload.SizeBytes, probe.AsSpan(0, read), _maximumBytes);
        return type.IsFailure
            ? Result.Failure<(string, AttachmentFileType)>(type.Error)
            : Result.Success((name.Value, type.Value));
    }

    // Writes the file, then the record. A record that fails is undone by deleting the file, so nothing broken is left.
    private async Task<Result> StoreAsync(
        AttachmentUpload upload,
        (string FileName, AttachmentFileType Type) file,
        Guid attachmentId,
        ActorContext actor,
        DateTimeOffset now,
        Func<ProductionAttachmentVersion, Task> save,
        CancellationToken cancellationToken) =>
        await StoreAsync(upload, file, attachmentId, actor, now, async version =>
        {
            await save(version).ConfigureAwait(false);
            return Result.Success();
        }, cancellationToken).ConfigureAwait(false);

    private async Task<Result> StoreAsync(
        AttachmentUpload upload,
        (string FileName, AttachmentFileType Type) file,
        Guid attachmentId,
        ActorContext actor,
        DateTimeOffset now,
        Func<ProductionAttachmentVersion, Task<Result>> save,
        CancellationToken cancellationToken)
    {
        Result<StoredAttachmentFile> stored = await _files.SaveAsync(upload.Content, _maximumBytes, cancellationToken).ConfigureAwait(false);
        if (stored.IsFailure)
        {
            return Result.Failure(stored.Error);
        }

        var version = new ProductionAttachmentVersion
        {
            Id = _ids.NewId(),
            ProductionAttachmentId = attachmentId,
            VersionNumber = 1,
            FileName = file.FileName,
            ContentType = file.Type.ContentType,
            SizeBytes = stored.Value.SizeBytes,
            Checksum = stored.Value.Checksum,
            StorageKey = stored.Value.StorageKey,
            UploadedByUserId = actor.UserId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        Result saved;
        try
        {
            saved = await save(version).ConfigureAwait(false);
        }
        catch
        {
            await _files.DeleteAsync(stored.Value.StorageKey, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        if (saved.IsFailure)
        {
            await _files.DeleteAsync(stored.Value.StorageKey, CancellationToken.None).ConfigureAwait(false);
        }

        return saved;
    }
}
