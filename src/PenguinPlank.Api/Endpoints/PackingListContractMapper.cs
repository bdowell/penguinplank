using PenguinPlank.Application.Markets;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Maps a Packing_List read model to its response through an explicit field allowlist. The mapper is pure.</summary>
public static class PackingListContractMapper
{
    /// <summary>Maps the list to its response.</summary>
    /// <param name="view">The read model.</param>
    /// <returns>The response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static PackingListResponse ToResponse(PackingListView view)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        return new PackingListResponse
        {
            EventId = view.EventId,
            EventName = view.EventName,
            Products = LinesOf(view, PackingItemKind.Product),
            Consumables = LinesOf(view, PackingItemKind.Consumable),
            Equipment = LinesOf(view, PackingItemKind.Equipment),
            ShortageCount = view.ShortageCount,
            MissingEquipmentCount = view.MissingEquipmentCount,
            UnfinishedProductCount = view.UnfinishedProductCount,
        };
    }

    private static PackingListLineResponse[] LinesOf(PackingListView view, PackingItemKind kind) =>
        [
            .. view.Groups
                .Where(group => group.Kind == kind)
                .SelectMany(group => group.Lines)
                .Select(line => new PackingListLineResponse
                {
                    ItemId = line.ItemId,
                    Kind = PackingItemKindNames.ToStored(line.Kind),
                    ReferenceId = line.ReferenceId,
                    Label = line.Label,
                    Instructions = line.Instructions,
                    PlannedQuantity = line.PlannedQuantity,
                    AllocatedQuantity = line.AllocatedQuantity,
                    PackedQuantity = line.PackedQuantity,
                    IsChecked = line.IsChecked,
                    ShortageQuantity = line.ShortageQuantity,
                    IsMissingEquipment = line.IsMissingEquipment,
                    IsUnfinishedProduct = line.IsUnfinishedProduct,
                }),
        ];
}
