using System.Globalization;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Applies a stored import preview to the catalog in one database transaction: it claims the preview, recomputes
/// the plan from the stored content, rejects a stale preview, then creates and updates the selected rows through the
/// existing catalog write path, with their mappings and external references, audit entries, and the import run
/// (catalog-csv-import requirements 8, 9, 10, 11, 12, and 21).
/// </summary>
/// <remarks>
/// <para>
/// The apply runs under the <c>ApplyCatalogImport</c> idempotency operation. A repeated key with the same payload
/// replays the original run, or the original failure code; a failed apply stores a <c>rejected</c> result, so the
/// next attempt needs a new key (requirement 9.7). A preview that already has a run under another key returns
/// <see cref="ErrorCode.ImportAlreadyApplied"/> with the original run identifier in the message.
/// </para>
/// <para>
/// Creates go through <see cref="ICatalogWriter"/> so every manual-entry rule applies. Updates read the current
/// record and resend every current value, replacing only the changed channel-owned fields; the variant name is sent
/// as <see langword="null"/> (unchanged), and no tracking mode, publication state, or internal-only field is sent
/// differently from its current value. When the transaction fails, the failure audit is written through
/// <see cref="IImportFailureAuditor"/> after the rollback.
/// </para>
/// <para>
/// A failure carries a single <see cref="BusinessError"/>, so the failing rows are listed in its message (at most
/// <see cref="MaxRowsInMessage"/>).
/// </para>
/// </remarks>
public sealed class ApplyImportPreviewUseCase
{
    /// <summary>The idempotency operation name of an apply.</summary>
    public const string OperationName = "ApplyCatalogImport";

    /// <summary>The most failing or stale rows listed in a failure message.</summary>
    public const int MaxRowsInMessage = 20;

    private const string RejectedPrefix = "rejected:";
    private const string ProductOwnerType = "Product";
    private const string VariantOwnerType = "ProductVariant";
    private const string NameField = "Name";
    private const string CategoryField = "Category";
    private const string PublicDescriptionField = "PublicDescription";
    private const string RetailPriceField = "RetailPrice";
    private const string BarcodeField = "Barcode";

