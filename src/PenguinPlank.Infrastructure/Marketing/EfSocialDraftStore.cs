using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Marketing;

/// <summary>
/// EF Core persistence of social drafts and their photo rows. Draft row changes are checked against the row version
/// the caller read. Photo changes lock the draft row (without changing it) so two simultaneous photo commands on one
/// draft run one after the other, and they never touch the draft's row version.
/// </summary>
public sealed class EfSocialDraftStore : ISocialDraftStore
{
    private readonly PenguinPlankDbContext _db;
    private readonly IConcurrentUpdateExecutor _concurrency;
    private readonly ITransactionRunner _transactions;

    /// <summary>Initializes the store.</summary>
    /// <param name="db">The context.</param>
    /// <param name="concurrency">Saves a draft with an optimistic version check.</param>
    /// <param name="transactions">Runs the photo commands in one transaction.</param>
    public EfSocialDraftStore(PenguinPlankDbContext db, IConcurrentUpdateExecutor concurrency, ITransactionRunner transactions)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(concurrency);
        ArgumentNullException.ThrowIfNull(transactions);
        _db = db;
        _concurrency = concurrency;
        _transactions = transactions;
    }

    /// <inheritdoc />
    public async Task<Result<Page<SocialDraftSummary>>> ListAsync(
        SocialDraftFilter filter,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);

        IQueryable<SocialDraft> query = _db.SocialDrafts.AsNoTracking();
        query = filter switch
        {
            SocialDraftFilter.NeedsAction => query.Where(draft =>
                draft.FacebookStatus == SocialChannelStatus.Draft || draft.InstagramStatus == SocialChannelStatus.Draft),
            SocialDraftFilter.Done => query.Where(draft =>
                draft.FacebookStatus == SocialChannelStatus.Published && draft.InstagramStatus == SocialChannelStatus.Published),
            _ => query,
        };

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        List<SocialDraftSummary> items = await query
            .OrderBy(draft => draft.TargetDate == null)
            .ThenBy(draft => draft.TargetDate)
            .ThenByDescending(draft => draft.UpdatedAtUtc)
            .ThenBy(draft => draft.Id)
            .Skip(page.Skip)
            .Take(page.Take)
            .Select(draft => new SocialDraftSummary(
                draft.Id,
                draft.SourceType,
                draft.SourceLabel,
                draft.Template,
                draft.TargetDate,
                draft.FacebookStatus,
                draft.InstagramStatus,
                draft.UpdatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Result.Success(Page.Create(items, total, page));
    }

    /// <inheritdoc />
    public async Task<Result<SocialDraftWithPhotos>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        SocialDraft? draft = await _db.SocialDrafts
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (draft is null)
        {
            return Result.Failure<SocialDraftWithPhotos>(ErrorCode.NotFound, "The draft was not found.");
        }

        List<SocialDraftPhoto> photos = await _db.SocialDraftPhotos
            .AsNoTracking()
            .Where(photo => photo.SocialDraftId == id)
            .OrderBy(photo => photo.SortOrder)
            .ThenBy(photo => photo.CreatedAtUtc)
            .ThenBy(photo => photo.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return Result.Success(new SocialDraftWithPhotos(draft, photos));
    }

    /// <inheritdoc />
    public async Task<Result> InsertAsync(SocialDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        _db.SocialDrafts.Add(draft);
        await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    /// <inheritdoc />
    public Task<Result<byte[]>> UpdateContentAsync(
        Guid id,
        string facebookCaption,
        string instagramCaption,
        DateOnly? targetDate,
        byte[] expectedVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken)
    {
        return UpdateAsync(
            id,
            expectedVersion,
            draft =>
            {
                draft.FacebookCaption = facebookCaption;
                draft.InstagramCaption = instagramCaption;
                draft.TargetDate = targetDate;
                draft.UpdatedAtUtc = updatedAtUtc;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<byte[]>> UpdateChannelStatusAsync(
        Guid id,
        SocialChannel channel,
        SocialChannelStatus status,
        string? postUrl,
        DateTimeOffset changedAtUtc,
        byte[] expectedVersion,
        CancellationToken cancellationToken)
    {
        return UpdateAsync(
            id,
            expectedVersion,
            draft =>
            {
                if (channel == SocialChannel.Facebook)
                {
                    draft.FacebookStatus = status;
                    draft.FacebookPostUrl = postUrl;
                    draft.FacebookStatusChangedAtUtc = changedAtUtc;
                }
                else
                {
                    draft.InstagramStatus = status;
                    draft.InstagramPostUrl = postUrl;
                    draft.InstagramStatusChangedAtUtc = changedAtUtc;
                }

                draft.UpdatedAtUtc = changedAtUtc;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<byte[]>> ReplaceContentAsync(
        Guid id,
        string facebookCaption,
        string instagramCaption,
        string factsSnapshot,
        byte[] expectedVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken)
    {
        return UpdateAsync(
            id,
            expectedVersion,
            draft =>
            {
                draft.FacebookCaption = facebookCaption;
                draft.InstagramCaption = instagramCaption;
                draft.FactsSnapshot = factsSnapshot;
                draft.UpdatedAtUtc = updatedAtUtc;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<int>> CountPhotosAsync(Guid draftId, CancellationToken cancellationToken)
    {
        bool exists = await _db.SocialDrafts
            .AsNoTracking()
            .AnyAsync(draft => draft.Id == draftId, cancellationToken)
            .ConfigureAwait(false);
        if (!exists)
        {
            return Result.Failure<int>(ErrorCode.NotFound, "The draft was not found.");
        }

        int count = await _db.SocialDraftPhotos
            .AsNoTracking()
            .CountAsync(photo => photo.SocialDraftId == draftId, cancellationToken)
            .ConfigureAwait(false);
        return Result.Success(count);
    }

    /// <inheritdoc />
    public Task<Result> AddPhotoAsync(SocialDraftPhoto photo, int maxPhotos, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);

        return InTransactionAsync(
            async token =>
            {
                if (!await LockDraftAsync(photo.SocialDraftId, token).ConfigureAwait(false))
                {
                    return Result.Failure(ErrorCode.NotFound, "The draft was not found.");
                }

                int count = await _db.SocialDraftPhotos
                    .CountAsync(existing => existing.SocialDraftId == photo.SocialDraftId, token)
                    .ConfigureAwait(false);
                if (count >= maxPhotos)
                {
                    return Result.Failure(ErrorCode.Validation, $"A draft can hold at most {maxPhotos} photos.");
                }

                photo.SortOrder = count;
                _db.SocialDraftPhotos.Add(photo);
                await _db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Success();
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result> RemovePhotoAsync(Guid draftId, Guid photoId, CancellationToken cancellationToken)
    {
        return InTransactionAsync(
            async token =>
            {
                if (!await LockDraftAsync(draftId, token).ConfigureAwait(false))
                {
                    return Result.Failure(ErrorCode.NotFound, "The draft was not found.");
                }

                List<SocialDraftPhoto> photos = await OrderedPhotosForUpdateAsync(draftId, token).ConfigureAwait(false);
                SocialDraftPhoto? removed = photos.Find(photo => photo.Id == photoId);
                if (removed is null)
                {
                    return Result.Failure(ErrorCode.NotFound, "The photo is not on this draft.");
                }

                photos.Remove(removed);
                _db.SocialDraftPhotos.Remove(removed);
                IReadOnlyList<int> sortOrders = SocialPhotoOrderPolicy.Resequence(photos.Count);
                for (int index = 0; index < photos.Count; index++)
                {
                    photos[index].SortOrder = sortOrders[index];
                }

                await _db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Success();
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result> ReorderPhotosAsync(Guid draftId, IReadOnlyList<Guid> orderedPhotoIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderedPhotoIds);

        return InTransactionAsync(
            async token =>
            {
                if (!await LockDraftAsync(draftId, token).ConfigureAwait(false))
                {
                    return Result.Failure(ErrorCode.NotFound, "The draft was not found.");
                }

                List<SocialDraftPhoto> photos = await OrderedPhotosForUpdateAsync(draftId, token).ConfigureAwait(false);
                Result<IReadOnlyList<Guid>> order = SocialPhotoOrderPolicy.Reorder([.. photos.Select(photo => photo.Id)], orderedPhotoIds);
                if (order.IsFailure)
                {
                    return Result.Failure(order.Error);
                }

                Dictionary<Guid, SocialDraftPhoto> byId = photos.ToDictionary(photo => photo.Id);
                for (int index = 0; index < order.Value.Count; index++)
                {
                    byId[order.Value[index]].SortOrder = index;
                }

                await _db.SaveChangesAsync(token).ConfigureAwait(false);
                return Result.Success();
            },
            cancellationToken);
    }

    private async Task<Result<byte[]>> UpdateAsync(
        Guid id,
        byte[] expectedVersion,
        Action<SocialDraft> apply,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedVersion);

        SocialDraft? draft = await _db.SocialDrafts
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (draft is null)
        {
            return Result.Failure<byte[]>(ErrorCode.NotFound, "The draft was not found.");
        }

        apply(draft);
        Result saved = await _concurrency.ExecuteAsync(draft, expectedVersion, cancellationToken).ConfigureAwait(false);
        if (saved.IsFailure)
        {
            return Result.Failure<byte[]>(saved.Error);
        }

        return Result.Success<byte[]>([.. draft.RowVersion]);
    }

    // Takes an update lock on the draft row without changing it, so its row version stays as the caller read it.
    // The lock is held until the surrounding transaction ends.
    private async Task<bool> LockDraftAsync(Guid draftId, CancellationToken cancellationToken)
    {
        List<int> found = await _db.Database
            .SqlQuery<int>($"SELECT 1 AS [Value] FROM [SocialDrafts] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {draftId}")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return found.Count > 0;
    }

    private Task<List<SocialDraftPhoto>> OrderedPhotosForUpdateAsync(Guid draftId, CancellationToken cancellationToken)
    {
        return _db.SocialDraftPhotos
            .Where(photo => photo.SocialDraftId == draftId)
            .OrderBy(photo => photo.SortOrder)
            .ThenBy(photo => photo.CreatedAtUtc)
            .ThenBy(photo => photo.Id)
            .ToListAsync(cancellationToken);
    }

    // A caller that already owns a transaction is joined; otherwise this command owns one.
    private Task<Result> InTransactionAsync(Func<CancellationToken, Task<Result>> work, CancellationToken cancellationToken)
    {
        if (_db.Database.CurrentTransaction is not null)
        {
            return work(cancellationToken);
        }

        return RunOwnedAsync(work, cancellationToken);
    }

    private async Task<Result> RunOwnedAsync(Func<CancellationToken, Task<Result>> work, CancellationToken cancellationToken)
    {
        Result<bool> outcome = await _transactions
            .RunAsync(
                async token =>
                {
                    Result result = await work(token).ConfigureAwait(false);
                    return result.IsFailure ? Result.Failure<bool>(result.Error) : Result.Success(true);
                },
                cancellationToken)
            .ConfigureAwait(false);
        return outcome.IsFailure ? Result.Failure(outcome.Error) : Result.Success();
    }
}
