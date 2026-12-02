namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// One item of a packing template in the request body of <c>POST /api/v1/packing-templates</c>.
/// </summary>
public sealed record PackingTemplateItemContract
{
    /// <summary>The item kind: <c>Product</c>, <c>Consumable</c> or <c>Equipment</c>. Required.</summary>
    public string? Kind { get; init; }

    /// <summary>
    /// The product variant id of a <c>Product</c> item, or the reusable equipment id of an <c>Equipment</c> item.
    /// Required for those kinds and not allowed for a <c>Consumable</c>.
    /// </summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>The supply name of a <c>Consumable</c> item, for example "Gift bags". Required for that kind.</summary>
    public string? DisplayName { get; init; }

    /// <summary>The whole-unit quantity to pack. Required, at least 1.</summary>
    public int? PlannedQuantity { get; init; }

    /// <summary>Optional packing instructions.</summary>
    public string? Instructions { get; init; }
}

/// <summary>
/// The request body for creating a packing template with <c>POST /api/v1/packing-templates</c>. The request needs an
/// <c>Idempotency-Key</c> header, which does not travel in the body.
/// </summary>
public sealed record PackingTemplateContract
{
    /// <summary>The template name. Required.</summary>
    public string? Name { get; init; }

    /// <summary>An optional description.</summary>
    public string? Description { get; init; }

    /// <summary>The template items. At least one is required.</summary>
    public IReadOnlyList<PackingTemplateItemContract?>? Items { get; init; }
}
