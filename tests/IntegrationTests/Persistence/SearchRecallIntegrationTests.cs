using CsCheck;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Dashboard;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Dashboard;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Dashboard;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Persistence;
/// <summary>
/// Property 57 (requirement 13.6) on real SQL Server: a search term drawn from the SKU, piece code, product name, or
/// Event name of a stored record, including terms that contain LIKE metacharacters, finds that record through the real
/// <see cref="EfSearchReader"/>. Each iteration stores fresh rows and the iteration count keeps the total number of
/// stored rows below one page, so a hit is looked up on the first page.
/// </summary>
public sealed class SearchRecallIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private const int Iterations = 25;
    private static readonly Gen<char> s_genCharacter = Gen.OneOf(
        Gen.Char.AlphaNumeric,
        Gen.Const('-'),
        Gen.Const('%'),
        Gen.Const('_'),
        Gen.Const('['),
        Gen.Const(']'),
        Gen.Const('\\'));

    private readonly SqlServerDatabaseFixture _fixture;

    public SearchRecallIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SearchAsync_AnyTermDrawnFromARecordsOwnSearchableField_FindsThatRecordAsync()
    {
        await Gen.Select(
            Gen.String[s_genCharacter, 1, 24],
            Gen.String[s_genCharacter, 1, 24],
            Gen.String[s_genCharacter, 1, 24],
            Gen.String[s_genCharacter, 1, 24],
            Gen.Int[0, 3],
            Gen.Int[0, 1000],
            Gen.Int[1, 1000]).SampleAsync(
            async sample =>
            {
                (string productText, string skuText, string pieceText, string eventText, int fieldIndex, int startDraw, int lengthDraw) = sample;
                string token = $"zq{Guid.NewGuid():N}";
                var product = new Product
                {
                    Id = Guid.NewGuid(),
                    Name = $"{token} {productText}",
                    PublicationState = PublicationState.Draft,
                    ActiveFlag = true,
                };
                var variant = new ProductVariant
                {
                    Id = Guid.NewGuid(),
                    ProductId = product.Id,
                    Sku = $"{token}-{skuText}",
                    Name = "Large",
                    TrackingMode = TrackingMode.Serialized,
                    UnitOfMeasure = "each",
                    ActiveFlag = true,
                };
                var piece = new ProductPiece
                {
                    Id = Guid.NewGuid(),
                    VariantId = variant.Id,
                    PieceCode = $"{token}-{pieceText}",
                    PublicationState = PublicationState.Draft,
                };
                var market = new Event
                {
                    Id = Guid.NewGuid(),
                    Name = $"{token} {eventText}",
                    Venue = "Pier 39",
                    Timezone = "America/Los_Angeles",
                    StartDate = DateTimeOffset.UtcNow.AddDays(5),
                    EndDate = DateTimeOffset.UtcNow.AddDays(5).AddHours(8),
                };
                await using (PenguinPlankDbContext writer = _fixture.CreateContext())
                {
                    writer.Products.Add(product);
                    writer.ProductVariants.Add(variant);
                    writer.ProductPieces.Add(piece);
                    writer.Events.Add(market);
                    await writer.SaveChangesAsync();
                }

                (string field, Guid expectedId, SearchResultKind kind) = fieldIndex switch
                {
                    0 => (product.Name, product.Id, SearchResultKind.Product),
                    1 => (variant.Sku, variant.Id, SearchResultKind.Variant),
                    2 => (piece.PieceCode!, piece.Id, SearchResultKind.Piece),
                    _ => (market.Name, market.Id, SearchResultKind.Event),
                };
                int start = startDraw % field.Length;
                int length = 1 + (lengthDraw % (field.Length - start));
                Result<string> term = SearchTermPolicy.Normalize(field.Substring(start, length));
                if (term.IsFailure)
                {
                    return;
                }

                await using PenguinPlankDbContext reader = _fixture.CreateContext();
                Page<SearchResultView> page = await new EfSearchReader(reader).SearchAsync(
                    term.Value,
                    new PageRequest(1, PageRequest.MaximumPageSize),
                    CancellationToken.None);
                Assert.Contains(page.Items, item => item.Id == expectedId && item.Kind == kind);
                Assert.True(page.TotalCount >= 1);
            },
            iter: Iterations);
    }
}
