using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Marketing;

/// <summary>
/// One social post idea for both channels: its source, template, target date, two captions and a
/// status per channel. Photos are <see cref="SocialDraftPhoto"/> rows that reference it.
/// </summary>
/// <remarks>
/// A mutable aggregate protected by <see cref="VersionedEntity.RowVersion"/>. Enum properties are
/// stored as their member names. <see cref="FactsSnapshot"/> holds the JSON of
/// <see cref="SocialPublicFacts"/> only. <see cref="VariantId"/> has no foreign key: the variant is
/// evaluated for availability, not owned.
/// </remarks>
public class SocialDraft : VersionedEntity
{
    /// <summary>The kind of record the draft was created from.</summary>
    public SocialSourceType SourceType { get; set; }

    /// <summary>The source record's id.</summary>
    public Guid SourceId { get; set; }

    /// <summary>The variant evaluated for availability, if any.</summary>
    public Guid? VariantId { get; set; }

    /// <summary>The template the captions were filled from.</summary>
    public SocialTemplate Template { get; set; }

    /// <summary>The public label of the source.</summary>
    public string SourceLabel { get; set; } = string.Empty;

    /// <summary>The date the post is aimed at (date-only local intent).</summary>
    public DateOnly? TargetDate { get; set; }

    /// <summary>The Facebook caption.</summary>
    public string FacebookCaption { get; set; } = string.Empty;

    /// <summary>The Instagram caption.</summary>
    public string InstagramCaption { get; set; } = string.Empty;

    /// <summary>The Facebook status. Starts as Draft.</summary>
    public SocialChannelStatus FacebookStatus { get; set; } = SocialChannelStatus.Draft;

    /// <summary>The Instagram status. Starts as Draft.</summary>
    public SocialChannelStatus InstagramStatus { get; set; } = SocialChannelStatus.Draft;

    /// <summary>The live Facebook post URL, if recorded.</summary>
    public string? FacebookPostUrl { get; set; }

    /// <summary>The live Instagram post URL, if recorded.</summary>
    public string? InstagramPostUrl { get; set; }

    /// <summary>When the Facebook status was last changed by hand.</summary>
    public DateTimeOffset? FacebookStatusChangedAtUtc { get; set; }

    /// <summary>When the Instagram status was last changed by hand.</summary>
    public DateTimeOffset? InstagramStatusChangedAtUtc { get; set; }

    /// <summary>The JSON of the <see cref="SocialPublicFacts"/> saved at create or the last refresh.</summary>
    public string FactsSnapshot { get; set; } = string.Empty;
}
