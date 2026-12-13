namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>The kind of content that can be published. Only a single photo is enabled. Stored as the member name; the numeric values are pinned.</summary>
public enum PublishContentType
{
    /// <summary>One photograph with a caption.</summary>
    SinglePhoto = 0,
}
