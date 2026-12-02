using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Markets;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Markets;

/// <summary>
/// The EF Core implementation of <see cref="IPackingTemplateReader"/>: parameterized, no-tracking queries that
/// materialize into Application read models, so no <c>IQueryable</c> or EF entity leaves the boundary.
/// </summary>
/// <remarks>
/// A list page carries each template's item count and no items. A single read carries the items, labelled with the
/// current name of the product variant or equipment they reference, ordered by kind, label and identifier. It
/// captures the scoped context, so it is registered scoped.
/// </remarks>
public sealed class EfPackingTemplateReader : IPackingTemplateReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfPackingTemplateReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);

        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<Page<PackingTemplateView>> ListAsync(PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);

        PageRequest normalized = page.Normalize();
        IQueryable<PackingTemplate> templates = _dbContext.PackingTemplates.AsNoTracking();

        long totalCount = await templates.LongCountAsync(cancellationToken).ConfigureAwait(false);

        List<TemplateRow> rows = await templates
            .OrderBy(template => template.Name)
            .ThenBy(template => template.Id)
            .Skip(normalized.Skip)
            .Take(normalized.Take)
            .Select(template => new TemplateRow
            {
                Id = template.Id,
                Name = template.Name,
                Description = template.Description,
                ActiveFlag = template.ActiveFlag,
                ItemCount = _dbContext.PackingTemplateItems.Count(item => item.PackingTemplateId == template.Id),
                CreatedAtUtc = template.CreatedAtUtc,
                RowVersion = template.RowVersion,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Page.Create(rows.Select(row => ToView(row, [])), totalCount, normalized);
    }

    /// <inheritdoc />
    public async Task<PackingTemplateView?> GetAsync(Guid templateId, CancellationToken cancellationToken)
    {
        TemplateRow? row = await _dbContext.PackingTemplates
            .AsNoTracking()
            .Where(template => template.Id == templateId)
            .Select(template => new TemplateRow
            {
                Id = template.Id,
                Name = template.Name,
                Description = template.Description,
                ActiveFlag = template.ActiveFlag,
                ItemCount = 0,
                CreatedAtUtc = template.CreatedAtUtc,
                RowVersion = template.RowVersion,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        List<PackingTemplateItem> items = await _dbContext.PackingTemplateItems
            .AsNoTracking()
            .Where(item => item.PackingTemplateId == templateId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        PackingReferenceLabels labels = await PackingReferenceLabels
            .LoadAsync(_dbContext, items.Select(item => (item.ReferenceType, item.ReferenceId)), cancellationToken)
            .ConfigureAwait(false);

        List<PackingItemView> views =
        [
            .. items
                .Select(item =>
                {
                    PackingItemKind kind = ParseKind(item.ReferenceType);
                    return new PackingItemView
                    {
                        ItemId = item.Id,
                        Kind = kind,
                        ReferenceId = item.ReferenceId,
                        Label = labels.LabelFor(kind, item.ReferenceId, item.DisplayName),
                        PlannedQuantity = item.PlannedQuantity,
                        Instructions = item.Instructions,
                    };
                })
                .OrderBy(view => view.Kind)
                .ThenBy(view => view.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(view => view.ItemId),
        ];

        return ToView(row with { ItemCount = views.Count }, views);
    }

    private static PackingItemKind ParseKind(string stored) =>
        PackingItemKindNames.TryParse(stored, out PackingItemKind kind) ? kind : PackingItemKind.Product;

    private static PackingTemplateView ToView(TemplateRow row, IReadOnlyList<PackingItemView> items) =>
        new()
        {
            TemplateId = row.Id,
            Name = row.Name,
            Description = row.Description,
            IsActive = row.ActiveFlag,
            Items = items,
            ItemCount = row.ItemCount,
            CreatedAtUtc = row.CreatedAtUtc,
            ETagToken = ETag.Encode(row.RowVersion),
        };

    private sealed record TemplateRow
    {
        public Guid Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public string? Description { get; init; }

        public bool ActiveFlag { get; init; }

        public int ItemCount { get; init; }

        public DateTimeOffset CreatedAtUtc { get; init; }

        public byte[] RowVersion { get; init; } = [];
    }
}
