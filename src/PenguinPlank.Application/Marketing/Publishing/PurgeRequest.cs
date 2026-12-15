namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>A request to purge one prepared image.</summary>
/// <param name="ImageId">The image.</param>
/// <param name="NowUtc">The current instant, from the caller's <see cref="TimeProvider"/>.</param>
/// <param name="Retention">The retention period (<c>PreparedImageRetentionDays</c>); not negative.</param>
public sealed record PurgeRequest(Guid ImageId, DateTimeOffset NowUtc, TimeSpan Retention);
