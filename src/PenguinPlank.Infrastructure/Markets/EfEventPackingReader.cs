using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IEventPackingReader"/>: a parameterized, no-tracking read of an Event's
/// packing lines labelled with the name of the record each references.
/// </summary>
/// <remarks>
/// Products, Consumables and Equipment come back as distinct kinds in a stable order. Equipment and Consumable lines
/// are read from the same table but never involve an <c>InventoryBalance</c>. It captures the scoped context, so it
/// is registered scoped.
/// </remarks>
public sealed class EfEventPackingReader : IEventPackingReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfEventPackingReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EventPackingItemView>?> ListAsync(Guid eventId, CancellationToken cancellationToken)
    {
        bool exists = await _dbContext.Events
            .AsNoTracking()
            .AnyAsync(candidate => candidate.Id == eventId, cancellationToken)
            .ConfigureAwait(false);
        if (!exists)
        {
            return null;
        }

        List<EventPackingItem> items = await _dbContext.EventPackingItems
            .AsNoTracking()
            .Where(item => item.EventId == eventId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        PackingReferenceLabels labels = await PackingReferenceLabels
            .LoadAsync(_dbContext, items.Select(item => (item.ReferenceType, item.ReferenceId)), cancellationToken)
            .ConfigureAwait(false);

        return
        [
            .. items
                .Select(item =>
                {
                    PackingItemKind kind = PackingItemKindNames.TryParse(item.ReferenceType, out PackingItemKind parsed)
                        ? parsed
                        : PackingItemKind.Product;
                    return new EventPackingItemView
                    {
                        ItemId = item.Id,
                        Kind = kind,
                        ReferenceId = item.ReferenceId,
                        Label = labels.LabelFor(kind, item.ReferenceId, item.DisplayName),
                        PlannedQuantity = item.PlannedQuantity,
                        ActualQuantity = item.ActualQuantity,
                        IsChecked = item.IsChecked,
                        AllocationId = item.AllocationId,
                        Instructions = item.Instructions,
                        ETagToken = ETag.Encode(item.RowVersion),
                    };
                })
                .OrderBy(view => view.Kind)
                .ThenBy(view => view.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(view => view.ItemId),
        ];
    }
}
