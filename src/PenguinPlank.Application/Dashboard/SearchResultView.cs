namespace PenguinPlank.Application.Dashboard;

/// <summary>The kind of record a search result points at. The numeric order is the stable result order.</summary>
public enum SearchResultKind
{
    /// <summary>A catalog product, matched by name.</summary>
    Product = 0,

    /// <summary>A product variant, matched by SKU.</summary>
    Variant = 1,

    /// <summary>A serialized piece, matched by piece code.</summary>
    Piece = 2,

    /// <summary>A market Event, matched by name.</summary>
    Event = 3,
}

/// <summary>
/// One search hit. It carries only fields both roles may see: no Event fee, note, cost, or price is ever selected.
/// </summary>
public sealed record SearchResultView
{
    /// <summary>The kind of record.</summary>
    public required SearchResultKind Kind { get; init; }

    /// <summary>The record id.</summary>
    public required Guid Id { get; init; }

    /// <summary>The primary text: product or Event name, SKU, or piece code.</summary>
    public required string Title { get; init; }

    /// <summary>Secondary text: a variant's product name, a piece's SKU, an Event's venue, or a product's category.</summary>
    public string? Subtitle { get; init; }
}
