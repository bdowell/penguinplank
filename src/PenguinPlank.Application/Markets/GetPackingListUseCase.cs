using PenguinPlank.Domain.Markets;

namespace PenguinPlank.Application.Markets;

/// <summary>
/// Builds an Event's Packing_List (requirements 14.1 and 14.2): lines grouped by kind, in a stable order, with
/// shortages, missing Equipment and unfinished products flagged by <see cref="PackingListGrouper"/>.
/// </summary>
/// <remarks>The view carries no fee, cost, margin or profit value, so it is safe for Staff and Owner alike.</remarks>
public sealed class GetPackingListUseCase
{
    private readonly IPackingListReader _reader;

    /// <summary>Creates the use case with its reader.</summary>
    /// <param name="reader">Reads the packing facts.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="reader"/> is <see langword="null"/>.</exception>
    public GetPackingListUseCase(IPackingListReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        _reader = reader;
    }

    /// <summary>Builds the Packing_List of an Event.</summary>
    /// <param name="eventId">The Event identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The list, or <see langword="null"/> when the Event does not exist.</returns>
    public async Task<PackingListView?> GetAsync(Guid eventId, CancellationToken cancellationToken)
    {
        PackingListSource? source = await _reader.GetSourceAsync(eventId, cancellationToken).ConfigureAwait(false);
        return source is null ? null : Build(source);
    }

    /// <summary>Groups and flags the source lines.</summary>
    /// <param name="source">The stored facts.</param>
    /// <returns>The Packing_List.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is <see langword="null"/>.</exception>
    public static PackingListView Build(PackingListSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        // The grouper keeps input order, so order the lines by label and then id for a stable printout.
        PackingListSourceLine[] ordered =
        [
            .. source.Lines
                .OrderBy(line => line.Label ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(line => line.Input.PackingItemId),
        ];
        Dictionary<Guid, PackingListSourceLine> byId = ordered.ToDictionary(line => line.Input.PackingItemId);

        IReadOnlyList<PackingListGroup> groups = PackingListGrouper.Group(ordered.Select(line => line.Input));
        PackingListGroupView[] groupViews =
        [
            .. groups.Select(group => new PackingListGroupView
            {
                Kind = group.Kind,
                Lines =
                [
                    .. group.Lines.Select(line =>
                    {
                        PackingListSourceLine detail = byId[line.Line.PackingItemId];
                        return new PackingListLineView
                        {
                            ItemId = line.Line.PackingItemId,
                            Kind = line.Line.Kind,
                            ReferenceId = detail.ReferenceId,
                            Label = detail.Label,
                            Instructions = detail.Instructions,
                            PlannedQuantity = line.Line.PlannedQuantity,
                            AllocatedQuantity = line.Line.AllocatedQuantity,
                            PackedQuantity = line.Line.PackedQuantity,
                            IsChecked = line.Line.IsChecked,
                            ShortageQuantity = line.ShortageQuantity,
                            IsMissingEquipment = line.IsMissingEquipment,
                            IsUnfinishedProduct = line.IsUnfinishedProduct,
                        };
                    }),
                ],
            }),
        ];

        PackingListLineView[] all = [.. groupViews.SelectMany(group => group.Lines)];
        return new PackingListView
        {
            EventId = source.EventId,
            EventName = source.EventName,
            Groups = groupViews,
            ShortageCount = all.Count(line => line.ShortageQuantity > 0),
            MissingEquipmentCount = all.Count(line => line.IsMissingEquipment),
            UnfinishedProductCount = all.Count(line => line.IsUnfinishedProduct),
        };
    }
}
