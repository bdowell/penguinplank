namespace PenguinPlank.Contracts.Production;

/// <summary>The state of a batch line or sublot after a stage change.</summary>
public sealed record LineProgressResponse
{
    /// <summary>The line identifier.</summary>
    public Guid LineId { get; init; }

    /// <summary>The stage the line is now at.</summary>
    public Guid CurrentStageId { get; init; }

    /// <summary>The earliest instant the line may leave the stage, or <see langword="null"/> when it has no wait.</summary>
    public DateTimeOffset? WaitUntilUtc { get; init; }

    /// <summary>The line's new row version, to send as <c>If-Match</c> on the next change.</summary>
    public string ETag { get; init; } = string.Empty;
}
