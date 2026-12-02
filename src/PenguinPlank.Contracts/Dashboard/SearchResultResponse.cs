namespace PenguinPlank.Contracts.Dashboard;

/// <summary>
/// One hit of <c>GET /api/v1/search</c>. The shape has no fee, cost, price, or note field, so Staff and Owner receive
/// the same fields.
/// </summary>
public sealed record SearchResultResponse
{
    /// <summary>The record kind: <c>Product</c>, <c>Variant</c>, <c>Piece</c>, or <c>Event</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The record id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The primary text.</summary>
    public required string Title { get; init; }

    /// <summary>The secondary text, if any.</summary>
    public string? Subtitle { get; init; }

    /// <summary>The API path of the record.</summary>
    public required string Link { get; init; }
}
