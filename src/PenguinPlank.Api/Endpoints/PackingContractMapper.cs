using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps packing Contracts DTOs to Application requests, and Application views to responses, through explicit field
/// allowlists. The mapper is pure and performs no I/O (coding-standards §1).
/// </summary>
public static class PackingContractMapper
{
    /// <summary>Maps a template body to the raw template inputs.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The draft handed to the template policy.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static PackingTemplateDraft ToDraft(PackingTemplateContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new PackingTemplateDraft(
            contract.Name,
            contract.Description,
            contract.Items is null
                ? null
                : [.. contract.Items.Select(item => item is null
                    ? null
                    : new PackingTemplateItemDraft(
                        item.Kind,
                        item.ReferenceId,
                        item.DisplayName,
                        item.PlannedQuantity,
                        item.Instructions))]);
    }

    /// <summary>Maps a template read model to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static PackingTemplateResponse ToResponse(PackingTemplateView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new PackingTemplateResponse
        {
            TemplateId = view.TemplateId,
            Name = view.Name,
            Description = view.Description,
            IsActive = view.IsActive,
            ItemCount = view.ItemCount,
            Items =
            [
                .. view.Items.Select(item => new PackingTemplateItemResponse
                {
                    ItemId = item.ItemId,
                    Kind = PackingItemKindNames.ToStored(item.Kind),
                    ReferenceId = item.ReferenceId,
                    Label = item.Label,
                    PlannedQuantity = item.PlannedQuantity,
                    Instructions = item.Instructions,
                }),
            ],
            CreatedAtUtc = view.CreatedAtUtc,
            ETag = view.ETagToken,
        };
    }

    /// <summary>Groups an Event's packing lines by kind into the response.</summary>
    /// <param name="eventId">The Event the lines belong to.</param>
    /// <param name="items">The lines.</param>
    /// <returns>The response with products, consumables and equipment as separate lists.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="items"/> is <see langword="null"/>.</exception>
    public static EventPackingItemsResponse ToResponse(System.Guid eventId, IReadOnlyList<EventPackingItemView> items)
    {
        System.ArgumentNullException.ThrowIfNull(items);

        return new EventPackingItemsResponse
        {
            EventId = eventId,
            Products = OfKind(items, PackingItemKind.Product),
            Consumables = OfKind(items, PackingItemKind.Consumable),
            Equipment = OfKind(items, PackingItemKind.Equipment),
        };
    }

    private static EventPackingItemResponse[] OfKind(IReadOnlyList<EventPackingItemView> items, PackingItemKind kind) =>
        [
            .. items.Where(item => item.Kind == kind).Select(item => new EventPackingItemResponse
            {
                ItemId = item.ItemId,
                Kind = PackingItemKindNames.ToStored(item.Kind),
                ReferenceId = item.ReferenceId,
                Label = item.Label,
                PlannedQuantity = item.PlannedQuantity,
                ActualQuantity = item.ActualQuantity,
                IsChecked = item.IsChecked,
                AllocationId = item.AllocationId,
                Instructions = item.Instructions,
                ETag = item.ETagToken,
            }),
        ];
}
