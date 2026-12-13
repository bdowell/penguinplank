namespace PenguinPlank.Domain.Marketing;

/// <summary>The kind of record a <see cref="SocialDraft"/> was created from. Stored as the member name.</summary>
public enum SocialSourceType
{
    /// <summary>A market or other event.</summary>
    Event = 0,

    /// <summary>A catalog product.</summary>
    Product = 1,

    /// <summary>A catalog product variant.</summary>
    Variant = 2,

    /// <summary>A workshop production batch.</summary>
    Batch = 3,
}
