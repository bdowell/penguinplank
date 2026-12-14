using System.Collections.ObjectModel;

namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The values of the draft and the facts that an approval depends on. It reuses the planner's closed
/// <see cref="SocialPublicFacts"/> unchanged and adds only draft fields.
/// </summary>
/// <remarks>
/// A unit test pins the property names. The photo list is copied into a read-only snapshot when the fingerprint is
/// constructed (or changed with a <c>with</c> expression), so later changes to the caller's list never alter it. Equality
/// compares the photos in order by value. <see cref="ApprovalInvalidationPolicy"/> is still the way to learn what changed
/// between two fingerprints.
/// </remarks>
/// <param name="Caption">The platform's caption.</param>
/// <param name="Photos">The ordered photos with their checksums. Copied on construction.</param>
/// <param name="PlannedAtUtc">The planned publication instant.</param>
/// <param name="Platform">The destination platform (the channel).</param>
/// <param name="Facts">The planner public facts at approval, or the current facts when evaluating.</param>
/// <param name="SourceExists">Whether the source exists.</param>
public sealed record InvalidationFingerprint(
    string Caption,
    IReadOnlyList<FingerprintPhoto> Photos,
    DateTimeOffset PlannedAtUtc,
    PublishingPlatform Platform,
    SocialPublicFacts Facts,
    bool SourceExists)
{
    private readonly IReadOnlyList<FingerprintPhoto> _photos = CopyPhotos(Photos);

    /// <summary>Gets the ordered photos as a read-only snapshot taken when the value was set.</summary>
    public IReadOnlyList<FingerprintPhoto> Photos
    {
        get => _photos;
        init => _photos = CopyPhotos(value);
    }

    /// <inheritdoc/>
    public bool Equals(InvalidationFingerprint? other)
    {
        return other is not null
            && string.Equals(Caption, other.Caption, StringComparison.Ordinal)
            && _photos.SequenceEqual(other._photos)
            && PlannedAtUtc.Equals(other.PlannedAtUtc)
            && Platform == other.Platform
            && EqualityComparer<SocialPublicFacts>.Default.Equals(Facts, other.Facts)
            && SourceExists == other.SourceExists;
    }

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Caption, StringComparer.Ordinal);
        foreach (FingerprintPhoto photo in _photos)
        {
            hash.Add(photo);
        }

        hash.Add(PlannedAtUtc);
        hash.Add(Platform);
        hash.Add(Facts);
        hash.Add(SourceExists);
        return hash.ToHashCode();
    }

    private static ReadOnlyCollection<FingerprintPhoto> CopyPhotos(IReadOnlyList<FingerprintPhoto> photos)
    {
        ArgumentNullException.ThrowIfNull(photos);
        return Array.AsReadOnly([.. photos]);
    }
}
