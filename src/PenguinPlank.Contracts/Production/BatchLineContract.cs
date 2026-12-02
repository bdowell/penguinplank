namespace PenguinPlank.Contracts.Production;

/// <summary>One line of a batch creation request: a variant and a positive whole planned quantity.</summary>
public sealed record BatchLineContract
{
    /// <summary>The product variant to produce.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>The planned whole quantity.</summary>
    public int? Quantity { get; init; }
}