    private readonly ITransactionRunner _transactionRunner;
    private readonly IImportPreviewStore _previewStore;
    private readonly IImportCatalogFactsReader _factsReader;
    private readonly ICatalogWriter _catalogWriter;
    private readonly ICatalogReader _catalogReader;
    private readonly IEntityMappingStore _mappingStore;
    private readonly IExternalReferenceStore _referenceStore;
    private readonly IImportRunStore _runStore;
    private readonly IAuditSink _auditSink;
    private readonly IImportFailureAuditor _failureAuditor;
    private readonly IUniquenessViolationClassifier _uniquenessClassifier;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="transactionRunner">Owns the apply transaction.</param>
    /// <param name="previewStore">Claims, reads, and marks the preview.</param>
    /// <param name="factsReader">Loads the current catalog facts for the recomputed plan.</param>
    /// <param name="catalogWriter">Creates and updates products and variants.</param>
    /// <param name="catalogReader">Reads the current records an update resends.</param>
    /// <param name="mappingStore">Creates entity mappings.</param>
    /// <param name="referenceStore">Creates external references.</param>
    /// <param name="runStore">Stores and finds import runs.</param>
    /// <param name="auditSink">Records the run and per-record audit entries inside the transaction.</param>
    /// <param name="failureAuditor">Records the failure audit after a rollback.</param>
    /// <param name="uniquenessClassifier">Recognizes a database uniqueness violation raised by a row's write.</param>
    /// <param name="idempotencyPipeline">Runs the apply under the idempotency key.</param>
    /// <param name="identifierGenerator">Generates the run identifier.</param>
    /// <param name="timeProvider">The clock supplying the apply instant.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public ApplyImportPreviewUseCase(
        ITransactionRunner transactionRunner,
        IImportPreviewStore previewStore,
        IImportCatalogFactsReader factsReader,
        ICatalogWriter catalogWriter,
        ICatalogReader catalogReader,
        IEntityMappingStore mappingStore,
        IExternalReferenceStore referenceStore,
        IImportRunStore runStore,
        IAuditSink auditSink,
        IImportFailureAuditor failureAuditor,
        IUniquenessViolationClassifier uniquenessClassifier,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(transactionRunner);
        ArgumentNullException.ThrowIfNull(previewStore);
        ArgumentNullException.ThrowIfNull(factsReader);
        ArgumentNullException.ThrowIfNull(catalogWriter);
        ArgumentNullException.ThrowIfNull(catalogReader);
        ArgumentNullException.ThrowIfNull(mappingStore);
        ArgumentNullException.ThrowIfNull(referenceStore);
        ArgumentNullException.ThrowIfNull(runStore);
        ArgumentNullException.ThrowIfNull(auditSink);
        ArgumentNullException.ThrowIfNull(failureAuditor);
        ArgumentNullException.ThrowIfNull(uniquenessClassifier);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _transactionRunner = transactionRunner;
        _previewStore = previewStore;
        _factsReader = factsReader;
        _catalogWriter = catalogWriter;
        _catalogReader = catalogReader;
        _mappingStore = mappingStore;
        _referenceStore = referenceStore;
        _runStore = runStore;
        _auditSink = auditSink;
        _failureAuditor = failureAuditor;
        _uniquenessClassifier = uniquenessClassifier;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
    }

    /// <summary>Applies the preview, or replays the original outcome when the idempotency key is repeated.</summary>
    /// <param name="request">The apply inputs.</param>
    /// <param name="actor">The authenticated Owner applying the preview.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The import run, or a failure: <see cref="ErrorCode.Forbidden"/>, <see cref="ErrorCode.Validation"/> (key,
    /// counts, unconfirmed types, nothing selected), <see cref="ErrorCode.ImportPreviewNotFound"/>,
    /// <see cref="ErrorCode.ImportStalePreview"/>, <see cref="ErrorCode.ImportApplyRejected"/>,
    /// <see cref="ErrorCode.ImportAlreadyApplied"/>, or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<ImportRunRecord>> ExecuteAsync(
        ApplyImportPreviewRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        if (actor.Role != Role.Owner)
        {
            return Result.Failure<ImportRunRecord>(ErrorCode.Forbidden, "Only an Owner can apply a catalog import.");
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<ImportRunRecord>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        IdempotencyPipelineResult<Result<ImportRunRecord>> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                new IdempotencyKey(request.IdempotencyKey),
                Caller.FromActor(actor),
                new Operation(OperationName),
                PayloadHasher.Compute(BuildPayload(request)),
                async token => await RunCommandAsync(request, actor, token).ConfigureAwait(false),
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<ImportRunRecord>(conflict);
        }

        return outcome.WasExecuted
            ? outcome.Value
            : await ReplayAsync(outcome.StoredResult, request.IdempotencyKey, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds the canonical text the idempotency payload hash is computed from.</summary>
    /// <param name="request">The apply inputs.</param>
    /// <returns>The canonical payload text.</returns>
    public static string BuildPayload(ApplyImportPreviewRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.Join(
            '\n',
            request.PreviewId.ToString("D", CultureInfo.InvariantCulture),
            request.ExpectedCreateRows.ToString(CultureInfo.InvariantCulture),
            request.ExpectedUpdateRows.ToString(CultureInfo.InvariantCulture));
    }

    private async Task<CommandExecution<Result<ImportRunRecord>>> RunCommandAsync(
        ApplyImportPreviewRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        Result<ImportRunRecord> result = await ApplyAsync(request, actor, cancellationToken).ConfigureAwait(false);
        ResultRef reference = result.IsSuccess
            ? new ResultRef(result.Value.RunId.ToString("D", CultureInfo.InvariantCulture))
            : new ResultRef(RejectedPrefix + result.Error.Code.ToString());
        return new CommandExecution<Result<ImportRunRecord>>(result, reference);
    }

    private async Task<Result<ImportRunRecord>> ApplyAsync(
        ApplyImportPreviewRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        StoredImportPreview? preview = await _previewStore.GetAsync(request.PreviewId, cancellationToken).ConfigureAwait(false);
        if (preview is null)
        {
            return NotFound();
        }

        if (preview.Status == ImportPreviewStatus.Applied)
        {
            return await AlreadyAppliedAsync(preview.PreviewId, cancellationToken).ConfigureAwait(false);
        }

        if (IsUnusable(preview))
        {
            return NotFound();
        }

        ImportPlan? plan = await _previewStore.GetPlanAsync(preview.PreviewId, cancellationToken).ConfigureAwait(false);
        if (plan is null)
        {
            return NotFound();
        }

        Result precondition = CheckPreconditions(plan, preview, request);
        if (precondition.IsFailure)
        {
            return Result.Failure<ImportRunRecord>(precondition.Error);
        }

        Result<ImportRunRecord> applied;
        try
        {
            applied = await _transactionRunner
                .RunAsync(
                    token => ApplyInTransactionAsync(request, preview, actor, token),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await _failureAuditor
                .RecordFailedApplyAsync(preview.PreviewId, preview.FileSha256, ErrorCode.ImportApplyRejected, actor, cancellationToken)
                .ConfigureAwait(false);
            throw;
        }

        if (applied.IsFailure)
        {
            await _failureAuditor
                .RecordFailedApplyAsync(preview.PreviewId, preview.FileSha256, applied.Error.Code, actor, cancellationToken)
                .ConfigureAwait(false);
        }

        return applied;
    }

    private async Task<Result<ImportRunRecord>> ApplyInTransactionAsync(
        ApplyImportPreviewRequest request,
        StoredImportPreview staleHeader,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        bool claimed = await _previewStore
            .TryClaimForApplyAsync(staleHeader.PreviewId, now, cancellationToken)
            .ConfigureAwait(false);
        if (!claimed)
        {
            return await AlreadyAppliedAsync(staleHeader.PreviewId, cancellationToken).ConfigureAwait(false);
        }

        // Read the header, plan, and content again after the claim: decisions can no longer change.
        StoredImportPreview? preview = await _previewStore.GetAsync(staleHeader.PreviewId, cancellationToken).ConfigureAwait(false);
        ImportPlan? previewed = await _previewStore.GetPlanAsync(staleHeader.PreviewId, cancellationToken).ConfigureAwait(false);
        ImportContent? content = await _previewStore.GetContentAsync(staleHeader.PreviewId, cancellationToken).ConfigureAwait(false);
        if (preview is null || previewed is null || content is null)
        {
            return NotFound();
        }

        Result precondition = CheckPreconditions(previewed, preview, request);
        if (precondition.IsFailure)
        {
            return Result.Failure<ImportRunRecord>(precondition.Error);
        }

        ImportCatalogFacts facts = await _factsReader
            .LoadAsync(preview.Platform, preview.Account, cancellationToken)
            .ConfigureAwait(false);
        var options = new ImportOptions(preview.Platform, preview.Account, preview.UnitOfMeasure);
        CsvParseResult parsed = content.ToParseResult();
        ImportCandidates candidates = ImportCandidateMapper.Map(
            ShopifyRecordReader.Read(parsed), parsed, options, preview.Decisions.IncludeArchived);
        ImportPlan recomputed = ImportPlanner.Plan(
            candidates, facts, options, preview.Decisions, FindEarlierApplyMessage(previewed));

        IReadOnlySet<int> selected = ImportSelection.Resolve(previewed, preview.Decisions);
        IReadOnlyList<StaleRow> stale = ImportPlanVerifier.FindStaleRows(previewed, recomputed, selected);
        if (stale.Count > 0)
        {
            return Result.Failure<ImportRunRecord>(new BusinessError(
                ErrorCode.ImportStalePreview,
                "The catalog changed since the preview was created. Rows that differ: "
                + DescribeRows(stale.Select(row => Describe(row.RecordNumber, row.LineNumber, row.Handle, row.Sku)), stale.Count)
                + ".",
                [.. stale.Select(row => new BusinessErrorRow(
                    row.RecordNumber,
                    row.LineNumber,
                    row.Handle,
                    row.Sku,
                    row.RecomputedOutcome is null ? "ROW_REMOVED" : "ROW_CHANGED"))],
                stale.Count));
        }

        var context = new ApplyContext(
            preview, preview.Decisions, facts, recomputed, selected, candidates, _identifierGenerator.NewId(), actor, now);
        var tally = new ApplyTally();

        foreach (IGrouping<string, ImportPlanRow> group in recomputed.Rows
            .Where(row => row.ProductKey.Length > 0 && row.Outcome is ImportRowOutcome.Create or ImportRowOutcome.Update or ImportRowOutcome.Unchanged)
            .OrderBy(row => row.RecordNumber)
            .GroupBy(row => row.ProductKey, StringComparer.Ordinal))
        {
            Result groupResult = await ApplyGroupAsync(context, tally, group.ToList(), cancellationToken).ConfigureAwait(false);
            if (groupResult.IsFailure)
            {
                return Result.Failure<ImportRunRecord>(groupResult.Error);
            }
        }

        return await CompleteAsync(request, context, tally, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<ImportRunRecord>> CompleteAsync(
        ApplyImportPreviewRequest request,
        ApplyContext context,
        ApplyTally tally,
        CancellationToken cancellationToken)
    {
        StoredImportPreview preview = context.Preview;
        int notSelected = context.Plan.Rows.Count(row =>
            row.Outcome is ImportRowOutcome.Create or ImportRowOutcome.Update && !context.Selected.Contains(row.RecordNumber));
        var run = new NewImportRun(
            context.RunId,
            preview.PreviewId,
            preview.ConnectionId,
            context.Actor.UserId,
            preview.CreatedByUserId,
            preview.FileName,
            preview.FileSha256,
            request.IdempotencyKey,
            tally.ProductsCreated,
            tally.VariantsCreated,
            tally.ProductsUpdated,
            tally.VariantsUpdated,
            context.Plan.OutcomeCounts.GetValueOrDefault(ImportRowOutcome.Unchanged),
            notSelected,
            tally.MappingsCreated,
            tally.ExternalRefsCreated,
            context.Now);

        await _runStore.AddAsync(run, cancellationToken).ConfigureAwait(false);
        await RecordRunAuditAsync(run, preview, context, cancellationToken).ConfigureAwait(false);
        await _previewStore.MarkAppliedAsync(preview.PreviewId, run.RunId, cancellationToken).ConfigureAwait(false);

        return Result.Success(new ImportRunRecord(
            run.RunId,
            run.PreviewId,
            run.ConnectionId,
            run.AppliedByUserId,
            run.PreviewCreatedByUserId,
            run.FileName,
            run.FileSha256,
            run.IdempotencyKey,
            run.ProductsCreated,
            run.VariantsCreated,
            run.ProductsUpdated,
            run.VariantsUpdated,
            run.RowsUnchanged,
            run.RowsNotSelected,
            run.MappingsCreated,
            run.ExternalRefsCreated,
            run.AppliedAtUtc));
    }

    private async Task RecordRunAuditAsync(
        NewImportRun run,
        StoredImportPreview preview,
        ApplyContext context,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> details = new(StringComparer.Ordinal)
        {
            [AuditPermittedDetailKeys.ImportRunId] = FormatId(run.RunId),
            [AuditPermittedDetailKeys.FileName] = preview.FileName,
            [AuditPermittedDetailKeys.FileSha256] = preview.FileSha256,
            [AuditPermittedDetailKeys.ConnectionId] = FormatId(preview.ConnectionId),
            [AuditPermittedDetailKeys.Counts] = FormatCounts(context.Plan),
        };
        if (preview.CreatedByUserId != context.Actor.UserId)
        {
            details[AuditPermittedDetailKeys.PreviewCreatedBy] = FormatId(preview.CreatedByUserId);
        }

        await RecordAsync(new AuditChange("ImportRun", run.RunId, AuditOperation.Created, permittedDetails: details), context, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Result> ApplyGroupAsync(
        ApplyContext context,
        ApplyTally tally,
        IReadOnlyList<ImportPlanRow> rows,
        CancellationToken cancellationToken)
    {
        var group = new GroupState();
        foreach (ImportPlanRow row in rows)
        {
            RowAction action = ActionFor(row, context);
            if (action == RowAction.None)
            {
                continue;
            }

            Result result;
            try
            {
                result = await ApplyRowAsync(context, tally, group, row, action, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (_uniquenessClassifier.IsUniquenessViolation(exception))
            {
                // A concurrent change created a duplicate SKU, barcode, or external key after the snapshot checks
                // (requirement 8.6). The transaction runner rolls back and clears the pending changes.
                result = Reject(row, "A duplicate SKU, barcode, or external key was stored by a concurrent change.");
            }

            if (result.IsFailure)
            {
                return result;
            }
        }

        return Result.Success();
    }

    private static RowAction ActionFor(ImportPlanRow row, ApplyContext context)
    {
        bool isSelected = context.Selected.Contains(row.RecordNumber);
        return row.Outcome switch
        {
            ImportRowOutcome.Create when isSelected => RowAction.Create,
            ImportRowOutcome.Update when isSelected => RowAction.Update,
            ImportRowOutcome.Update or ImportRowOutcome.Unchanged when row.Suggestion is not null
                && context.Decisions.AcceptedSuggestions.Contains(row.RecordNumber) => RowAction.MapOnly,
            _ => RowAction.None,
        };
    }

    private async Task<Result> ApplyRowAsync(
        ApplyContext context,
        ApplyTally tally,
        GroupState group,
        ImportPlanRow row,
        RowAction action,
        CancellationToken cancellationToken)
    {
        if (!context.ProductsByKey.TryGetValue(row.ProductKey, out ProductCandidate? product)
            || !context.VariantsByRecord.TryGetValue(row.RecordNumber, out VariantCandidate? variant))
        {
            return Reject(row, "The row is no longer part of the import.");
        }

        Result productResult = await EnsureProductAsync(context, tally, group, row, product, action, cancellationToken)
            .ConfigureAwait(false);
        if (productResult.IsFailure)
        {
            return productResult;
        }

        Guid productId = group.ProductId!.Value;
        Result variantResult = action switch
        {
            RowAction.Create => await CreateVariantAsync(context, tally, row, variant, productId, cancellationToken).ConfigureAwait(false),
            RowAction.Update => await UpdateVariantAsync(context, tally, row, variant, cancellationToken).ConfigureAwait(false),
            _ => Result.Success(),
        };
        if (variantResult.IsFailure)
        {
            return variantResult;
        }

        Guid? variantId = action == RowAction.Create
            ? context.CreatedVariantIds.GetValueOrDefault(row.RecordNumber)
            : row.MatchedVariantId;
        return variantId is Guid id
            ? await EnsureIdentityAsync(context, tally, row, VariantOwnerType, variant.ExternalKey, id, cancellationToken).ConfigureAwait(false)
            : Result.Success();
    }

    private async Task<Result> EnsureProductAsync(
        ApplyContext context,
        ApplyTally tally,
        GroupState group,
        ImportPlanRow row,
        ProductCandidate product,
        RowAction action,
        CancellationToken cancellationToken)
    {
        if (group.ProductId is null)
        {
            if (row.ProductDisposition.Kind == ProductDispositionKind.CreateNew)
            {
                Result created = await CreateProductAsync(context, tally, group, row, product, cancellationToken).ConfigureAwait(false);
                if (created.IsFailure)
                {
                    return created;
                }
            }
            else
            {
                group.ProductId = row.ProductDisposition.ProductId ?? row.MatchedProductId;
            }

            if (group.ProductId is null)
            {
                return Reject(row, "The parent product could not be determined.");
            }
        }

        if (action == RowAction.Update && row.ProductDiffs.Count > 0)
        {
            Result updated = await UpdateProductAsync(context, tally, row, product, group.ProductId.Value, cancellationToken).ConfigureAwait(false);
            if (updated.IsFailure)
            {
                return updated;
            }
        }

        if (group.IdentityEnsured)
        {
            return Result.Success();
        }

        group.IdentityEnsured = true;
        return await EnsureIdentityAsync(context, tally, row, ProductOwnerType, product.ExternalKey, group.ProductId.Value, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Result> CreateProductAsync(
        ApplyContext context,
        ApplyTally tally,
        GroupState group,
        ImportPlanRow row,
        ProductCandidate product,
        CancellationToken cancellationToken)
    {
        Result<Guid> created = await _catalogWriter
            .CreateProductAsync(
                new CreateProductRequest
                {
                    Name = product.Title ?? string.Empty,
                    Category = product.ShopifyType,
                    PublicDescription = product.Description,
                    InternalNotes = null,
                },
                context.Actor,
                cancellationToken)
            .ConfigureAwait(false);
        if (created.IsFailure)
        {
            return Reject(row, created.Error);
        }

        group.ProductId = created.Value;
        tally.ProductsCreated++;
        await RecordRecordAuditAsync("Product", created.Value, AuditOperation.ImportCreated, [], row, includeSku: false, context, cancellationToken)
            .ConfigureAwait(false);
        return Result.Success();
    }

    private async Task<Result> UpdateProductAsync(
        ApplyContext context,
        ApplyTally tally,
        ImportPlanRow row,
        ProductCandidate product,
        Guid productId,
        CancellationToken cancellationToken)
    {
        ProductView? current = await _catalogReader.GetProductAsync(productId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Reject(row, "The matched product no longer exists.");
        }

        Result updated = await _catalogWriter
            .UpdateProductAsync(
                new UpdateProductRequest
                {
                    ProductId = productId,
                    ExpectedVersion = current.ETagToken,
                    Name = HasDiff(row.ProductDiffs, NameField) ? product.Title ?? current.Name : current.Name,
                    Category = HasDiff(row.ProductDiffs, CategoryField) ? product.ShopifyType : current.Category,
                    PublicDescription = HasDiff(row.ProductDiffs, PublicDescriptionField) ? product.Description : current.PublicDescription,
                    InternalNotes = current.InternalNotes,
                },
                context.Actor,
                cancellationToken)
            .ConfigureAwait(false);
        if (updated.IsFailure)
        {
            return Reject(row, updated.Error);
        }

        tally.ProductsUpdated++;
        await RecordRecordAuditAsync(
                "Product",
                productId,
                AuditOperation.ImportUpdated,
                row.ProductDiffs.Select(diff => diff.Field),
                row,
                includeSku: false,
                context,
                cancellationToken)
            .ConfigureAwait(false);
        return Result.Success();
    }

    private async Task<Result> CreateVariantAsync(
        ApplyContext context,
        ApplyTally tally,
        ImportPlanRow row,
        VariantCandidate variant,
        Guid productId,
        CancellationToken cancellationToken)
    {
        if (!context.Decisions.TypeTracking.TryGetValue(TypeTrackingSuggestion.TypeKey(row.ShopifyType), out TrackingMode trackingMode))
        {
            return Reject(row, "The tracking mode of the Shopify type is not confirmed.");
        }

        Result<Guid> created = await _catalogWriter
            .CreateVariantAsync(
                new CreateVariantRequest
                {
                    ProductId = productId,
                    Sku = variant.Sku,
                    Name = variant.VariantName,
                    TrackingMode = trackingMode,
                    UnitOfMeasure = context.Preview.UnitOfMeasure,
                    Barcode = variant.Barcode,
                    RetailPrice = variant.RetailPrice,
                },
                context.Actor,
                cancellationToken)
            .ConfigureAwait(false);
        if (created.IsFailure)
        {
            return Reject(row, created.Error);
        }

        context.CreatedVariantIds[row.RecordNumber] = created.Value;
        tally.VariantsCreated++;
        await RecordRecordAuditAsync("ProductVariant", created.Value, AuditOperation.ImportCreated, [], row, includeSku: true, context, cancellationToken)
            .ConfigureAwait(false);
        return Result.Success();
    }

    private async Task<Result> UpdateVariantAsync(
        ApplyContext context,
        ApplyTally tally,
        ImportPlanRow row,
        VariantCandidate variant,
        CancellationToken cancellationToken)
    {
        if (row.VariantDiffs.Count == 0 || row.MatchedVariantId is not Guid variantId)
        {
            return Result.Success();
        }

        ProductVariantView? current = await _catalogReader.GetVariantAsync(variantId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Reject(row, "The matched variant no longer exists.");
        }

        Result updated = await _catalogWriter
            .UpdateVariantAsync(
                new UpdateVariantRequest
                {
                    VariantId = variantId,
                    ExpectedVersion = current.ETagToken,
                    Name = null,
                    Barcode = HasDiff(row.VariantDiffs, BarcodeField) ? variant.Barcode : current.Barcode,
                    UnitOfMeasure = current.UnitOfMeasure,
                    Dimensions = current.Dimensions,
                    Finish = current.Finish,
                    RetailPrice = HasDiff(row.VariantDiffs, RetailPriceField) ? variant.RetailPrice : current.RetailPrice,
                    WholesalePrice = current.WholesalePrice,
                    CasePack = current.CasePack,
                    CareProfileId = current.CareProfileId,
                },
                context.Actor,
                cancellationToken)
            .ConfigureAwait(false);
        if (updated.IsFailure)
        {
            return Reject(row, updated.Error);
        }

        tally.VariantsUpdated++;
        await RecordRecordAuditAsync(
                "ProductVariant",
                variantId,
                AuditOperation.ImportUpdated,
                row.VariantDiffs.Select(diff => diff.Field),
                row,
                includeSku: true,
                context,
                cancellationToken)
            .ConfigureAwait(false);
        return Result.Success();
    }

    // Creates the mapping when none exists, and the external reference when the mapping is new or the record has no
    // reference at all. An existing reference is never changed (requirement 21.7).
    private async Task<Result> EnsureIdentityAsync(
        ApplyContext context,
        ApplyTally tally,
        ImportPlanRow row,
        string ownerType,
        string key,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        ImportCatalogFacts facts = context.Facts;
        bool hasMapping = facts.Mappings.Any(mapping =>
            mapping.OwnerType == ownerType && string.Equals(mapping.ExternalId, key, StringComparison.Ordinal));
        bool mappingCreated = false;
        if (!hasMapping)
        {
            Result<EntityMappingRecord> mapped = await _mappingStore
                .MapAsync(
                    new EntityMappingRequest(context.Preview.ConnectionId, context.Preview.Platform, context.Preview.Account, key, ownerType, ownerId),
                    cancellationToken)
                .ConfigureAwait(false);
            if (mapped.IsFailure)
            {
                return Reject(row, mapped.Error);
            }

            tally.MappingsCreated++;
            mappingCreated = true;
        }

        bool keyHasReference = facts.ExternalRefs.Any(reference =>
            reference.OwnerType == ownerType && string.Equals(reference.ExternalId, key, StringComparison.Ordinal));
        bool ownerHasReference = facts.ExternalRefs.Any(reference => reference.OwnerType == ownerType && reference.OwnerId == ownerId);
        if (keyHasReference || (!mappingCreated && ownerHasReference))
        {
            return Result.Success();
        }

        if (ownerType == ProductOwnerType)
        {
            await _referenceStore.AddProductRefAsync(ownerId, context.Preview.Platform, key, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _referenceStore.AddVariantRefAsync(ownerId, context.Preview.Platform, key, cancellationToken).ConfigureAwait(false);
        }

        tally.ExternalRefsCreated++;
        return Result.Success();
    }

    private async Task RecordRecordAuditAsync(
        string entityType,
        Guid entityId,
        AuditOperation operation,
        IEnumerable<string> changedFields,
        ImportPlanRow row,
        bool includeSku,
        ApplyContext context,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> details = new(StringComparer.Ordinal)
        {
            [AuditPermittedDetailKeys.ImportRunId] = FormatId(context.RunId),
        };
        if (row.Handle is not null)
        {
            details[AuditPermittedDetailKeys.Handle] = row.Handle;
        }

        if (includeSku && row.Sku is not null)
        {
            details[AuditPermittedDetailKeys.Sku] = row.Sku;
        }

        await RecordAsync(new AuditChange(entityType, entityId, operation, changedFields, details), context, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task RecordAsync(AuditChange change, ApplyContext context, CancellationToken cancellationToken)
    {
        await _auditSink
            .RecordAsync(AuditEntryFactory.CreateEntry(change, context.Actor, context.Now), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<Result<ImportRunRecord>> ReplayAsync(
        ResultRef? stored,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (stored is ResultRef reference && reference.Value.StartsWith(RejectedPrefix, StringComparison.Ordinal))
        {
            ErrorCode code = Enum.TryParse(reference.Value[RejectedPrefix.Length..], out ErrorCode parsedCode) && parsedCode != ErrorCode.None
                ? parsedCode
                : ErrorCode.ImportApplyRejected;
            return Result.Failure<ImportRunRecord>(
                code,
                "The earlier apply with this idempotency key failed. Use a new key to try again.");
        }

        ImportRunRecord? run = stored is ResultRef runReference && Guid.TryParse(runReference.Value, out Guid runId)
            ? await _runStore.GetAsync(runId, cancellationToken).ConfigureAwait(false)
            : await _runStore.FindByIdempotencyKeyAsync(idempotencyKey, cancellationToken).ConfigureAwait(false);
        return run is null
            ? Result.Failure<ImportRunRecord>(
                ErrorCode.ImportApplyRejected,
                "The earlier apply with this idempotency key did not finish. Retry with a new key.")
            : Result.Success(run);
    }

    private async Task<Result<ImportRunRecord>> AlreadyAppliedAsync(Guid previewId, CancellationToken cancellationToken)
    {
        ImportRunRecord? run = await _runStore.FindByPreviewAsync(previewId, cancellationToken).ConfigureAwait(false);
        return Result.Failure<ImportRunRecord>(
            ErrorCode.ImportAlreadyApplied,
            run is null
                ? "The preview is already being applied."
                : "The preview was already applied by import run " + FormatId(run.RunId) + ".");
    }

    private static Result CheckPreconditions(ImportPlan plan, StoredImportPreview preview, ApplyImportPreviewRequest request)
    {
        return ImportApplyPreconditions.Check(
            plan,
            preview.Decisions,
            new ApplyExpectation(request.ExpectedCreateRows, request.ExpectedUpdateRows));
    }

    private bool IsUnusable(StoredImportPreview preview)
    {
        return preview.Status == ImportPreviewStatus.Expired
            || ImportPreviewLifetime.IsExpired(_timeProvider.GetUtcNow(), preview.ExpiresAtUtc);
    }

    private static Result<ImportRunRecord> NotFound()
    {
        return Result.Failure<ImportRunRecord>(ErrorCode.ImportPreviewNotFound, "The import preview was not found or has expired.");
    }

    private static Result Reject(ImportPlanRow row, BusinessError inner)
    {
        return Reject(row, $"{inner.Code}: {inner.Message}", inner.Code.ToString());
    }

    private static Result Reject(ImportPlanRow row, string reason, string rowCode = "APPLY_ROW_FAILED")
    {
        return Result.Failure(new BusinessError(
            ErrorCode.ImportApplyRejected,
            "The import was rolled back. Failing row: " + Describe(row.RecordNumber, row.LineNumber, row.Handle, row.Sku) + ". " + reason,
            [new BusinessErrorRow(row.RecordNumber, row.LineNumber, row.Handle, row.Sku, rowCode)],
            1));
    }

    private static ImportMessage? FindEarlierApplyMessage(ImportPlan plan)
    {
        return plan.Rows
            .SelectMany(row => row.Messages)
            .FirstOrDefault(message => message.Code == ImportMessageCodes.AlreadyAppliedFile);
    }

    private static bool HasDiff(IReadOnlyList<FieldDiff> diffs, string field)
    {
        return diffs.Any(diff => string.Equals(diff.Field, field, StringComparison.Ordinal));
    }

    private static string Describe(int recordNumber, int lineNumber, string? handle, string? sku)
    {
        return $"record {recordNumber.ToString(CultureInfo.InvariantCulture)} "
            + $"(line {lineNumber.ToString(CultureInfo.InvariantCulture)}, handle '{handle}', SKU '{sku}')";
    }

    private static string DescribeRows(IEnumerable<string> descriptions, int total)
    {
        List<string> listed = descriptions.Take(MaxRowsInMessage).ToList();
        string text = string.Join("; ", listed);
        return total > listed.Count
            ? $"{text}; and {(total - listed.Count).ToString(CultureInfo.InvariantCulture)} more"
            : text;
    }

    private static string FormatId(Guid id)
    {
        return id.ToString("D", CultureInfo.InvariantCulture);
    }

    private static string FormatCounts(ImportPlan plan)
    {
        return string.Join(
            ',',
            Enum.GetValues<ImportRowOutcome>().Select(outcome =>
                $"{outcome}={plan.OutcomeCounts.GetValueOrDefault(outcome).ToString(CultureInfo.InvariantCulture)}"));
    }

    private enum RowAction
    {
        None,
        Create,
        Update,
        MapOnly,
    }

    private sealed class ApplyTally
    {
        public int ProductsCreated { get; set; }

        public int VariantsCreated { get; set; }

        public int ProductsUpdated { get; set; }

        public int VariantsUpdated { get; set; }

        public int MappingsCreated { get; set; }

        public int ExternalRefsCreated { get; set; }
    }

    private sealed class GroupState
    {
        public Guid? ProductId { get; set; }

        public bool IdentityEnsured { get; set; }
    }

    private sealed record ApplyContext(
        StoredImportPreview Preview,
        ImportDecisions Decisions,
        ImportCatalogFacts Facts,
        ImportPlan Plan,
        IReadOnlySet<int> Selected,
        ImportCandidates Candidates,
        Guid RunId,
        ActorContext Actor,
        DateTimeOffset Now)
    {
        public Dictionary<string, ProductCandidate> ProductsByKey { get; } = IndexProducts(Candidates);

        public Dictionary<int, VariantCandidate> VariantsByRecord { get; } = IndexVariants(Candidates);

        public Dictionary<int, Guid> CreatedVariantIds { get; } = [];

        private static Dictionary<string, ProductCandidate> IndexProducts(ImportCandidates candidates)
        {
            var index = new Dictionary<string, ProductCandidate>(StringComparer.Ordinal);
            foreach (ProductCandidate product in candidates.Products)
            {
                index.TryAdd(product.ExternalKey, product);
            }

            return index;
        }

        private static Dictionary<int, VariantCandidate> IndexVariants(ImportCandidates candidates)
        {
            var index = new Dictionary<int, VariantCandidate>();
            foreach (VariantCandidate variant in candidates.Products.SelectMany(product => product.Variants))
            {
                index.TryAdd(variant.RecordNumber, variant);
            }

            return index;
        }
    }
}
