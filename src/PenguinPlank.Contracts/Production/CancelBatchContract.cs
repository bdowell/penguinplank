namespace PenguinPlank.Contracts.Production;

/// <summary>The request body for canceling a production batch. The batch version travels in the <c>If-Match</c> header.</summary>
public sealed record CancelBatchContract
{
    /// <summary>Why the batch is canceled. Required.</summary>
    public string? Reason { get; init; }
}
