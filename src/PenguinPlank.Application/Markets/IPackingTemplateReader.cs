using PenguinPlank.Application.Common;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>Reads packing templates as Application read models. No <c>IQueryable</c> or entity crosses this boundary.</summary>
public interface IPackingTemplateReader
{
    /// <summary>Lists templates ordered by name, with a page of results and a total count.</summary>
    /// <param name="page">The paging intent.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page.</returns>
    Task<Page<PackingTemplateView>> ListAsync(PageRequest page, CancellationToken cancellationToken);

    /// <summary>Gets one template with its items.</summary>
    /// <param name="templateId">The template identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The template, or <see langword="null"/> when it does not exist.</returns>
    Task<PackingTemplateView?> GetAsync(Guid templateId, CancellationToken cancellationToken);
}

/// <summary>One item of a packing template as read by a client.</summary>
public sealed record PackingItemView
{
    /// <summary>The item identifier.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>The item kind.</summary>
    public required PackingItemKind Kind { get; init; }

    /// <summary>The referenced ProductVariant or EventEquipment, or <see langword="null"/> for a Consumable.</summary>
    public Guid? ReferenceId { get; init; }

    /// <summary>
    /// What to show for the item: the Consumable's name, the variant's name or SKU, or the equipment name.
    /// <see langword="null"/> when the referenced record no longer exists.
    /// </summary>
    public string? Label { get; init; }

    /// <summary>The planned whole-unit quantity.</summary>
    public required int PlannedQuantity { get; init; }

    /// <summary>The packing instructions, if any.</summary>
    public string? Instructions { get; init; }
}

/// <summary>A packing template as read by a client.</summary>
public sealed record PackingTemplateView
{
    /// <summary>The template identifier.</summary>
    public required Guid TemplateId { get; init; }

    /// <summary>The template name.</summary>
    public required string Name { get; init; }

    /// <summary>The description, if any.</summary>
    public string? Description { get; init; }

    /// <summary>Whether the template can still be copied onto an Event.</summary>
    public required bool IsActive { get; init; }

    /// <summary>The items ordered by kind, then label. Empty in a list page.</summary>
    public required IReadOnlyList<PackingItemView> Items { get; init; }

    /// <summary>The number of items on the template.</summary>
    public required int ItemCount { get; init; }

    /// <summary>The creation instant.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The quoted strong ETag of the row version.</summary>
    public required string ETagToken { get; init; }
}
