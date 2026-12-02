namespace PenguinPlank.Contracts.Production;

/// <summary>
/// The request body for splitting a batch line into sublots. The line's current row version travels as the
/// <c>If-Match</c> header.
/// </summary>
public sealed record SplitLineContract
{
    /// <summary>The sublot quantities. They must be positive whole numbers that add up to the line quantity.</summary>
    public IReadOnlyList<int?>? Quantities { get; init; }
}
