using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.Catalog.UseCases;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Catalog.Persistence;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for editing a piece through the real <see cref="EfPieceEditStore"/> and
/// <see cref="UpdatePieceUseCase"/> against an isolated SQL Server database built from the actual
/// migrations (requirements R01 §1.3, §1.8; A4 §6.5, §6.6).
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class PieceEditPersistenceTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_now = new(2025, 1, 15, 0, 0, 0, TimeSpan.Zero);

    private readonly SqlServerDatabaseFixture _fixture;

    public PieceEditPersistenceTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task UpdatePiece_CurrentVersion_PersistsEditAndAdvancesVersionAsync()
    {
        Guid pieceId = await InsertPieceAsync(active: true);
        string eTag = await ReadETagAsync(pieceId);

        Result result = await ExecuteAsync(pieceId, eTag, finish: "Hand-rubbed oil", length: 12.5m);

        Assert.True(result.IsSuccess);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.AsNoTracking().SingleAsync(piece => piece.Id == pieceId);
        Assert.Equal("Hand-rubbed oil", stored.Finish);
        Assert.Equal(12.5m, stored.Length);
        Assert.Equal("in", stored.DimensionUnit);
        Assert.Equal("Walnut and maple", stored.Story);
        Assert.StartsWith("SERIAL-", stored.PieceCode, StringComparison.Ordinal);
        Assert.NotEqual(eTag, ETag.Encode(stored.RowVersion));
    }

    [Fact]
    public async Task UpdatePiece_StaleVersion_IsRejectedAndDoesNotOverwriteAsync()
    {
        Guid pieceId = await InsertPieceAsync(active: true);
        string staleETag = await ReadETagAsync(pieceId);
        await using (PenguinPlankDbContext concurrent = _fixture.CreateContext())
        {
            ProductPiece tracked = await concurrent.ProductPieces.SingleAsync(piece => piece.Id == pieceId);
            tracked.Finish = "Winner";
            await concurrent.SaveChangesAsync();
        }

        Result result = await ExecuteAsync(pieceId, staleETag, finish: "Loser", length: null);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.AsNoTracking().SingleAsync(piece => piece.Id == pieceId);
        Assert.Equal("Winner", stored.Finish);
    }

    [Fact]
    public async Task UpdatePiece_ArchivedPiece_IsRejectedAndLeavesRecordUnchangedAsync()
    {
        Guid pieceId = await InsertPieceAsync(active: false);
        string eTag = await ReadETagAsync(pieceId);

        Result result = await ExecuteAsync(pieceId, eTag, finish: "Changed", length: null);

        Assert.True(result.IsFailure);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        ProductPiece stored = await verify.ProductPieces.AsNoTracking().SingleAsync(piece => piece.Id == pieceId);
        Assert.Equal("Original", stored.Finish);
    }

    private async Task<Result> ExecuteAsync(Guid pieceId, string eTag, string? finish, decimal? length)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var useCase = new UpdatePieceUseCase(
            new EfPieceEditStore(context, new EfConcurrentUpdateExecutor(context)),
            new EfAuditSink(context),
            new FixedClock(s_now));

        return await useCase.ExecuteAsync(
            new UpdatePieceRequest
            {
                PieceId = pieceId,
                ExpectedVersion = eTag,
                Finish = finish,
                Story = "Walnut and maple",
                Dimensions = length is null ? null : new Dimensions { Length = length, Unit = "in" },
            },
            s_owner,
            CancellationToken.None);
    }

    private async Task<string> ReadETagAsync(Guid pieceId)
    {
        await using PenguinPlankDbContext read = _fixture.CreateContext();
        ProductPiece loaded = await read.ProductPieces.AsNoTracking().SingleAsync(piece => piece.Id == pieceId);
        return ETag.Encode(loaded.RowVersion);
    }

    private async Task<Guid> InsertPieceAsync(bool active)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var product = new Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PublicationState.Draft,
            ActiveFlag = true,
        };
        var variant = new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            TrackingMode = TrackingMode.Serialized,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        var piece = new ProductPiece
        {
            Id = Guid.NewGuid(),
            VariantId = variant.Id,
            PieceCode = $"SERIAL-{Guid.NewGuid():N}",
            Finish = "Original",
            ActiveFlag = active,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        context.ProductPieces.Add(piece);
        await context.SaveChangesAsync();
        return piece.Id;
    }

    private sealed class FixedClock : TimeProvider
    {
        private readonly DateTimeOffset _instant;

        public FixedClock(DateTimeOffset instant)
        {
            _instant = instant;
        }

        public override DateTimeOffset GetUtcNow() => _instant;
    }
}
