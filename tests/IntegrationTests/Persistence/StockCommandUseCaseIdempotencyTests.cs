using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Auditing;
using PenguinPlank.Infrastructure.Idempotency;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="StockCommandUseCase"/> over the real <see cref="EfStockCommandService"/>,
/// <see cref="EfIdempotencyStore"/>, and audit interceptor on SQL Server: a retry with the same key and payload
/// has no second effect, a reused key with a changed payload is a conflict, and the movement is audited with the
/// actor (requirements 2.8, 2.9, 2.13, 15.3). The class uses its own database because it leaves stock rows behind.
/// </summary>
public sealed class StockCommandUseCaseIdempotencyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);

    private readonly SqlServerDatabaseFixture _fixture;

    public StockCommandUseCaseIdempotencyTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ReceiveAsync_RetryWithSameKeyAndPayload_AppliesOnceAndReplaysMovementAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync();
        string key = $"key-{Guid.NewGuid():N}";

        Result<Guid> first = await ReceiveAsync(key, location, variant, 5);
        Result<Guid> retry = await ReceiveAsync(key, location, variant, 5);

        Assert.True(first.IsSuccess);
        Assert.Equal(first.Value, retry.Value);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(5, await verify.InventoryBalances.Where(b => b.VariantId == variant && b.LocationId == location)
            .Select(b => b.Quantity).SingleAsync());
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(m => m.DestinationLocationId == location));
    }

    [Fact]
    public async Task ReceiveAsync_SameKeyChangedPayload_ReturnsConflictAndLeavesStockUnchangedAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync();
        string key = $"key-{Guid.NewGuid():N}";
        await ReceiveAsync(key, location, variant, 5);

        Result<Guid> conflict = await ReceiveAsync(key, location, variant, 9);

        Assert.Equal(ErrorCode.IdempotencyConflict, conflict.Error.Code);
        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.Equal(5, await verify.InventoryBalances.Where(b => b.VariantId == variant && b.LocationId == location)
            .Select(b => b.Quantity).SingleAsync());
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(m => m.DestinationLocationId == location));
    }

    [Fact]
    public async Task ReceiveAsync_Success_WritesAuditEntryForMovementWithActorAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync();

        Result<Guid> result = await ReceiveAsync($"key-{Guid.NewGuid():N}", location, variant, 2);

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        AuditEntry entry = await verify.AuditEntries.SingleAsync(e => e.EntityId == result.Value);
        Assert.Equal(s_staff.UserId, entry.ActorId);
        Assert.Equal(nameof(InventoryMovement), entry.EntityType);
    }

    private async Task<Result<Guid>> ReceiveAsync(string key, Guid locationId, Guid variantId, int quantity)
    {
        var accessor = new FixedActorAccessor(s_staff);
        DbContextOptions<PenguinPlankDbContext> options =
            new DbContextOptionsBuilder<PenguinPlankDbContext>()
                .UseSqlServer(_fixture.ConnectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(accessor, TimeProvider.System))
                .Options;

        await using var context = new PenguinPlankDbContext(options);
        var useCase = new StockCommandUseCase(
            new EfStockCommandService(context, new EfTransactionRunner(context), new GuidIdentifierGenerator(), TimeProvider.System),
            new IdempotencyPipeline(new EfIdempotencyStore(context, TimeProvider.System)));

        return await useCase.ReceiveAsync(
            new ReceiveStockRequest
            {
                LocationId = locationId,
                Lines = [new StockLineRequest { VariantId = variantId, Quantity = quantity }],
            },
            key,
            s_staff,
            CancellationToken.None);
    }

    private async Task<Guid> InsertLocationAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var location = new Location
        {
            Id = Guid.NewGuid(),
            LocationCode = $"LOC-{Guid.NewGuid():N}",
            Name = "Test location",
            Type = LocationType.Workshop,
        };
        context.Locations.Add(location);
        await context.SaveChangesAsync();
        return location.Id;
    }

    private async Task<Guid> InsertVariantAsync()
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
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private sealed class FixedActorAccessor : IActorContextAccessor
    {
        public FixedActorAccessor(ActorContext actor)
        {
            Current = actor;
        }

        public ActorContext? Current { get; private set; }

        public void SetCurrent(ActorContext actor)
        {
            ArgumentNullException.ThrowIfNull(actor);
            Current = actor;
        }
    }
}
