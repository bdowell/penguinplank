using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Domain.Dashboard;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Dashboard;

/// <summary>
/// The EF Core implementation of <see cref="ISearchReader"/>: one parameterized, no-tracking query that unions the
/// searchable record kinds, orders them stably, counts them, and pages them in SQL Server.
/// </summary>
/// <remarks>
/// <para>
/// The term is escaped by <see cref="SearchTermPolicy"/> and passed as a parameter to <c>LIKE ... ESCAPE '\'</c>, so
/// <c>%</c>, <c>_</c>, and <c>[</c> in user input match literally. Matching uses the column collation, which is case
/// insensitive for the application database.
/// </para>
/// <para>
/// The order is kind, then title, then id, which is total and therefore stable across pages. Only name, SKU, piece
/// code, category, and venue columns are selected; no Event fee, note, price, or cost column is read. The reader
/// captures the scoped context, so it is registered scoped.
/// </para>
/// </remarks>
public sealed class EfSearchReader : ISearchReader
{
    private readonly PenguinPlankDbContext _dbContext;

    /// <summary>Creates the reader over the scoped context.</summary>
    /// <param name="dbContext">The scoped EF Core context.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public EfSearchReader(PenguinPlankDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<Page<SearchResultView>> SearchAsync(string term, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(term);
        ArgumentNullException.ThrowIfNull(page);

        PageRequest normalized = page.Normalize();
        string pattern = SearchTermPolicy.ToContainsPattern(term);
        const string escapeCharacter = SearchTermPolicy.EscapeCharacter;

        IQueryable<SearchRow> products = _dbContext.Products
            .AsNoTracking()
            .Where(product => EF.Functions.Like(product.Name, pattern, escapeCharacter))
            .Select(product => new SearchRow
            {
                KindOrder = (int)SearchResultKind.Product,
                Id = product.Id,
                Title = product.Name,
                Subtitle = product.Category,
            });

        IQueryable<SearchRow> variants = _dbContext.ProductVariants
            .AsNoTracking()
            .Where(variant => EF.Functions.Like(variant.Sku, pattern, escapeCharacter))
            .Select(variant => new SearchRow
            {
                KindOrder = (int)SearchResultKind.Variant,
                Id = variant.Id,
                Title = variant.Sku,
                Subtitle = variant.Name,
            });

        IQueryable<SearchRow> pieces =
            from piece in _dbContext.ProductPieces.AsNoTracking()
            join variant in _dbContext.ProductVariants.AsNoTracking() on piece.VariantId equals variant.Id
            where piece.PieceCode != null && EF.Functions.Like(piece.PieceCode, pattern, escapeCharacter)
            select new SearchRow
            {
                KindOrder = (int)SearchResultKind.Piece,
                Id = piece.Id,
                // The query keeps only pieces with a code.
                Title = piece.PieceCode!,
                Subtitle = variant.Sku,
            };

        IQueryable<SearchRow> events = _dbContext.Events
            .AsNoTracking()
            .Where(candidate => EF.Functions.Like(candidate.Name, pattern, escapeCharacter))
            .Select(candidate => new SearchRow
            {
                KindOrder = (int)SearchResultKind.Event,
                Id = candidate.Id,
                Title = candidate.Name,
                Subtitle = candidate.Venue,
            });

        IQueryable<SearchRow> all = products.Concat(variants).Concat(pieces).Concat(events);

        int total = await all.CountAsync(cancellationToken).ConfigureAwait(false);
        List<SearchRow> rows = await all
            .OrderBy(row => row.KindOrder)
            .ThenBy(row => row.Title)
            .ThenBy(row => row.Id)
            .Skip(normalized.Skip)
            .Take(normalized.Take)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Page.Create(
            rows.Select(row => new SearchResultView
            {
                Kind = (SearchResultKind)row.KindOrder,
                Id = row.Id,
                Title = row.Title,
                Subtitle = row.Subtitle,
            }),
            total,
            normalized);
    }

    private sealed class SearchRow
    {
        public int KindOrder { get; init; }

        public Guid Id { get; init; }

        public string Title { get; init; } = string.Empty;

        public string? Subtitle { get; init; }
    }
}
