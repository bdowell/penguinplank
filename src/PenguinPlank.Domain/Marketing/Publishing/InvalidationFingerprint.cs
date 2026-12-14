namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>
/// The values of the draft and the facts that an approval depends on. It reuses the planner's closed
/// <see cref="SocialPublicFacts"/> unchanged and adds only draft fields.
/// </summary>
/// <remarks>
/// A unit test pins the property names. Photo list equality is by reference; use
/// <see cref="ApprovalInvalidationPolicy"/> to compare two fingerprints.
/// </remarks>
/// <param name="Caption">The platform's caption.</param>
/// <param name="Photos">The ordered photos with their checksums.</param>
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
    bool SourceExists);
