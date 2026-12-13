namespace PenguinPlank.Contracts.Marketing;

/// <summary>A notice about a draft. It never rewrites a caption.</summary>
public sealed record SocialDraftWarningResponse
{
    /// <summary>A stable code, for example <c>EventDateChanged</c>, <c>SourceMissing</c> or <c>SpotlightWording</c>.</summary>
    public required string Code { get; init; }

    /// <summary>The message to show.</summary>
    public required string Message { get; init; }
}

/// <summary>The result of <c>GET /api/v1/social-drafts/preview</c>. Nothing is stored.</summary>
public sealed record SocialDraftPreviewResponse
{
    /// <summary>The Facebook caption a create would save.</summary>
    public required string FacebookCaption { get; init; }

    /// <summary>The Instagram caption a create would save.</summary>
    public required string InstagramCaption { get; init; }

    /// <summary>
    /// The availability of the chosen variant: <c>Available</c>, <c>OutOfStock</c>, <c>Stale</c> or <c>Unknown</c>.
    /// <see langword="null"/> when the template does not use availability.
    /// </summary>
    public string? Availability { get; init; }

    /// <summary>Notices, including why spotlight wording was used.</summary>
    public required IReadOnlyList<SocialDraftWarningResponse> Warnings { get; init; }
}

/// <summary>The result of creating a draft.</summary>
public sealed record SocialDraftCreatedResponse
{
    /// <summary>The new draft's id.</summary>
    public required Guid Id { get; init; }
}

/// <summary>One row of the draft list.</summary>
public sealed record SocialDraftListItemResponse
{
    /// <summary>The draft id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The source kind.</summary>
    public required string SourceType { get; init; }

    /// <summary>The public source label.</summary>
    public required string SourceLabel { get; init; }

    /// <summary>The template name.</summary>
    public required string Template { get; init; }

    /// <summary>The target date, or <see langword="null"/>.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>The Facebook status: <c>Draft</c>, <c>Scheduled</c> or <c>Published</c>.</summary>
    public required string FacebookStatus { get; init; }

    /// <summary>The Instagram status: <c>Draft</c>, <c>Scheduled</c> or <c>Published</c>.</summary>
    public required string InstagramStatus { get; init; }

    /// <summary>When the draft row last changed.</summary>
    public DateTimeOffset UpdatedAtUtc { get; init; }
}

/// <summary>One channel's caption and recorded status.</summary>
public sealed record SocialChannelBlockResponse
{
    /// <summary>The caption text.</summary>
    public required string Caption { get; init; }

    /// <summary>The status: <c>Draft</c>, <c>Scheduled</c> or <c>Published</c>.</summary>
    public required string Status { get; init; }

    /// <summary>The recorded live post URL, or <see langword="null"/>.</summary>
    public string? PostUrl { get; init; }

    /// <summary>When the status was last changed by hand, or <see langword="null"/> if never.</summary>
    public DateTimeOffset? StatusChangedAtUtc { get; init; }
}

/// <summary>A photo on a draft. The bytes come from the Owner-only photo content route.</summary>
public sealed record SocialDraftPhotoResponse
{
    /// <summary>The photo row id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The 1-based position in the draft.</summary>
    public int Order { get; init; }

    /// <summary><c>Library</c> for an existing media asset, <c>Upload</c> for a private upload.</summary>
    public required string Kind { get; init; }

    /// <summary>The image MIME type.</summary>
    public required string MimeType { get; init; }
}

/// <summary>A draft with its channels, photos and warnings.</summary>
public sealed record SocialDraftResponse
{
    /// <summary>The draft id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The source kind.</summary>
    public required string SourceType { get; init; }

    /// <summary>The source record's id.</summary>
    public required Guid SourceId { get; init; }

    /// <summary>The variant evaluated for availability, or <see langword="null"/>.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The public source label.</summary>
    public required string SourceLabel { get; init; }

    /// <summary><see langword="false"/> when the source no longer exists.</summary>
    public bool SourceExists { get; init; }

    /// <summary>The template name.</summary>
    public required string Template { get; init; }

    /// <summary>The target date, or <see langword="null"/>.</summary>
    public DateOnly? TargetDate { get; init; }

    /// <summary>The Facebook caption and status.</summary>
    public required SocialChannelBlockResponse Facebook { get; init; }

    /// <summary>The Instagram caption and status.</summary>
    public required SocialChannelBlockResponse Instagram { get; init; }

    /// <summary>The photos in order.</summary>
    public required IReadOnlyList<SocialDraftPhotoResponse> Photos { get; init; }

    /// <summary>Differences between the saved facts and the current facts.</summary>
    public required IReadOnlyList<SocialDraftWarningResponse> Warnings { get; init; }

    /// <summary>The opaque concurrency token to send back in <c>If-Match</c>.</summary>
    public required string ETag { get; init; }
}

/// <summary>A library image that may be added to a draft.</summary>
public sealed record SocialLibraryPhotoResponse
{
    /// <summary>The library <c>MediaAsset</c> id.</summary>
    public required Guid MediaAssetId { get; init; }

    /// <summary>The asset caption, or <see langword="null"/>.</summary>
    public string? Caption { get; init; }

    /// <summary>The image MIME type.</summary>
    public required string MimeType { get; init; }

    /// <summary>The size in bytes.</summary>
    public long SizeBytes { get; init; }
}

/// <summary>The result of uploading photos to a draft.</summary>
public sealed record SocialPhotosUploadedResponse
{
    /// <summary>The new photo ids, in upload order.</summary>
    public required IReadOnlyList<Guid> PhotoIds { get; init; }
}

/// <summary>The result of adding one library photo.</summary>
public sealed record SocialPhotoAddedResponse
{
    /// <summary>The new photo row id.</summary>
    public required Guid PhotoId { get; init; }
}
