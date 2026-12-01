using System.Globalization;
using System.Security.Cryptography;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// Creates a stored import preview from an uploaded Shopify product export. It validates the connection, unit
/// of measure, and idempotency key, then decodes, parses, maps, plans, and stores the preview with both blobs.
/// It changes no catalog record and no mapping (requirements 7.1, 7.12, 7.13, 7.15, 9.1, 12.6).
/// </summary>
/// <remarks>
/// <para>
/// File-level failures (oversize, encoding, limits, header) are decided by the pure Domain pipeline before
/// anything is stored, and return <see cref="ErrorCode.ImportFileRejected"/> without an idempotency record,
/// a preview, or an audit entry. Everything that writes (the preview and its audit entry) runs once under the
/// <c>CreateCatalogImportPreview</c> idempotency operation, whose payload hash covers the file SHA-256, the
/// connection, the unit, the archived option, and the file name.
/// </para>
/// <para>
/// All dependencies arrive by constructor injection. Time comes from <see cref="TimeProvider"/>, identifiers
/// from <see cref="IIdentifierGenerator"/>, and the actor is passed in (coding-standards §2).
/// </para>
/// </remarks>
public sealed class CreateImportPreviewUseCase
{
    /// <summary>The idempotency operation name of a preview upload.</summary>
    public const string OperationName = "CreateCatalogImportPreview";

    /// <summary>The platform an import connection must have.</summary>
    public const string ShopifyPlatform = "Shopify";

    /// <summary>The longest accepted unit of measure, matching the preview header column.</summary>
    public const int MaxUnitOfMeasureLength = 32;

    private readonly IImportConnectionReader _connectionReader;
    private readonly IImportCatalogFactsReader _factsReader;
    private readonly IImportPreviewStore _previewStore;
    private readonly IImportRunStore _runStore;
    private readonly IAuditSink _auditSink;
    private readonly IdempotencyPipeline _idempotencyPipeline;
    private readonly IIdentifierGenerator _identifierGenerator;
    private readonly TimeProvider _timeProvider;
    private readonly CatalogImportOptions _options;

    /// <summary>Creates the use case with its injected boundaries.</summary>
    /// <param name="connectionReader">Reads the connection's platform and account.</param>
    /// <param name="factsReader">Loads the catalog facts the planner compares against.</param>
    /// <param name="previewStore">Stores the preview header and blobs.</param>
    /// <param name="runStore">Finds an earlier apply of the same file.</param>
    /// <param name="auditSink">Records the preview-created audit entry.</param>
    /// <param name="idempotencyPipeline">Runs the write under the idempotency key.</param>
    /// <param name="identifierGenerator">Generates the preview identifier.</param>
    /// <param name="timeProvider">The clock supplying creation and expiry instants.</param>
    /// <param name="options">The validated import limits and retention.</param>
    /// <exception cref="ArgumentNullException">Thrown when any dependency is <see langword="null"/>.</exception>
    public CreateImportPreviewUseCase(
        IImportConnectionReader connectionReader,
        IImportCatalogFactsReader factsReader,
        IImportPreviewStore previewStore,
        IImportRunStore runStore,
        IAuditSink auditSink,
        IdempotencyPipeline idempotencyPipeline,
        IIdentifierGenerator identifierGenerator,
        TimeProvider timeProvider,
        CatalogImportOptions options)
    {
        ArgumentNullException.ThrowIfNull(connectionReader);
        ArgumentNullException.ThrowIfNull(factsReader);
        ArgumentNullException.ThrowIfNull(previewStore);
        ArgumentNullException.ThrowIfNull(runStore);
        ArgumentNullException.ThrowIfNull(auditSink);
        ArgumentNullException.ThrowIfNull(idempotencyPipeline);
        ArgumentNullException.ThrowIfNull(identifierGenerator);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);

