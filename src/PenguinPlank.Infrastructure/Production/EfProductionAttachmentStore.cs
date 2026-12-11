using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Production;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Infrastructure.Persistence;
namespace PenguinPlank.Infrastructure.Production;

/// <summary>Stores production attachments, their versions, and the versions assigned to batches.</summary>
public sealed class EfProductionAttachmentStore : IProductionAttachmentStore
{
    private readonly PenguinPlankDbContext _db;
    private readonly IIdentifierGenerator _ids;
    private readonly IConcurrentUpdateExecutor _concurrency;

    /// <summary>Creates the store.</summary>
    /// <param name="db">The context.</param>
    /// <param name="ids">Creates identifiers.</param>
    /// <param name="concurrency">Saves with an optimistic version check.</param>
    public EfProductionAttachmentStore(PenguinPlankDbContext db, IIdentifierGenerator ids, IConcurrentUpdateExecutor concurrency)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(concurrency);
        _db = db;
        _ids = ids;
        _concurrency = concurrency;
    }

    /// <inheritdoc />
    public async Task<Result<Guid?>> CheckPlacementAsync(AttachmentPlacement placement, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(placement);
        if (placement.ProductId is Guid productId
            && !await _db.Products.AsNoTracking().AnyAsync(product => product.Id == productId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure<Guid?>(ErrorCode.Validation, "The product was not found.");
        }

        if (placement.VariantId is Guid variantId
            && !await _db.ProductVariants.AsNoTracking().AnyAsync(variant => variant.Id == variantId && variant.ProductId == placement.ProductId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure<Guid?>(ErrorCode.Validation, "The variant does not belong to this product.");
        }

        if (placement.WorkflowStageId is not Guid stageId)
        {
            return Result.Success<Guid?>(null);
        }

        var stage = await _db.WorkflowStages.AsNoTracking().Where(item => item.Id == stageId)
            .Select(item => new { item.ProductionWorkflowId, item.SequenceOrder }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return stage is null || stage.SequenceOrder == WorkflowStage.RetiredSequenceOrder
            ? Result.Failure<Guid?>(ErrorCode.Validation, "The workflow stage was not found or has been removed.")
            : Result.Success<Guid?>(stage.ProductionWorkflowId);
    }

    /// <inheritdoc />
    public async Task AddAsync(ProductionAttachment attachment, ProductionAttachmentVersion version, CancellationToken cancellationToken)
    {
        _db.ProductionAttachments.Add(attachment);
        _db.ProductionAttachmentVersions.Add(version);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<AttachmentKind>> GetKindAsync(Guid attachmentId, CancellationToken cancellationToken)
    {
        AttachmentKind? kind = await _db.ProductionAttachments.AsNoTracking().Where(item => item.Id == attachmentId)
            .Select(item => (AttachmentKind?)item.Kind).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return kind is AttachmentKind found ? Result.Success(found) : Result.Failure<AttachmentKind>(ErrorCode.NotFound, "The attachment was not found.");
    }

    /// <inheritdoc />
    public async Task<Result> AddVersionAsync(Guid attachmentId, byte[] expectedRowVersion, ProductionAttachmentVersion version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        ProductionAttachment? attachment = await _db.ProductionAttachments.SingleOrDefaultAsync(item => item.Id == attachmentId, cancellationToken).ConfigureAwait(false);
        if (attachment is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The attachment was not found.");
        }

        int latest = await _db.ProductionAttachmentVersions.Where(item => item.ProductionAttachmentId == attachmentId)
            .MaxAsync(item => (int?)item.VersionNumber, cancellationToken).ConfigureAwait(false) ?? 0;
        version.VersionNumber = latest + 1;
        _db.ProductionAttachmentVersions.Add(version);

        // Touching the attachment makes the version check cover the new file, so two replacements cannot both win.
        attachment.UpdatedAtUtc = version.CreatedAtUtc;
        return await SaveCheckedAsync(attachment, expectedRowVersion, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result> UpdateAsync(Guid attachmentId, byte[] expectedRowVersion, string? title, bool? archived, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ProductionAttachment? attachment = await _db.ProductionAttachments.SingleOrDefaultAsync(item => item.Id == attachmentId, cancellationToken).ConfigureAwait(false);
        if (attachment is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The attachment was not found.");
        }

        if (title is not null)
        {
            attachment.Title = title;
        }

        if (archived is bool archive && archive != attachment.ArchivedAtUtc.HasValue)
        {
            attachment.ArchivedAtUtc = archive ? nowUtc : null;
            attachment.ArchivedByUserId = archive ? actorId : null;
        }

        attachment.UpdatedAtUtc = nowUtc;
        return await SaveCheckedAsync(attachment, expectedRowVersion, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AttachmentView>> ListAsync(Guid? productId, Guid? workflowId, bool includeArchived, CancellationToken cancellationToken)
    {
        IQueryable<ProductionAttachment> query = _db.ProductionAttachments.AsNoTracking();
        query = (productId, workflowId) switch
        {
            (Guid product, _) => query.Where(item => item.ProductId == product),
            (null, Guid workflow) => query.Where(item => item.ProductId == null && item.ProductionWorkflowId == workflow),
            _ => query.Where(_ => false),
        };
        if (!includeArchived)
        {
            query = query.Where(item => item.ArchivedAtUtc == null);
        }

        List<ProductionAttachment> attachments = await query.ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. (await ToViewsAsync(attachments, cancellationToken).ConfigureAwait(false)).Values
            .OrderBy(view => view.Kind).ThenBy(view => view.WorkflowName).ThenBy(view => view.StageName).ThenBy(view => view.Title, StringComparer.OrdinalIgnoreCase)];
    }

    /// <inheritdoc />
    public async Task<StoredAttachmentVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken)
    {
        ProductionAttachmentVersion? version = await _db.ProductionAttachmentVersions.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == versionId, cancellationToken).ConfigureAwait(false);
        return version is null ? null : new StoredAttachmentVersion(version.FileName, version.ContentType, version.StorageKey, CanViewInline(version));
    }

    /// <inheritdoc />
    public async Task<BatchAttachmentsView?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        BatchFacts? batch = await LoadBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        if (batch is null)
        {
            return null;
        }

        List<BatchAttachmentAssignment> assigned = await _db.BatchAttachmentAssignments.AsNoTracking()
            .Where(item => item.ProductionBatchId == batchId && item.ReplacedAtUtc == null).ToListAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, AttachmentScope> applies = batch.Resolved.ToDictionary(item => item.Id, item => item.Scope);
        Guid[] ids = [.. applies.Keys.Union(assigned.Select(item => item.ProductionAttachmentId))];
        List<ProductionAttachment> attachments = await _db.ProductionAttachments.AsNoTracking()
            .Where(item => ids.Contains(item.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, AttachmentView> views = await ToViewsAsync(attachments, cancellationToken).ConfigureAwait(false);
        var items = new List<BatchAttachmentView>();
        foreach (AttachmentView view in views.Values)
        {
            BatchAttachmentAssignment? assignment = assigned.FirstOrDefault(item => item.ProductionAttachmentId == view.Id);
            AttachmentVersionView? version = assignment is null ? null : view.Versions.FirstOrDefault(item => item.Id == assignment.ProductionAttachmentVersionId);
            bool stillApplies = applies.TryGetValue(view.Id, out AttachmentScope scope);
            items.Add(new BatchAttachmentView(view, version, assignment?.CreatedAtUtc, assignment?.AssignedByUserId, assignment?.IsExplicit ?? false,
                stillApplies ? scope : view.Scope, stillApplies));
        }

        return new BatchAttachmentsView(batchId, batch.ProductName, batch.VariantLabel,
            [.. items.OrderBy(item => item.Attachment.StageId is null ? 0 : 1).ThenBy(item => item.Attachment.StageName)
                .ThenBy(item => item.Attachment.Kind).ThenBy(item => item.Attachment.Title, StringComparer.OrdinalIgnoreCase)]);
    }

    /// <inheritdoc />
    public async Task<Result> AssignAsync(Guid batchId, Guid attachmentId, Guid? versionId, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        BatchFacts? batch = await LoadBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The batch was not found.");
        }

        if (!BatchSourceOrderPolicy.IsInProgress(batch.Status))
        {
            return Result.Failure(ErrorCode.Validation, "Attachments can only be changed on an open batch.");
        }

        BatchAttachmentAssignment? current = await _db.BatchAttachmentAssignments
            .SingleOrDefaultAsync(item => item.ProductionBatchId == batchId && item.ProductionAttachmentId == attachmentId && item.ReplacedAtUtc == null, cancellationToken)
            .ConfigureAwait(false);
        if (current is null && batch.Resolved.All(item => item.Id != attachmentId))
        {
            return Result.Failure(ErrorCode.Validation, "This attachment does not apply to the batch's product, variant or workflow.");
        }

        Guid? chosen = versionId ?? await _db.ProductionAttachmentVersions.AsNoTracking().Where(item => item.ProductionAttachmentId == attachmentId)
            .OrderByDescending(item => item.VersionNumber).Select(item => (Guid?)item.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (chosen is not Guid chosenId
            || !await _db.ProductionAttachmentVersions.AsNoTracking().AnyAsync(item => item.Id == chosenId && item.ProductionAttachmentId == attachmentId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure(ErrorCode.Validation, "Choose a version of this attachment.");
        }

        if (current?.ProductionAttachmentVersionId == chosenId)
        {
            return Result.Success();
        }

        if (current is not null)
        {
            current.ReplacedAtUtc = nowUtc;
            current.UpdatedAtUtc = nowUtc;
        }

        _db.BatchAttachmentAssignments.Add(NewAssignment(batchId, attachmentId, chosenId, actorId, nowUtc, isExplicit: true));
        return await SaveAssignmentsAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<int>> AssignCurrentAsync(Guid batchId, Guid actorId, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        BatchFacts? batch = await LoadBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        if (batch is null)
        {
            return Result.Failure<int>(ErrorCode.NotFound, "The batch was not found.");
        }

        if (!BatchSourceOrderPolicy.IsInProgress(batch.Status))
        {
            return Result.Failure<int>(ErrorCode.Validation, "Attachments can only be changed on an open batch.");
        }

        int added = await AddMissingAsync(_db, _ids, batchId, batch.Resolved, actorId, nowUtc, isExplicit: true, cancellationToken).ConfigureAwait(false);
        if (added == 0)
        {
            return Result.Success(0);
        }

        Result saved = await SaveAssignmentsAsync(cancellationToken).ConfigureAwait(false);
        return saved.IsFailure ? Result.Failure<int>(saved.Error) : Result.Success(added);
    }

    /// <summary>
    /// Adds, without saving, the newest version of every current attachment that applies to a new batch. Batch creation
    /// calls this in its own save, so a batch and its assigned versions are stored together.
    /// </summary>
    /// <param name="db">The context the batch is being added to.</param>
    /// <param name="ids">Creates identifiers.</param>
    /// <param name="batchId">The new batch.</param>
    /// <param name="variantId">Its variant.</param>
    /// <param name="workflowId">Its workflow.</param>
    /// <param name="createdBy">Who created the batch, when known.</param>
    /// <param name="nowUtc">When.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number assigned.</returns>
    public static async Task<int> AddForNewBatchAsync(
        PenguinPlankDbContext db, IIdentifierGenerator ids, Guid batchId, Guid variantId, Guid workflowId, Guid? createdBy, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(ids);
        Guid? productId = await db.ProductVariants.AsNoTracking().Where(variant => variant.Id == variantId)
            .Select(variant => (Guid?)variant.ProductId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (productId is not Guid product)
        {
            return 0;
        }

        IReadOnlyList<ResolvedAttachment> resolved = await ResolveAsync(db, product, variantId, workflowId, cancellationToken).ConfigureAwait(false);
        return await AddMissingAsync(db, ids, batchId, resolved, createdBy, nowUtc, isExplicit: false, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> AddMissingAsync(
        PenguinPlankDbContext db, IIdentifierGenerator ids, Guid batchId, IReadOnlyList<ResolvedAttachment> resolved, Guid? actorId, DateTimeOffset nowUtc, bool isExplicit, CancellationToken cancellationToken)
    {
        Guid[] attachmentIds = [.. resolved.Select(item => item.Id)];
        if (attachmentIds.Length == 0)
        {
            return 0;
        }

        HashSet<Guid> already = [.. await db.BatchAttachmentAssignments.AsNoTracking()
            .Where(item => item.ProductionBatchId == batchId && item.ReplacedAtUtc == null)
            .Select(item => item.ProductionAttachmentId).ToListAsync(cancellationToken).ConfigureAwait(false)];
        var newest = await db.ProductionAttachmentVersions.AsNoTracking()
            .Where(item => attachmentIds.Contains(item.ProductionAttachmentId))
            .GroupBy(item => item.ProductionAttachmentId)
            .Select(group => new { AttachmentId = group.Key, VersionId = group.OrderByDescending(item => item.VersionNumber).Select(item => item.Id).First() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        int added = 0;
        foreach (var item in newest.Where(item => !already.Contains(item.AttachmentId)))
        {
            db.BatchAttachmentAssignments.Add(NewAssignment(batchId, item.AttachmentId, item.VersionId, actorId, nowUtc, isExplicit, ids));
            added++;
        }

        return added;
    }

    private static async Task<IReadOnlyList<ResolvedAttachment>> ResolveAsync(PenguinPlankDbContext db, Guid productId, Guid variantId, Guid workflowId, CancellationToken cancellationToken)
    {
        // A removed (retired) stage is not part of new batches, so its files are not given to them.
        Guid[] stageIds = [.. await db.WorkflowStages.AsNoTracking()
            .Where(stage => stage.ProductionWorkflowId == workflowId && stage.SequenceOrder != WorkflowStage.RetiredSequenceOrder)
            .Select(stage => stage.Id).ToListAsync(cancellationToken).ConfigureAwait(false)];
        List<AttachmentCandidate> candidates = await db.ProductionAttachments.AsNoTracking()
            .Where(item => item.ProductId == productId || (item.ProductId == null && item.ProductionWorkflowId == workflowId))
            .Select(item => new AttachmentCandidate(item.Id, item.Kind, item.Title, item.ProductId, item.VariantId, item.WorkflowStageId, item.ArchivedAtUtc != null))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return AttachmentResolver.Resolve(productId, variantId, stageIds, candidates);
    }

    private static BatchAttachmentAssignment NewAssignment(Guid batchId, Guid attachmentId, Guid versionId, Guid? actorId, DateTimeOffset nowUtc, bool isExplicit, IIdentifierGenerator ids) => new()
    {
        Id = ids.NewId(),
        ProductionBatchId = batchId,
        ProductionAttachmentId = attachmentId,
        ProductionAttachmentVersionId = versionId,
        AssignedByUserId = actorId,
        IsExplicit = isExplicit,
        CreatedAtUtc = nowUtc,
        UpdatedAtUtc = nowUtc,
    };

    private BatchAttachmentAssignment NewAssignment(Guid batchId, Guid attachmentId, Guid versionId, Guid actorId, DateTimeOffset nowUtc, bool isExplicit) =>
        NewAssignment(batchId, attachmentId, versionId, actorId, nowUtc, isExplicit, _ids);

    private static bool CanViewInline(ProductionAttachmentVersion version) =>
        version.ContentType is "application/pdf" or "image/png" or "image/jpeg" || version.ContentType.StartsWith("text/plain", StringComparison.Ordinal);

    private async Task<Result> SaveCheckedAsync(ProductionAttachment attachment, byte[] expectedRowVersion, CancellationToken cancellationToken)
    {
        try
        {
            return await _concurrency.ExecuteAsync(attachment, expectedRowVersion, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            _db.ChangeTracker.Clear();
            return Result.Failure(ErrorCode.StaleVersion, "The attachment changed while you were editing it. Reload and try again.");
        }
    }

    private async Task<Result> SaveAssignmentsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            _db.ChangeTracker.Clear();
            return Result.Failure(ErrorCode.StaleVersion, "The batch's attachments changed at the same time. Reload and try again.");
        }
    }

    private async Task<BatchFacts?> LoadBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var batch = await (
            from item in _db.ProductionBatches.AsNoTracking()
            join variant in _db.ProductVariants.AsNoTracking() on item.VariantId equals variant.Id
            join product in _db.Products.AsNoTracking() on variant.ProductId equals product.Id
            where item.Id == batchId
            select new { item.ProductionWorkflowId, item.VariantId, item.Status, variant.ProductId, ProductName = product.Name, variant.Sku, VariantName = variant.Name })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (batch is null)
        {
            return null;
        }

        IReadOnlyList<ResolvedAttachment> resolved = await ResolveAsync(_db, batch.ProductId, batch.VariantId, batch.ProductionWorkflowId, cancellationToken).ConfigureAwait(false);
        return new BatchFacts(batch.Status, batch.ProductName, VariantLabel(batch.Sku, batch.VariantName), resolved);
    }

    private static string VariantLabel(string sku, string? name) => string.IsNullOrWhiteSpace(name) ? sku : $"{sku} ({name})";

    private async Task<Dictionary<Guid, AttachmentView>> ToViewsAsync(List<ProductionAttachment> attachments, CancellationToken cancellationToken)
    {
        Guid[] ids = [.. attachments.Select(item => item.Id)];
        // Each list below is filtered to attachments with that reference in the same expression.
        Guid[] productIds = [.. attachments.Where(item => item.ProductId != null).Select(item => item.ProductId!.Value).Distinct()];
        Guid[] variantIds = [.. attachments.Where(item => item.VariantId != null).Select(item => item.VariantId!.Value).Distinct()];
        Guid[] stageIds = [.. attachments.Where(item => item.WorkflowStageId != null).Select(item => item.WorkflowStageId!.Value).Distinct()];
        List<ProductionAttachmentVersion> versions = ids.Length == 0 ? [] : await _db.ProductionAttachmentVersions.AsNoTracking()
            .Where(item => ids.Contains(item.ProductionAttachmentId)).ToListAsync(cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, string> products = productIds.Length == 0 ? [] : await _db.Products.AsNoTracking()
            .Where(item => productIds.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.Name, cancellationToken).ConfigureAwait(false);
        Dictionary<Guid, string> variants = variantIds.Length == 0 ? [] : (await _db.ProductVariants.AsNoTracking()
            .Where(item => variantIds.Contains(item.Id)).Select(item => new { item.Id, item.Sku, item.Name }).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(item => item.Id, item => VariantLabel(item.Sku, item.Name));
        var stages = stageIds.Length == 0 ? [] : await (
            from stage in _db.WorkflowStages.AsNoTracking()
            join workflow in _db.ProductionWorkflows.AsNoTracking() on stage.ProductionWorkflowId equals workflow.Id
            where stageIds.Contains(stage.Id)
            select new { stage.Id, StageName = stage.Name, WorkflowId = workflow.Id, WorkflowName = workflow.Name })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return attachments.ToDictionary(item => item.Id, item =>
        {
            var stage = stages.FirstOrDefault(row => row.Id == item.WorkflowStageId);
            return new AttachmentView(
                item.Id,
                item.Kind,
                AttachmentResolver.ScopeOf(new AttachmentCandidate(item.Id, item.Kind, item.Title, item.ProductId, item.VariantId, item.WorkflowStageId, false)),
                item.Title,
                item.ProductId,
                item.ProductId is Guid product ? products.GetValueOrDefault(product) : null,
                item.VariantId,
                item.VariantId is Guid variant ? variants.GetValueOrDefault(variant) : null,
                stage?.WorkflowId ?? item.ProductionWorkflowId,
                stage?.WorkflowName,
                item.WorkflowStageId,
                stage?.StageName,
                item.ArchivedAtUtc is not null,
                ETag.Encode(item.RowVersion),
                [.. versions.Where(version => version.ProductionAttachmentId == item.Id).OrderByDescending(version => version.VersionNumber)
                    .Select(version => new AttachmentVersionView(version.Id, version.VersionNumber, version.FileName, version.ContentType,
                        version.SizeBytes, version.CreatedAtUtc, CanViewInline(version)))]);
        });
    }

    private sealed record BatchFacts(string? Status, string ProductName, string VariantLabel, IReadOnlyList<ResolvedAttachment> Resolved);
}
