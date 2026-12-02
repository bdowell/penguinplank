using PenguinPlank.Application.Common;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// The filter and paging intent for listing <see cref="InventoryBalanceView"/> read models
/// (requirement 2.12).
/// </summary>
/// <remarks>Null filter members mean "no restriction". No persistence type crosses the boundary (coding-standards §2, §3).</remarks>
public sealed record InventoryBalanceQuery
{
    /// <summary>Restricts results to one variant, when supplied.</summary>
    public Guid? VariantId { get; init; }

    /// <summary>Restricts results to one Location, when supplied.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The paging and stable-sort intent. Defaults to the first page at the default size.</summary>
    public PageRequest Page { get; init; } = PageRequest.Default;
}
