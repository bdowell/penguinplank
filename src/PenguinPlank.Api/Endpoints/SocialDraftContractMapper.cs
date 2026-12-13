using System.Globalization;
using PenguinPlank.Application.Marketing;
using PenguinPlank.Contracts.Marketing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Marketing;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Translates between the social planner's contract shapes and its Application models. Pure: no request, clock or
/// storage access, so each rule is testable on its own (coding-standards §1).
/// </summary>
public static class SocialDraftContractMapper
{
    /// <summary>The message returned when a photo reorder is not a permutation of the draft's photos.</summary>
    public const string PhotosChangedMessage = "The photos changed. Reload the draft.";

    /// <summary>Parses the source type, template and ids of a create or preview request.</summary>
    /// <param name="sourceType">The source type name.</param>
    /// <param name="sourceId">The source record id.</param>
    /// <param name="variantId">The chosen variant, if any.</param>
    /// <param name="template">The template name.</param>
    /// <returns>The request, or a validation failure naming what is wrong.</returns>
    public static Result<CreateSocialDraftRequest> ToRequest(string? sourceType, Guid sourceId, Guid? variantId, string? template)
    {
        if (!TryParseEnum(sourceType, out SocialSourceType parsedSource))
        {
            return Result.Failure<CreateSocialDraftRequest>(ErrorCode.Validation, "Choose Event, Product, Variant or Batch as the source type.");
        }

        if (!TryParseEnum(template, out SocialTemplate parsedTemplate))
        {
            return Result.Failure<CreateSocialDraftRequest>(
                ErrorCode.Validation,
                "Choose MarketAnnouncement, ProductRestock or BehindTheScenes as the template.");
        }

        return Result.Success(new CreateSocialDraftRequest(parsedSource, sourceId, variantId, parsedTemplate));
    }

    /// <summary>Parses a channel route value (<c>facebook</c> or <c>instagram</c>, case-insensitive).</summary>
    /// <param name="text">The route value.</param>
    /// <param name="channel">The channel.</param>
    /// <returns><see langword="true"/> when the value names a channel.</returns>
    public static bool TryParseChannel(string? text, out SocialChannel channel) => TryParseEnum(text, out channel);

    /// <summary>Parses a channel status name (<c>Draft</c>, <c>Scheduled</c> or <c>Published</c>, case-insensitive).</summary>
    /// <param name="text">The status text.</param>
    /// <param name="status">The status.</param>
    /// <returns><see langword="true"/> when the text names a status.</returns>
    public static bool TryParseStatus(string? text, out SocialChannelStatus status) => TryParseEnum(text, out status);

    /// <summary>Maps a draft list row.</summary>
    /// <param name="summary">The list row.</param>
    /// <returns>The response item.</returns>
    public static SocialDraftListItemResponse ToResponse(SocialDraftSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new SocialDraftListItemResponse
        {
            Id = summary.Id,
            SourceType = summary.SourceType.ToString(),
            SourceLabel = summary.SourceLabel,
            Template = summary.Template.ToString(),
            TargetDate = summary.TargetDate,
            FacebookStatus = summary.FacebookStatus.ToString(),
            InstagramStatus = summary.InstagramStatus.ToString(),
            UpdatedAtUtc = summary.UpdatedAtUtc,
        };
    }

    /// <summary>Maps a draft with its photos and warnings. The photo order is 1-based.</summary>
    /// <param name="details">The draft details.</param>
    /// <returns>The response.</returns>
    public static SocialDraftResponse ToResponse(SocialDraftDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        SocialDraft draft = details.Draft;
        return new SocialDraftResponse
        {
            Id = draft.Id,
            SourceType = draft.SourceType.ToString(),
            SourceId = draft.SourceId,
            VariantId = draft.VariantId,
            SourceLabel = draft.SourceLabel,
            SourceExists = details.SourceExists,
            Template = draft.Template.ToString(),
            TargetDate = draft.TargetDate,
            Facebook = new SocialChannelBlockResponse
            {
                Caption = draft.FacebookCaption,
                Status = draft.FacebookStatus.ToString(),
                PostUrl = draft.FacebookPostUrl,
                StatusChangedAtUtc = draft.FacebookStatusChangedAtUtc,
            },
            Instagram = new SocialChannelBlockResponse
            {
                Caption = draft.InstagramCaption,
                Status = draft.InstagramStatus.ToString(),
                PostUrl = draft.InstagramPostUrl,
                StatusChangedAtUtc = draft.InstagramStatusChangedAtUtc,
            },
            Photos =
            [
                .. details.Photos
                    .OrderBy(photo => photo.SortOrder)
                    .Select((photo, index) => new SocialDraftPhotoResponse
                    {
                        Id = photo.Id,
                        Order = index + 1,
                        Kind = photo.MediaAssetId is null ? "Upload" : "Library",
                        MimeType = photo.MimeType,
                    }),
            ],
            Warnings = ToResponse(details.Warnings),
            ETag = ETag.Encode(draft.RowVersion),
        };
    }

    /// <summary>Maps the preview of a create.</summary>
    /// <param name="preview">The preview.</param>
    /// <returns>The response.</returns>
    public static SocialDraftPreviewResponse ToResponse(SocialDraftPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return new SocialDraftPreviewResponse
        {
            FacebookCaption = preview.FacebookCaption,
            InstagramCaption = preview.InstagramCaption,
            Availability = preview.Availability?.ToString(),
            Warnings = ToResponse(preview.Warnings),
        };
    }

    /// <summary>Maps warnings, keeping their order.</summary>
    /// <param name="warnings">The warnings.</param>
    /// <returns>The response items.</returns>
    public static IReadOnlyList<SocialDraftWarningResponse> ToResponse(IReadOnlyList<SocialDraftWarning> warnings)
    {
        ArgumentNullException.ThrowIfNull(warnings);
        return [.. warnings.Select(warning => new SocialDraftWarningResponse { Code = warning.Code, Message = warning.Message })];
    }

    /// <summary>Maps an eligible library photo.</summary>
    /// <param name="photo">The photo.</param>
    /// <returns>The response item.</returns>
    public static SocialLibraryPhotoResponse ToResponse(SocialLibraryPhoto photo)
    {
        ArgumentNullException.ThrowIfNull(photo);
        return new SocialLibraryPhotoResponse
        {
            MediaAssetId = photo.MediaAssetId,
            Caption = photo.Caption,
            MimeType = photo.MimeType,
            SizeBytes = photo.SizeBytes,
        };
    }

    /// <summary>
    /// Rewrites a failed reorder so the only business rule it can break, a request that is not a permutation of the
    /// draft's photos, reads as the stale-photos message. Other failures pass through.
    /// </summary>
    /// <param name="error">The failure from the reorder use case.</param>
    /// <returns>The error to return to the caller.</returns>
    public static BusinessError ForReorderFailure(BusinessError error)
    {
        return error.Code == ErrorCode.Validation ? new BusinessError(ErrorCode.Validation, PhotosChangedMessage) : error;
    }

    // Enum.TryParse accepts numbers, so a bare number must not name a member.
    private static bool TryParseEnum<TEnum>(string? text, out TEnum value)
        where TEnum : struct, Enum
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        return !int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            && Enum.TryParse(trimmed, ignoreCase: true, out value)
            && Enum.IsDefined(value);
    }
}
