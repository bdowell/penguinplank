using System.Globalization;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Replaces the Owner's decisions on a stored preview. It validates them, recomputes the plan from the stored
/// content against the current catalog, and saves both under the caller's <c>If-Match</c> token, with no new
/// upload (requirements 7.5, 7.9). The write runs once under the <c>UpdateCatalogImportDecisions</c> idempotency
/// operation, whose payload hash covers the preview and the canonical decisions.
/// </summary>
/// <remarks>
/// A stale token, an unknown or expired preview, and invalid decisions are rejected before the idempotency key is
/// reserved. If the preview changes between that check and the save, the store's own version check rejects the
/// save and the failure is returned unchanged.
/// </remarks>
public sealed class UpdateImportDecisionsUseCase
{
    /// <summary>The idempotency operation name of a decisions update.</summary>
    public const string OperationName = "UpdateCatalogImportDecisions";

    private readonly IImportPreviewStore _previewStore;
    private readonly IImportCatalogFactsReader _factsReader;
    private readonly IImportRunStore _runStore;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="previewStore">Reads and saves the stored preview.</param>
    /// <param name="factsReader">Loads the catalog facts the planner compares against.</param>
    /// <param name="runStore">Finds an earlier apply of the same file, so its message stays in the plan.</param>
    /// <param name="idempotencyPipeline">Runs the write under the idempotency key.</param>
    /// <param name="timeProvider">The clock used for the expiry check.</param>
    /// <exception cref="ArgumentNullException">Thrown when a dependency is <see langword="null"/>.</exception>
    public UpdateImportDecisionsUseCase(
        IImportPreviewStore previewStore,
        IImportCatalogFactsReader factsReader,
        IImportRunStore runStore,
        IdempotencyPipeline idempotencyPipeline,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(previewStore);
        ArgumentNullException.ThrowIfNull(factsReader);
        ArgumentNullException.ThrowIfNull(runStore);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _previewStore = previewStore;
        _factsReader = factsReader;
        _runStore = runStore;
        _idempotencyPipeline = idempotencyPipeline;
        _timeProvider = timeProvider;
    }

    /// <summary>Saves new decisions, or returns the current summary when the idempotency key is replayed.</summary>
    /// <param name="request">The update inputs.</param>
    /// <param name="actor">The authenticated Owner.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The updated summary, or a failure: <see cref="ErrorCode.Forbidden"/>, <see cref="ErrorCode.Validation"/>
    /// (missing key or token, invalid decisions), <see cref="ErrorCode.ImportPreviewNotFound"/>,
    /// <see cref="ErrorCode.StaleVersion"/>, or <see cref="ErrorCode.IdempotencyConflict"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<ImportPreviewSummary>> ExecuteAsync(
        UpdateImportDecisionsRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        Result owner = ImportPreviewAccess.CheckOwner(actor);
        if (owner.IsFailure)
        {
            return Result.Failure<ImportPreviewSummary>(owner.Error);
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<ImportPreviewSummary>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        if (string.IsNullOrWhiteSpace(request.ExpectedVersion))
        {
            return Result.Failure<ImportPreviewSummary>(ErrorCode.Validation, "An If-Match version is required.");
        }

        Result<StoredImportPreview> loaded = await ImportPreviewAccess
            .GetUsableAsync(_previewStore, _timeProvider, request.PreviewId, cancellationToken)
            .ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Failure<ImportPreviewSummary>(loaded.Error);
        }

        StoredImportPreview preview = loaded.Value;
        Result valid = ImportDecisionsValidator.Validate(request.Decisions, preview.RecordCount);
        if (valid.IsFailure)
        {
            return Result.Failure<ImportPreviewSummary>(valid.Error);
        }

        // Compare the versions, not their text: the stored token is quoted ("AAAA=") while the If-Match value the
        // API passes in has its quotes removed, so a text comparison rejected every edit as stale.
        if (!SameVersion(preview.ETagToken, request.ExpectedVersion))
        {
            return Result.Failure<ImportPreviewSummary>(
                ErrorCode.StaleVersion,
                "The import preview changed since it was read. Refresh and retry.");
        }

