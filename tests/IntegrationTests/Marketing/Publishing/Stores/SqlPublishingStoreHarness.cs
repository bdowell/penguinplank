using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Domain.Marketing.Publishing;
using PenguinPlank.Infrastructure.Marketing.Publishing;
using PenguinPlank.Infrastructure.Persistence;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// The SQL Server implementation of the store harness the B1 contract tests take. Every store is the real EF store over a real
/// isolated database. The prepared-image bytes are held in memory (the file store belongs to B4); the image RECORD is written by
/// <see cref="EfPreparedImageRecordStore"/> after the bytes, as in production. Approving needs an existing draft because the
/// approval has a foreign key to <c>SocialDrafts</c>, so the harness creates the (empty) draft a contract test names.
/// </summary>
internal sealed class SqlPublishingStoreHarness : IPublishingStoreHarness
{
    public SqlPublishingStoreHarness(IDbContextFactory<PenguinPlankDbContext> factory)
    {
        Factory = factory;
        var records = new EfPreparedImageRecordStore(factory);
        Approvals = new DraftEnsuringApprovalStore(factory, new EfPublishingApprovalStore(factory));
        Jobs = new EfPublishJobStore(factory, TimeProvider.System);
        Images = new SqlPreparedImageStore(factory, records);
        ImageRecords = records;
        Purge = new EfPreparedImagePurgeStore(factory);
        Evidence = new EfPublishEvidenceStore(factory);
        Links = new EfDeliveryLinkStore(factory);
        Audit = new ParentEnsuringAuditLog(factory, new EfPublishAuditLog(factory));
        Connections = new EfMetaConnectionStore(factory);
    }

    public IDbContextFactory<PenguinPlankDbContext> Factory { get; }

    public IPublishingApprovalStore Approvals { get; }

    public IPublishJobStore Jobs { get; }

    public IPreparedImageStore Images { get; }

    public IPreparedImageRecordStore ImageRecords { get; }

    public IPreparedImagePurgeStore Purge { get; }

    public IPublishEvidenceStore Evidence { get; }

    public IDeliveryLinkStore Links { get; }

    public IPublishAuditLog Audit { get; }

    public IMetaConnectionStore Connections { get; }

    public async Task<IReadOnlyList<PublishAuditEntry>> ListAllAuditEntriesAsync()
    {
        await using PenguinPlankDbContext db = Factory.CreateDbContext();
        List<StoredPublishAuditEntry> rows = await db.Set<StoredPublishAuditEntry>().AsNoTracking().OrderBy(entry => entry.OccurredAtUtc).ToListAsync();
        return [.. rows.Select(PublishingRowMapper.ToRecord)];
    }
}

/// <summary>
/// The audit contract tests name approvals and jobs that never existed, which the in-memory log accepts. In SQL Server an audit row
/// has real foreign keys, so this wrapper first inserts a placeholder approval (with its draft and image) and job for any id the
/// entry names that is missing, then delegates to the real log. The audit store itself is unchanged.
/// </summary>
internal sealed class ParentEnsuringAuditLog : IPublishAuditLog
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;
    private readonly IPublishAuditLog _inner;

    public ParentEnsuringAuditLog(IDbContextFactory<PenguinPlankDbContext> factory, IPublishAuditLog inner)
    {
        _factory = factory;
        _inner = inner;
    }

    public async Task<Result> AppendAsync(PublishAuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await using PenguinPlankDbContext db = _factory.CreateDbContext();
        var raw = new PublishingDb(db.Database.GetConnectionString()!);
        if (entry.ApprovalId is { } approvalId && !await db.Set<StoredPublishApproval>().AnyAsync(row => row.Id == approvalId, cancellationToken))
        {
            await InsertApprovalAsync(raw, approvalId);
        }

        if (entry.JobId is { } jobId && !await db.Set<StoredPublishJob>().AnyAsync(row => row.Id == jobId, cancellationToken))
        {
            Guid parent = entry.ApprovalId is { } named && !await db.Set<StoredPublishJob>().AnyAsync(row => row.ApprovalId == named, cancellationToken)
                ? named
                : await InsertApprovalAsync(raw, Guid.NewGuid());
            await raw.InsertAsync("PublishJobs", PublishingDb.JobRow(parent, jobId));
        }

        return await _inner.AppendAsync(entry, cancellationToken);
    }

    public Task<IReadOnlyList<PublishAuditEntry>> ListForApprovalAsync(Guid approvalId, CancellationToken cancellationToken) =>
        _inner.ListForApprovalAsync(approvalId, cancellationToken);

    public Task<IReadOnlyList<PublishAuditEntry>> ListForJobAsync(Guid jobId, CancellationToken cancellationToken) =>
        _inner.ListForJobAsync(jobId, cancellationToken);

    private static async Task<Guid> InsertApprovalAsync(PublishingDb raw, Guid approvalId)
    {
        Guid draftId = await raw.InsertDraftAsync();
        Guid imageId = PublishingDb.NewId();
        await raw.InsertAsync("PreparedImages", PublishingDb.ImageRow(imageId));
        await raw.InsertAsync("PublishApprovals", PublishingDb.ApprovalRow(draftId, imageId, approvalId));
        return approvalId;
    }
}

