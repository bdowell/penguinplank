using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing.Publishing;

namespace UnitTests.Marketing.Publishing.Fakes;

/// <summary>
/// An in-memory <see cref="IPreparedImagePurgeStore"/>. It reads the references in the same transaction that sets the
/// purged state and uses <see cref="PreparedImagePurgePolicy"/>, so a reference that appears after an earlier check still
/// protects the image. The transaction gate blocks new references while a purge runs.
/// </summary>
internal sealed class InMemoryPreparedImagePurgeStore : IPreparedImagePurgeStore
{
    private readonly InMemoryPublishingDatabase _database;

    public InMemoryPreparedImagePurgeStore(InMemoryPublishingDatabase database)
    {
        _database = database;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Guid>> ListCandidatesAsync(int limit, Guid? afterImageId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        return _database.ReadAsync<IReadOnlyList<Guid>>(
            () =>
            {
                IEnumerable<PreparedImageRecord> candidates = _database.Images.Values.Where(image => !image.IsPurged);
                if (afterImageId is { } cursorId)
                {
                    if (!_database.Images.TryGetValue(cursorId, out PreparedImageRecord? cursor))
                    {
                        return [];
                    }

                    candidates = candidates.Where(image => image.CreatedAtUtc > cursor.CreatedAtUtc
                        || (image.CreatedAtUtc == cursor.CreatedAtUtc && image.Id.CompareTo(cursorId) > 0));
                }

                return [.. candidates.OrderBy(image => image.CreatedAtUtc).ThenBy(image => image.Id).Take(limit).Select(image => image.Id)];
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<PurgeInput?> LoadPurgeInputAsync(Guid imageId, CancellationToken cancellationToken) =>
        _database.ReadAsync(() => Load(imageId), cancellationToken);

    /// <inheritdoc />
    public Task<PurgeResult> TryPurgeAsync(PurgeRequest request, Func<CancellationToken, Task<Result>> deleteBytesAsync, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(deleteBytesAsync);
        return _database.TransactAsync(
            async () =>
            {
                PurgeResult? refusal = Evaluate(request, out PurgeInput? input);
                if (refusal is not null || input is null)
                {
                    return refusal ?? new PurgeResult(PurgeOutcome.NotFound, []);
                }

                Result deleted = await deleteBytesAsync(cancellationToken);
                if (deleted.IsFailure)
                {
                    return new PurgeResult(PurgeOutcome.DeleteFailed, []);
                }

                MarkPurged(request);
                return new PurgeResult(PurgeOutcome.Purged, []);
            },
            result => result.IsPurged,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<PurgeResult> MarkPurgedAsync(PurgeRequest request, PurgeMarkMode mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return mode switch
        {
            PurgeMarkMode.PolicyChecked => MarkPolicyCheckedAsync(request, cancellationToken),
            PurgeMarkMode.BytesConfirmedMissing => MarkBytesMissingAsync(request, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown purge mark mode."),
        };
    }

    private Task<PurgeResult> MarkPolicyCheckedAsync(PurgeRequest request, CancellationToken cancellationToken) =>
        _database.TransactAsync(
            () =>
            {
                PurgeResult? refusal = Evaluate(request, out PurgeInput? input);
                if (refusal is not null || input is null)
                {
                    return refusal ?? new PurgeResult(PurgeOutcome.NotFound, []);
                }

                MarkPurged(request);
                return new PurgeResult(PurgeOutcome.Purged, []);
            },
            result => result.IsPurged,
            cancellationToken);

    private Task<PurgeResult> MarkBytesMissingAsync(PurgeRequest request, CancellationToken cancellationToken)
    {
        if (request.AuditEntryId == Guid.Empty)
        {
            throw new ArgumentException("The bytes-missing mark needs an audit entry id.", nameof(request));
        }

        return _database.TransactAsync(
            () =>
            {
                PurgeInput? input = Load(request.ImageId);
                if (input is null)
                {
                    return new PurgeResult(PurgeOutcome.NotFound, []);
                }

                PreparedImagePurgeResult decision = PreparedImagePurgePolicy.Evaluate(input.Image, input.References, request.NowUtc, request.Retention);
                if (input.Image.IsPurged)
                {
                    return new PurgeResult(PurgeOutcome.Retained, decision.Reasons);
                }

                MarkPurged(request);
                _database.Faults.Step("image.audit");
                _database.Audit.Add(request.ToBytesMissingAuditEntry(decision.Reasons));
                return new PurgeResult(PurgeOutcome.Purged, []);
            },
            result => result.IsPurged,
            cancellationToken);
    }
    private PurgeResult? Evaluate(PurgeRequest request, out PurgeInput? input)
    {
        input = Load(request.ImageId);
        if (input is null)
        {
            return new PurgeResult(PurgeOutcome.NotFound, []);
        }

        PreparedImagePurgeResult decision = PreparedImagePurgePolicy.Evaluate(input.Image, input.References, request.NowUtc, request.Retention);
        return decision.IsPurgeable ? null : new PurgeResult(PurgeOutcome.Retained, decision.Reasons);
    }

    private void MarkPurged(PurgeRequest request)
    {
        _database.Faults.Step("image.markPurged");
        PreparedImageRecord image = _database.Images[request.ImageId];
        _database.Images[request.ImageId] = image with { PurgedAtUtc = request.NowUtc };
    }

    private PurgeInput? Load(Guid imageId)
    {
        if (!_database.Images.TryGetValue(imageId, out PreparedImageRecord? image))
        {
            return null;
        }

        List<ImageReference> references = [];
        foreach (ApprovalRecord approval in _database.Approvals.Values.Where(a => a.Snapshot.Content.PreparedImage.Id == imageId))
        {
            PublishJobRecord? job = _database.Jobs.Values.FirstOrDefault(candidate => candidate.ApprovalId == approval.ApprovalId);
            references.Add(ImageReference.ForApproval(approval.State, job is not null));
            if (job is not null)
            {
                references.Add(ImageReference.ForJob(job.Status, job.TerminalAtUtc));
            }
        }

        // A revoked link can no longer serve the image, so it does not protect it.
        references.AddRange(
            _database.Links.Values
                .Where(link => link.PreparedImageId == imageId && link.RevokedAtUtc is null)
                .Select(link => ImageReference.ForDeliveryLink(link.ExpiresAtUtc)));
        return new PurgeInput(image.ToFacts(), references);
    }
}
