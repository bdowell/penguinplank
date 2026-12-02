namespace PenguinPlank.Contracts.Markets;

/// <summary>One item of a packing template in a response.</summary>
public sealed record PackingTemplateItemResponse
{
    /// <summary>The item identifier.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The item kind: <c>Product</c>, <c>Consumable</c> or <c>Equipment</c>.</summary>
    public required string Kind { get; init; }

    /// <summary>The referenced product variant or equipment id; absent for a Consumable.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>The Consumable's name, or the current name of the referenced variant or equipment.</summary>
    public string? Label { get; init; }

    /// <summary>The planned whole-unit quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The packing instructions, if any.</summary>
    public string? Instructions { get; init; }
}

/// <summary>A packing template in a response. A list page carries <see cref="ItemCount"/> and no items.</summary>
public sealed record PackingTemplateResponse
{
    /// <summary>The template identifier.</summary>
    public required Guid TemplateId { get; init; }

    /// <summary>The template name.</summary>
    public required string Name { get; init; }

    /// <summary>The description, if any.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the template can still be copied onto an Event.</summary>
    public required bool IsActive { get; init; }

    /// <summary>The number of items on the template.</summary>
    public required int ItemCount { get; init; }

    /// <summary>The items ordered by kind, then label. Empty in a list page.</summary>
    public required IReadOnlyList<PackingTemplateItemResponse> Items { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The quoted strong ETag of the template's current version.</summary>
    public required string ETag { get; init; }
}