        _connectionReader = connectionReader;
        _factsReader = factsReader;
        _previewStore = previewStore;
        _runStore = runStore;
        _auditSink = auditSink;
        _idempotencyPipeline = idempotencyPipeline;
        _identifierGenerator = identifierGenerator;
        _timeProvider = timeProvider;
        _options = options;
    }

    /// <summary>Creates the preview, or returns the original one when the idempotency key is replayed.</summary>
    /// <param name="request">The upload inputs.</param>
    /// <param name="actor">The authenticated Owner who uploaded the file.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// The preview identifier, or a failure: <see cref="ErrorCode.Validation"/> (missing key, blank unit, unknown or
    /// non-Shopify connection), <see cref="ErrorCode.UploadRejected"/> (oversize), <see cref="ErrorCode.ImportFileRejected"/>
    /// (file-level failure), <see cref="ErrorCode.IdempotencyConflict"/> (key reused with a different payload, or a
    /// reserved key with no stored result), or <see cref="ErrorCode.ImportPreviewNotFound"/> (a replay of a preview that
    /// has since expired).
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> or <paramref name="actor"/> is null.</exception>
    public async Task<Result<Guid>> ExecuteAsync(
        CreateImportPreviewRequest request,
        ActorContext actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        cancellationToken.ThrowIfCancellationRequested();

        Result<ValidatedInput> input = ValidateInput(request, actor);
        if (input.IsFailure)
        {
            return Result.Failure<Guid>(input.Error);
        }

        ImportConnection? connection = await _connectionReader
            .GetAsync(request.ConnectionId, cancellationToken)
            .ConfigureAwait(false);
        if (connection is null)
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The import connection was not found.");
        }

        if (!string.Equals(connection.Platform, ShopifyPlatform, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure<Guid>(ErrorCode.Validation, "The import connection must be a Shopify connection.");
        }

        ValidatedInput validated = input.Value;
        string fileSha256 = Convert.ToHexStringLower(SHA256.HashData(request.FileContent.Span));
        var options = new ImportOptions(connection.Platform, connection.Account, validated.UnitOfMeasure);

        Result<PreparedFile> prepared = Prepare(request.FileContent, request.IncludeArchived, options);
        if (prepared.IsFailure)
        {
            return Result.Failure<Guid>(prepared.Error);
        }

        PayloadHash payloadHash = PayloadHasher.Compute(BuildPayload(
            fileSha256, connection.Id, validated.UnitOfMeasure, request.IncludeArchived, validated.FileName));

        IdempotencyPipelineResult<Guid> outcome = await _idempotencyPipeline
            .ExecuteAsync(
                validated.Key,
                Caller.FromActor(actor),
                new Operation(OperationName),
                payloadHash,
                async token =>
                {
                    Guid previewId = await StoreAsync(
                        prepared.Value, connection, validated, request.IncludeArchived, fileSha256, request.FileContent.Length, actor, options, token)
                        .ConfigureAwait(false);
                    return new CommandExecution<Guid>(previewId, new ResultRef(previewId.ToString("D", CultureInfo.InvariantCulture)));
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure<Guid>(conflict);
        }

        return outcome.WasExecuted
            ? Result.Success(outcome.Value)
            : await ReplayAsync(outcome.StoredResult, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Builds the canonical text the idempotency payload hash is computed from.</summary>
    /// <param name="fileSha256">The lowercase hexadecimal SHA-256 of the file.</param>
    /// <param name="connectionId">The connection identifier.</param>
    /// <param name="unitOfMeasure">The trimmed unit of measure.</param>
    /// <param name="includeArchived">The archived option.</param>
    /// <param name="fileName">The sanitized file name.</param>
    /// <returns>The canonical payload text.</returns>
    public static string BuildPayload(
        string fileSha256,
        Guid connectionId,
        string unitOfMeasure,
        bool includeArchived,
        string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileSha256);
        ArgumentNullException.ThrowIfNull(unitOfMeasure);
        ArgumentNullException.ThrowIfNull(fileName);
        return string.Join(
            '\n',
            fileSha256,
            connectionId.ToString("D", CultureInfo.InvariantCulture),
            unitOfMeasure,
            includeArchived ? "includeArchived" : "excludeArchived",
            fileName);
    }

    private static Result<ValidatedInput> ValidateInput(CreateImportPreviewRequest request, ActorContext actor)
    {
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<ValidatedInput>(ErrorCode.Forbidden, "Only an Owner can import a catalog.");
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure<ValidatedInput>(
                ErrorCode.Validation,
                $"An idempotency key of 1 to {IdempotencyKey.MaxLength} characters is required.");
        }

        string unit = request.UnitOfMeasure?.Trim() ?? string.Empty;
        if (unit.Length == 0 || unit.Length > MaxUnitOfMeasureLength)
        {
            return Result.Failure<ValidatedInput>(
                ErrorCode.Validation,
                $"A unit of measure of 1 to {MaxUnitOfMeasureLength} characters is required.");
        }

        return Result.Success(new ValidatedInput(
            new IdempotencyKey(request.IdempotencyKey),
            unit,
            ImportFileNameSanitizer.Sanitize(request.FileName)));
    }

    private Result<PreparedFile> Prepare(ReadOnlyMemory<byte> content, bool includeArchived, ImportOptions options)
    {
        if (content.Length > _options.MaxFileBytes)
        {
            return Result.Failure<PreparedFile>(
                ErrorCode.UploadRejected,
                $"The file is larger than the {_options.MaxFileBytes} byte limit.");
        }

        ImportFileResult<string> text = CsvDecoder.Decode(content.Span);
        if (!text.IsSuccess)
        {
            return RejectFile<PreparedFile>(text.Error);
        }

        ImportFileResult<CsvParseResult> parsed = CsvParser.Parse(text.Value, _options.ToCsvLimits(), ShopifyColumns.IsRetained);
        if (!parsed.IsSuccess)
        {
            return RejectFile<PreparedFile>(parsed.Error);
        }

        ImportCandidates candidates = ImportCandidateMapper.Map(
            ShopifyRecordReader.Read(parsed.Value), parsed.Value, options, includeArchived);
        return Result.Success(new PreparedFile(parsed.Value, candidates));
    }

    private static Result<T> RejectFile<T>(ImportFileError error)
    {
        return Result.Failure<T>(ErrorCode.ImportFileRejected, error.Message);
    }

    private async Task<Guid> StoreAsync(
        PreparedFile file,
        ImportConnection connection,
        ValidatedInput input,
        bool includeArchived,
        string fileSha256,
        int fileSizeBytes,
        ActorContext actor,
        ImportOptions options,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        ImportCatalogFacts facts = await _factsReader
            .LoadAsync(connection.Platform, connection.Account, cancellationToken)
            .ConfigureAwait(false);
        DateTimeOffset? earlierApply = await _runStore
            .FindLastAppliedAsync(connection.Id, fileSha256, cancellationToken)
            .ConfigureAwait(false);

        ImportDecisions decisions = InitialDecisions(includeArchived);
        ImportPlan plan = ImportPlanner.Plan(
            file.Candidates, facts, options, decisions, BuildEarlierApplyMessage(earlierApply));

        Guid previewId = _identifierGenerator.NewId();
        CsvParseResult parsed = file.Parsed;
        var preview = new NewImportPreview(
            previewId,
            connection.Id,
            connection.Platform,
            connection.Account,
            actor.UserId,
            input.FileName,
            fileSha256,
            fileSizeBytes,
            parsed.Records.Count + parsed.RecordErrors.Count + parsed.EmptyRecords.Count,
            parsed.Header.Columns.Count,
            input.UnitOfMeasure,
            decisions,
            now,
            ImportPreviewLifetime.ExpiresAt(now, TimeSpan.FromHours(_options.PreviewRetentionHours)),
            ImportContent.FromParseResult(parsed),
            plan);

        Guid savedId = await _previewStore.SaveAsync(preview, cancellationToken).ConfigureAwait(false);

        var change = new AuditChange(
            "ImportPreview",
            savedId,
            AuditOperation.Created,
            permittedDetails: new Dictionary<string, string>
            {
                [AuditPermittedDetailKeys.FileName] = input.FileName,
                [AuditPermittedDetailKeys.FileSha256] = fileSha256,
                [AuditPermittedDetailKeys.Counts] = FormatCounts(plan),
                [AuditPermittedDetailKeys.ConnectionId] = connection.Id.ToString("D", CultureInfo.InvariantCulture),
            });
        await _auditSink
            .RecordAsync(AuditEntryFactory.CreateEntry(change, actor, now), cancellationToken)
            .ConfigureAwait(false);

        return savedId;
    }

    private async Task<Result<Guid>> ReplayAsync(ResultRef? stored, CancellationToken cancellationToken)
    {
        if (stored is null || !Guid.TryParse(stored.Value.Value, out Guid previewId))
        {
            return Result.Failure<Guid>(
                ErrorCode.IdempotencyConflict,
                "The idempotency key was reserved by a request that did not finish. Retry with a new key.");
        }

        StoredImportPreview? preview = await _previewStore.GetAsync(previewId, cancellationToken).ConfigureAwait(false);
        bool expired = preview is null
            || preview.Status == ImportPreviewStatus.Expired
            || ImportPreviewLifetime.IsExpired(_timeProvider.GetUtcNow(), preview.ExpiresAtUtc);
        return expired
            ? Result.Failure<Guid>(ErrorCode.ImportPreviewNotFound, "The import preview was not found or has expired.")
            : Result.Success(previewId);
    }

    private static ImportDecisions InitialDecisions(bool includeArchived)
    {
        return new ImportDecisions(
            includeArchived,
            new Dictionary<string, TrackingMode>(),
            new HashSet<int>(),
            new HashSet<int>(),
            new Dictionary<int, bool>());
    }

    internal static ImportMessage? BuildEarlierApplyMessage(DateTimeOffset? earlierApply)
    {
        if (earlierApply is null)
        {
            return null;
        }

        // The message is attached to the first plan row; the first data record is always on line 2.
        string date = earlierApply.Value.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return ImportMessage.Create(
            ImportMessageCodes.AlreadyAppliedFile,
            recordNumber: 1,
            lineNumber: 2,
            column: null,
            description: $"This file was already applied to this connection on {date} (UTC).");
    }

    private static string FormatCounts(ImportPlan plan)
    {
        return string.Join(
            ',',
            Enum.GetValues<ImportRowOutcome>().Select(outcome =>
                $"{outcome}={plan.OutcomeCounts.GetValueOrDefault(outcome).ToString(CultureInfo.InvariantCulture)}"));
    }

    private sealed record ValidatedInput(IdempotencyKey Key, string UnitOfMeasure, string FileName);

    private sealed record PreparedFile(CsvParseResult Parsed, ImportCandidates Candidates);
}
