namespace PenguinPlank.Contracts.Marketing;

/// <summary>
/// The request body of <c>POST /api/v1/social-drafts</c>, and the query shape of <c>GET /api/v1/social-drafts/preview</c>.
/// </summary>
/// <remarks>Enum values travel as their names so the contract does not depend on the server's domain types.</remarks>
public sealed record CreateSocialDraftContract
{
    /// <summary>The source kind: <c>Event</c>, <c>Product</c>, <c>Variant</c> or <c>Batch</c>.</summary>
    public required string SourceType { get; init; }

    /// <summary>The source record's id.</summary>
    public required Guid SourceId { get; init; }

    /// <summary>The chosen variant. Required for a Product source with the <c>ProductRestock</c> template.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The template: <c>MarketAnnouncement</c>, <c>ProductRestock</c> or <c>BehindTheScenes</c>.</summary>
    public required string Template { get; init; }
}

/// <summary>The request body of <c>PUT /api/v1/social-drafts/{id}</c>. It changes captions and the target date only.</summary>
public sealed record UpdateSocialDraftContract
{
    /// <summary>The Facebook caption.</summary>
    public required string FacebookCaption { get; init; }

    /// <summary>The Instagram caption.</summary>
    public required string InstagramCaption { get; init; }

    /// <summary>The target date, or <see langword="null"/> for none.</summary>
    public DateOnly? TargetDate { get; init; }
}

/// <summary>The request body of <c>PUT /api/v1/social-drafts/{id}/channels/{channel}/status</c>.</summary>
public sealed record SetSocialChannelStatusContract
{
    /// <summary>The status: <c>Draft</c>, <c>Scheduled</c> or <c>Published</c>.</summary>
    public required string Status { get; init; }

    /// <summary>The optional live post URL: an absolute https URL of at most 2,048 characters. Ignored for <c>Draft</c>.</summary>
    public string? PostUrl { get; init; }
}

/// <summary>The request body of <c>PUT /api/v1/social-drafts/{id}/photos/order</c>.</summary>
public sealed record ReorderSocialPhotosContract
{
    /// <summary>Every photo id of the draft, once each, in the new order.</summary>
    public required IReadOnlyList<Guid> PhotoIds { get; init; }
}

/// <summary>The request body of <c>POST /api/v1/social-drafts/{id}/photos/library</c>.</summary>
public sealed record AddLibraryPhotoContract
{
    /// <summary>The library <c>MediaAsset</c> to reference. It must be one of the draft's eligible library photos.</summary>
    public required Guid MediaAssetId { get; init; }
}