/// <summary>Creates the draft an approval names (the approval row has a foreign key to it), then delegates to the real store.</summary>
internal sealed class DraftEnsuringApprovalStore : IPublishingApprovalStore
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;
    private readonly IPublishingApprovalStore _inner;

    public DraftEnsuringApprovalStore(IDbContextFactory<PenguinPlankDbContext> factory, IPublishingApprovalStore inner)
    {
        _factory = factory;
        _inner = inner;
    }

    public async Task<ApproveResult> ApproveAsync(NewApproval approval, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = _factory.CreateDbContext();
        if (!await db.SocialDrafts.AnyAsync(draft => draft.Id == approval.DraftId, cancellationToken))
        {
            db.SocialDrafts.Add(new SocialDraft
            {
                Id = approval.DraftId,
                SourceType = SocialSourceType.Batch,
                SourceId = Guid.NewGuid(),
                Template = SocialTemplate.BehindTheScenes,
                SourceLabel = "Contract test draft",
                FacebookCaption = "Facebook caption",
                InstagramCaption = "Instagram caption",
                FactsSnapshot = "{}",
            });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // A concurrent caller created the same draft first.
            }
        }

        return await _inner.ApproveAsync(approval, cancellationToken);
    }

    public Task<ApprovalChangeResult> WithdrawAsync(Guid approvalId, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        _inner.WithdrawAsync(approvalId, nowUtc, cancellationToken);

    public Task<ApprovalChangeResult> InvalidateAsync(Guid approvalId, InvalidationTrigger trigger, DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        _inner.InvalidateAsync(approvalId, trigger, nowUtc, cancellationToken);

    public Task<ApprovalRecord?> GetAsync(Guid approvalId, CancellationToken cancellationToken) => _inner.GetAsync(approvalId, cancellationToken);

    public Task<ApprovalRecord?> GetLiveAsync(Guid draftId, PublishingPlatform platform, CancellationToken cancellationToken) =>
        _inner.GetLiveAsync(draftId, platform, cancellationToken);

    public Task<IReadOnlyList<ApprovalRecord>> ListByDraftAsync(Guid draftId, CancellationToken cancellationToken) =>
        _inner.ListByDraftAsync(draftId, cancellationToken);
}

/// <summary>
/// A test stand-in for the file-backed prepared image store (B4): the bytes live in memory, the record is written by the real
/// <see cref="IPreparedImageRecordStore"/> AFTER the bytes (file first, then record). A record that is unpurged but whose bytes are
/// missing is reported as unavailable (fail closed).
/// </summary>
internal sealed class SqlPreparedImageStore : IPreparedImageStore
{
    private readonly IDbContextFactory<PenguinPlankDbContext> _factory;
    private readonly IPreparedImageRecordStore _records;
    private readonly ConcurrentDictionary<Guid, byte[]> _bytes = new();

    public SqlPreparedImageStore(IDbContextFactory<PenguinPlankDbContext> factory, IPreparedImageRecordStore records)
    {
        _factory = factory;
        _records = records;
    }

    public async Task<Result<PreparedImageRecord>> SaveAsync(PreparedImageSaveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.Equals(request.MimeType, PublishEvidence.JpegMimeType, StringComparison.OrdinalIgnoreCase)
            || request.ImageId == Guid.Empty
            || request.Width <= 0
            || request.Height <= 0)
        {
            return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image type or size is not allowed.");
        }

        using var buffer = new MemoryStream();
        await request.Content.CopyToAsync(buffer, cancellationToken);
        byte[] bytes = buffer.ToArray();
        if (bytes.Length == 0)
        {
            return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image is empty.");
        }

        string actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLower(CultureInfo.InvariantCulture);
        if (!string.Equals(actual, request.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failure<PreparedImageRecord>(ErrorCode.Validation, "The image does not match the confirmed checksum.");
        }

        _bytes[request.ImageId] = bytes;
        var record = new NewPreparedImageRecord(
            request.ImageId,
            $"publish-prepared/{request.ImageId:N}",
            actual,
            PublishEvidence.JpegMimeType,
            bytes.Length,
            request.Width,
            request.Height,
            request.SourcePhotoId,
            request.CreatedAtUtc);
        Result<PreparedImageRecord> added = await _records.AddAsync(record, cancellationToken);
        if (added.IsFailure)
        {
            _bytes.TryRemove(request.ImageId, out _);
        }

        return added;
    }

    public async Task<PreparedImageRecord?> GetAsync(Guid imageId, CancellationToken cancellationToken)
    {
        await using PenguinPlankDbContext db = _factory.CreateDbContext();
        StoredPreparedImage? row = await db.Set<StoredPreparedImage>().AsNoTracking().SingleOrDefaultAsync(image => image.Id == imageId, cancellationToken);
        return row is null ? null : PublishingRowMapper.ToRecord(row);
    }

    public async Task<Result<PreparedImageHandle>> OpenReadAsync(Guid imageId, CancellationToken cancellationToken)
    {
        PreparedImageRecord? record = await GetAsync(imageId, cancellationToken);
        if (record is null || record.IsPurged || !_bytes.TryGetValue(imageId, out byte[]? bytes))
        {
            return Result.Failure<PreparedImageHandle>(ErrorCode.NotFound, "The prepared image is not available.");
        }

        return Result.Success(new PreparedImageHandle(new MemoryStream(bytes, writable: false), bytes.Length, record.Sha256));
    }

    public async Task<Result<string>> ComputeSha256Async(Guid imageId, CancellationToken cancellationToken)
    {
        PreparedImageRecord? record = await GetAsync(imageId, cancellationToken);
        if (record is null || record.IsPurged || !_bytes.TryGetValue(imageId, out byte[]? bytes))
        {
            return Result.Failure<string>(ErrorCode.NotFound, "The prepared image is not available.");
        }

        return Result.Success(Convert.ToHexString(SHA256.HashData(bytes)).ToLower(CultureInfo.InvariantCulture));
    }

    public Task<Result> DeleteContentAsync(Guid imageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _bytes.TryRemove(imageId, out _);
        return Task.FromResult(Result.Success());
    }
}
