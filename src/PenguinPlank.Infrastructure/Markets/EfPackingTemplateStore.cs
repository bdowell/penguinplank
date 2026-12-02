using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IPackingTemplateStore"/>. It maps decided records onto
/// <see cref="PackingTemplate"/> and <see cref="PackingTemplateItem"/> rows and makes no business decision.
/// </summary>
/// <remarks>
/// A template and its items are added and saved together in one <c>SaveChanges</c>, which is one transaction, so a
/// failure leaves neither. Reference lookups read only the existence and active flag of ProductVariant and reusable
/// EventEquipment rows. The store never touches <c>InventoryBalances</c>. It captures the scoped context, so it is
/// registered scoped.
/// </remarks>
public sealed class EfPackingTemplateStore : IPackingTemplateStore
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the store over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfPackingTemplateStore(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<PackingReferenceFacts> GetReferenceFactsAsync(
        IReadOnlyCollection<Guid> variantIds,
        IReadOnlyCollection<Guid> equipmentIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        ArgumentNullException.ThrowIfNull(equipmentIds);

        Guid[] variants = [.. variantIds.Distinct()];
        Guid[] equipment = [.. equipmentIds.Distinct()];

        Dictionary<Guid, bool> variantActive = variants.Length == 0
            ? []
            : await _dbContext.ProductVariants
                .AsNoTracking()
                .Where(variant => variants.Contains(variant.Id))
                .ToDictionaryAsync(variant => variant.Id, variant => variant.ActiveFlag, cancellationToken)
                .ConfigureAwait(false);

        // Only a reusable catalog entry (no event) can be packed; a row bound to an event is an assignment.
        Dictionary<Guid, bool> equipmentActive = equipment.Length == 0
            ? []
            : await _dbContext.EventEquipment
                .AsNoTracking()
                .Where(item => equipment.Contains(item.Id) && item.EventId == null)
                .ToDictionaryAsync(item => item.Id, item => item.ActiveFlag, cancellationToken)
                .ConfigureAwait(false);

        return new PackingReferenceFacts(variantActive, equipmentActive);
    }

    /// <inheritdoc />
    public async Task CreateTemplateAsync(NewPackingTemplateRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        PackingTemplateDetails details = record.Details;
        if (record.ItemIds.Count != details.Items.Count)
        {
            throw new ArgumentException("There must be one identifier per template item.", nameof(record));
        }

        _dbContext.PackingTemplates.Add(new PackingTemplate
        {
            Id = record.TemplateId,
            Name = details.Name,
            Description = details.Description,
            ActiveFlag = true,
            CreatedAtUtc = record.CreatedAtUtc,
            UpdatedAtUtc = record.CreatedAtUtc,
        });

        for (int index = 0; index < details.Items.Count; index++)
        {
            PackingItemDetails item = details.Items[index];
            _dbContext.PackingTemplateItems.Add(new PackingTemplateItem
            {
                Id = record.ItemIds[index],
                PackingTemplateId = record.TemplateId,
                ReferenceType = PackingItemKindNames.ToStored(item.Kind),
                ReferenceId = item.ReferenceId,
                DisplayName = item.DisplayName,
                PlannedQuantity = item.PlannedQuantity,
                Instructions = item.Instructions,
                CreatedAtUtc = record.CreatedAtUtc,
                UpdatedAtUtc = record.CreatedAtUtc,
            });
        }

        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
