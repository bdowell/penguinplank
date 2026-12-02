namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The request body for an Owner correcting the stage of a batch line or sublot. The current row version
/// travels as the <c>If-Match</c> header.
/// </summary>
public sealed record StageCorrectionContract
{
    /// <summary>The stage the line really is at. It must be part of the batch's workflow.</summary>
    public Guid? TargetStageId { get; init; }

    /// <summary>Why the correction is needed. Required.</summary>
    public string? Reason { get; init; }
}
