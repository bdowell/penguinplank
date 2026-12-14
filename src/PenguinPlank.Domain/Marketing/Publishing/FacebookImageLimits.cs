using System.Collections.ObjectModel;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The Facebook image limits. A null value means the limit is unverified (G1 left it unresolved) and is not evaluated.
/// </summary>
/// <remarks>
/// The accepted-format collection is copied into a read-only snapshot when the value is set, so a caller that keeps its
/// list cannot change a shared limit set afterwards. Equality compares the formats as an ordered sequence.
/// </remarks>
/// <param name="AcceptedFormats">The accepted formats, or null when unverified. Copied on construction.</param>
/// <param name="MaximumBytes">The maximum encoded size in bytes, or null when unverified.</param>
/// <param name="MinimumWidth">The minimum width in pixels, inclusive, or null when unverified.</param>
/// <param name="MaximumWidth">The maximum width in pixels, inclusive, or null when unverified.</param>
/// <param name="MinimumAspectRatio">The minimum width:height ratio, inclusive, or null when unverified.</param>
/// <param name="MaximumAspectRatio">The maximum width:height ratio, inclusive, or null when unverified.</param>
public sealed record FacebookImageLimits(
    IReadOnlyCollection<ImageFileFormat>? AcceptedFormats = null,
    long? MaximumBytes = null,
    int? MinimumWidth = null,
    int? MaximumWidth = null,
    AspectRatio? MinimumAspectRatio = null,
    AspectRatio? MaximumAspectRatio = null)
{
    private readonly IReadOnlyCollection<ImageFileFormat>? _acceptedFormats = CopyFormats(AcceptedFormats);

    /// <summary>Gets the limit set in which every limit is unverified.</summary>
    public static FacebookImageLimits Unverified { get; } = new();

    /// <summary>Gets the accepted formats as a read-only snapshot, or null when unverified.</summary>
    public IReadOnlyCollection<ImageFileFormat>? AcceptedFormats
    {
        get => _acceptedFormats;
        init => _acceptedFormats = CopyFormats(value);
    }

    /// <inheritdoc/>
    public bool Equals(FacebookImageLimits? other)
    {
        return other is not null
            && MaximumBytes == other.MaximumBytes
            && MinimumWidth == other.MinimumWidth
            && MaximumWidth == other.MaximumWidth
            && MinimumAspectRatio == other.MinimumAspectRatio
            && MaximumAspectRatio == other.MaximumAspectRatio
            && (_acceptedFormats is null
                ? other._acceptedFormats is null
                : other._acceptedFormats is not null && _acceptedFormats.SequenceEqual(other._acceptedFormats));
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(MaximumBytes);
        hash.Add(MinimumWidth);
        hash.Add(MaximumWidth);
        hash.Add(MinimumAspectRatio);
        hash.Add(MaximumAspectRatio);
        foreach (ImageFileFormat format in _acceptedFormats ?? [])
        {
            hash.Add(format);
        }

        return hash.ToHashCode();
    }

    private static ReadOnlyCollection<ImageFileFormat>? CopyFormats(IReadOnlyCollection<ImageFileFormat>? formats) =>
        formats is null ? null : Array.AsReadOnly([.. formats]);
}
