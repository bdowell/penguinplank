using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Application.Marketing;

/// <summary>Which drafts a list shows.</summary>
public enum SocialDraftFilter
{
    /// <summary>Every draft.</summary>
    All = 0,

    /// <summary>Drafts where at least one channel is still Draft.</summary>
    NeedsAction = 1,

    /// <summary>Drafts where both channels are Published.</summary>
    Done = 2,
}

/// <summary>Parses the API's status filter text.</summary>
public static class SocialDraftFilterParser
{
    /// <summary>Parses <c>all</c>, <c>needs-action</c> or <c>done</c> (case-insensitive). Blank means all.</summary>
    /// <param name="text">The query text.</param>
    /// <param name="filter">The parsed filter.</param>
    /// <returns><see langword="true"/> when the text is recognized.</returns>
    public static bool TryParse(string? text, out SocialDraftFilter filter)
    {
        switch (text?.Trim().ToUpperInvariant())
        {
            case null:
            case "":
            case "ALL":
                filter = SocialDraftFilter.All;
                return true;
            case "NEEDS-ACTION":
                filter = SocialDraftFilter.NeedsAction;
                return true;
            case "DONE":
                filter = SocialDraftFilter.Done;
                return true;
            default:
                filter = SocialDraftFilter.All;
                return false;
        }
    }
}

/// <summary>One row of the draft list.</summary>
/// <param name="Id">The draft id.</param>
/// <param name="SourceType">The source type.</param>
/// <param name="SourceLabel">The public source label.</param>
/// <param name="Template">The template.</param>
/// <param name="TargetDate">The target date, if any.</param>
/// <param name="FacebookStatus">The Facebook status.</param>
/// <param name="InstagramStatus">The Instagram status.</param>
/// <param name="UpdatedAtUtc">When the draft row last changed.</param>
public sealed record SocialDraftSummary(
    Guid Id,
    SocialSourceType SourceType,
    string SourceLabel,
    SocialTemplate Template,
    DateOnly? TargetDate,
    SocialChannelStatus FacebookStatus,
    SocialChannelStatus InstagramStatus,
    DateTimeOffset UpdatedAtUtc);

/// <summary>A draft with its photos, ordered by <see cref="SocialDraftPhoto.SortOrder"/>. Detached from any tracking.</summary>
/// <param name="Draft">The draft row, including its row version.</param>
/// <param name="Photos">The photo rows in order.</param>
public sealed record SocialDraftWithPhotos(SocialDraft Draft, IReadOnlyList<SocialDraftPhoto> Photos);

/// <summary>
/// Persistence of drafts and photo rows. No query object leaves the store. Every method that changes the
/// draft row takes the row version the caller last read and returns <see cref="ErrorCode.StaleVersion"/> when it
/// no longer matches. The photo methods never touch the draft row or its row version.
/// </summary>
public interface ISocialDraftStore
{
    /// <summary>
    /// Lists drafts filtered by status, sorted by target date (earliest first, none last) then most recently
    /// updated, one page at a time.
    /// </summary>
    /// <param name="filter">The status filter.</param>
    /// <param name="page">The page request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<Page<SocialDraftSummary>>> ListAsync(
        SocialDraftFilter filter,
        PageRequest page,
        CancellationToken cancellationToken);

    /// <summary>Gets one draft with its photos, or <see cref="ErrorCode.NotFound"/>.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<SocialDraftWithPhotos>> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Inserts a new draft row (without photos).</summary>
    /// <param name="draft">The draft.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> InsertAsync(SocialDraft draft, CancellationToken cancellationToken);

    /// <summary>Changes both captions and the target date only.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="facebookCaption">The new Facebook caption.</param>
    /// <param name="instagramCaption">The new Instagram caption.</param>
    /// <param name="targetDate">The new target date.</param>
    /// <param name="expectedVersion">The row version the caller last read.</param>
    /// <param name="updatedAtUtc">The change time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new row version.</returns>
    Task<Result<byte[]>> UpdateContentAsync(
        Guid id,
        string facebookCaption,
        string instagramCaption,
        DateOnly? targetDate,
        byte[] expectedVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken);

    /// <summary>Changes one channel's status, post URL and changed-at time, and nothing else.</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="channel">The channel to change.</param>
    /// <param name="status">The new status.</param>
    /// <param name="postUrl">The validated post URL, or <see langword="null"/>.</param>
    /// <param name="changedAtUtc">The change time, stored as the channel's changed-at value.</param>
    /// <param name="expectedVersion">The row version the caller last read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new row version.</returns>
    Task<Result<byte[]>> UpdateChannelStatusAsync(
        Guid id,
        SocialChannel channel,
        SocialChannelStatus status,
        string? postUrl,
        DateTimeOffset changedAtUtc,
        byte[] expectedVersion,
        CancellationToken cancellationToken);

    /// <summary>Replaces both captions and the facts snapshot (refresh).</summary>
    /// <param name="id">The draft id.</param>
    /// <param name="facebookCaption">The new Facebook caption.</param>
    /// <param name="instagramCaption">The new Instagram caption.</param>
    /// <param name="factsSnapshot">The new facts snapshot JSON.</param>
    /// <param name="expectedVersion">The row version the caller last read.</param>
    /// <param name="updatedAtUtc">The change time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new row version.</returns>
    Task<Result<byte[]>> ReplaceContentAsync(
        Guid id,
        string facebookCaption,
        string instagramCaption,
        string factsSnapshot,
        byte[] expectedVersion,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken);

    /// <summary>Counts a draft's photos.</summary>
    /// <param name="draftId">The draft id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result<int>> CountPhotosAsync(Guid draftId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a photo row at the position in <see cref="SocialDraftPhoto.SortOrder"/>. The store re-checks the
    /// limit atomically and returns <see cref="ErrorCode.Validation"/> when the draft would exceed it.
    /// </summary>
    /// <param name="photo">The photo row.</param>
    /// <param name="maxPhotos">The most photos a draft may hold.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> AddPhotoAsync(SocialDraftPhoto photo, int maxPhotos, CancellationToken cancellationToken);

    /// <summary>Removes a photo row and closes the gap in the order. Never deletes a <c>MediaAsset</c> or a file.</summary>
    /// <param name="draftId">The draft id.</param>
    /// <param name="photoId">The photo row id.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> RemovePhotoAsync(Guid draftId, Guid photoId, CancellationToken cancellationToken);

    /// <summary>
    /// Sets the order in one transaction. The store re-checks that the ids are exactly the draft's photos and
    /// fails without changing anything otherwise.
    /// </summary>
    /// <param name="draftId">The draft id.</param>
    /// <param name="orderedPhotoIds">The photo ids in the new order.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<Result> ReorderPhotosAsync(Guid draftId, IReadOnlyList<Guid> orderedPhotoIds, CancellationToken cancellationToken);
}