        string expectedVersion = request.ExpectedVersion;
        PayloadHash payloadHash = PayloadHasher.Compute(BuildPayload(request.PreviewId, request.Decisions));
        IdempotencyPipelineResult<Guid> outcome;
        try
        {
            outcome = await _idempotencyPipeline
                .ExecuteAsync(
                    new IdempotencyKey(request.IdempotencyKey),
                    Caller.FromActor(actor),
                    new Operation(OperationName),
                    payloadHash,
                    async token =>
                    {
                        await SaveAsync(preview, request.Decisions, expectedVersion, token).ConfigureAwait(false);
                        return new CommandExecution<Guid>(
                            request.PreviewId,
                            new ResultRef(request.PreviewId.ToString("D", CultureInfo.InvariantCulture)));
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DecisionsRejectedException rejected)
        {
            return Result.Failure<ImportPreviewSummary>(rejected.Error);
        }

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<ImportPreviewSummary>(conflict);
        }

        if (!outcome.WasExecuted && (outcome.StoredResult is null || !Guid.TryParse(outcome.StoredResult.Value.Value, out _)))
        {
            return Result.Failure<ImportPreviewSummary>(
                ErrorCode.IdempotencyConflict,
                "The idempotency key was reserved by a request that did not finish. Retry with a new key.");
        }

        return await CurrentSummaryAsync(request.PreviewId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds the canonical text the idempotency payload hash is computed from.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <param name="decisions">The decisions.</param>
    /// <returns>The canonical payload text; equal decisions give equal text regardless of collection order.</returns>
    public static string BuildPayload(Guid previewId, ImportDecisions decisions)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        CultureInfo culture = CultureInfo.InvariantCulture;
        return string.Join(
            '\n',
            previewId.ToString("D", culture),
            decisions.IncludeArchived ? "includeArchived" : "excludeArchived",
            string.Join(',', decisions.TypeTracking.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key.Length.ToString(culture)}:{pair.Key}={pair.Value}")),
            string.Join(',', decisions.AcceptedSuggestions.Order().Select(number => number.ToString(culture))),
            string.Join(',', decisions.DeclinedSuggestions.Order().Select(number => number.ToString(culture))),
            string.Join(',', decisions.SelectionOverrides.OrderBy(pair => pair.Key)
                .Select(pair => $"{pair.Key.ToString(culture)}={pair.Value}")));
    }

    private async Task SaveAsync(
        StoredImportPreview preview,
        ImportDecisions decisions,
        string expectedVersion,
        CancellationToken cancellationToken)
    {
        ImportContent? content = await _previewStore.GetContentAsync(preview.PreviewId, cancellationToken).ConfigureAwait(false);
        if (content is null)
        {
            throw new DecisionsRejectedException(new BusinessError(
                ErrorCode.ImportPreviewNotFound, "The import preview was not found or has expired."));
        }

        var options = new ImportOptions(preview.Platform, preview.Account, preview.UnitOfMeasure);
        ImportCatalogFacts facts = await _factsReader
            .LoadAsync(preview.Platform, preview.Account, cancellationToken)
            .ConfigureAwait(false);
        DateTimeOffset? earlierApply = await _runStore
            .FindLastAppliedAsync(preview.ConnectionId, preview.FileSha256, cancellationToken)
            .ConfigureAwait(false);

        CsvParseResult parsed = content.ToParseResult();
        ImportCandidates candidates = ImportCandidateMapper.Map(
            ShopifyRecordReader.Read(parsed), parsed, options, decisions.IncludeArchived);
        ImportPlan plan = ImportPlanner.Plan(
            candidates, facts, options, decisions, CreateImportPreviewUseCase.BuildEarlierApplyMessage(earlierApply));

        Result saved = await _previewStore
            .SaveDecisionsAsync(preview.PreviewId, expectedVersion, decisions, plan, cancellationToken)
            .ConfigureAwait(false);
        if (saved.IsFailure)
        {
            throw new DecisionsRejectedException(saved.Error);
        }
    }

    private async Task<Result<ImportPreviewSummary>> CurrentSummaryAsync(Guid previewId, CancellationToken cancellationToken)
    {
        Result<(StoredImportPreview Preview, ImportPlan Plan)> current = await ImportPreviewAccess
            .GetUsableWithPlanAsync(_previewStore, _timeProvider, previewId, cancellationToken)
            .ConfigureAwait(false);
        return current.IsFailure
            ? Result.Failure<ImportPreviewSummary>(current.Error)
            : Result.Success(ImportPreviewSummary.From(current.Value.Preview, current.Value.Plan));
    }

    private sealed class DecisionsRejectedException : Exception
    {
        public DecisionsRejectedException(BusinessError error)
            : base(error.Message)
        {
            Error = error;
        }

        public BusinessError Error { get; }
    }

    // True when both tokens name the same row version, whether or not either is quoted or weak-prefixed.
    private static bool SameVersion(string storedToken, string expectedVersion) =>
        ETag.TryParse(storedToken, out byte[] stored)
        && ETag.TryParse(expectedVersion, out byte[] expected)
        && ETag.Matches(stored, expected);
}
