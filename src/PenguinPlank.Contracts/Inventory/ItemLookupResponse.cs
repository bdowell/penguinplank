using System.Text.Json.Serialization;

namespace PenguinPlank.Contracts.Inventory;

/// <summary>On-hand quantity at one Location in an item lookup.</summary>
public sealed record LookupLocationQuantityResponse
{
    /// <summary>The Location identifier.</summary>
    public required Guid LocationId { get; init; }

    /// <summary>The Location display name.</summary>
    public required string LocationName { get; init; }

    /// <summary>The whole on-hand quantity.</summary>
    public required int Quantity { get; init; }
}

/// <summary>
/// The transport shape of an item lookup. When <see cref="Found"/> is <see langword="false"/> every other
/// field is empty. It carries no cost fields.
/// </summary>
public sealed record ItemLookupResponse
{
    /// <summary><see langword="true"/> when the code matched an item; <see langword="false"/> is the not-found indication.</summary>
    public required bool Found { get; init; }

    /// <summary>What matched: <c>Sku</c>, <c>Barcode</c>, or <c>PieceCode</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MatchKind { get; init; }

    /// <summary>The matched variant.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? VariantId { get; init; }

    /// <summary>The variant SKU.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Sku { get; init; }

    /// <summary>The variant barcode.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Barcode { get; init; }

    /// <summary>The variant display name.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? VariantName { get; init; }

    /// <summary>The matched piece.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? PieceId { get; init; }

    /// <summary>The matched piece code.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PieceCode { get; init; }

    /// <summary>Whether the matched record is archived.</summary>
    public bool IsArchived { get; init; }

    /// <summary>The on-hand quantity by Location.</summary>
    public IReadOnlyList<LookupLocationQuantityResponse> OnHand { get; init; } = [];
}
