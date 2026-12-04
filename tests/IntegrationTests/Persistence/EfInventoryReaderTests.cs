using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Domain.Markets;
using PenguinPlank.Infrastructure.Inventory;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests for <see cref="EfInventoryReader"/> against real SQL Server and the actual migrations.
/// The class uses its own database because it leaves stock rows behind.
/// </summary>
public sealed class EfInventoryReaderTests : IClassFixture<SqlServerDatabaseFixture>
{
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly DateTimeOffset s_baseDate = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly SqlServerDatabaseFixture _fixture;

    public EfInventoryReaderTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task ListBalancesAsync_FilterByVariantAndLocation_ReturnsMatchingBalanceWithCountAsync()
    {
        Guid locationA = await InsertLocationAsync();
        Guid locationB = await InsertLocationAsync();
        Guid variant = Guid.NewGuid();
        await InsertBalanceAsync(variant, locationA, 3);
        await InsertBalanceAsync(variant, locationB, 4);
        await InsertBalanceAsync(Guid.NewGuid(), locationA, 9);

        Result<Page<InventoryBalanceView>> byVariant = await ListBalancesAsync(
            new InventoryBalanceQuery { VariantId = variant }, s_owner);
        Result<Page<InventoryBalanceView>> byBoth = await ListBalancesAsync(
            new InventoryBalanceQuery { VariantId = variant, LocationId = locationB }, s_owner);

        Assert.Equal(2, byVariant.Value.TotalCount);
        InventoryBalanceView single = Assert.Single(byBoth.Value.Items);
        Assert.Equal(4, single.Quantity);
        Assert.Equal(locationB, single.LocationId);
        Assert.False(string.IsNullOrEmpty(single.ETagToken));
    }

    [Fact]
    public async Task ListBalancesAsync_Staff_HidesCostFieldsAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = Guid.NewGuid();
        await InsertBalanceAsync(variant, location, 2, unitCost: 5.25m, totalCost: 10.50m);
        var query = new InventoryBalanceQuery { VariantId = variant };

        InventoryBalanceView staffView = Assert.Single((await ListBalancesAsync(query, s_staff)).Value.Items);
        InventoryBalanceView ownerView = Assert.Single((await ListBalancesAsync(query, s_owner)).Value.Items);

        Assert.Null(staffView.UnitCost);
        Assert.Null(staffView.TotalCost);
        Assert.Equal(5.25m, ownerView.UnitCost);
        Assert.Equal(10.50m, ownerView.TotalCost);
    }

    [Fact]
    public async Task GetAvailableQuantityAsync_UsesWorkshopStockLessActiveAllocationsAsync()
    {
        Guid variant = await InsertVariantAsync();
        Guid otherWorkshop = await InsertLocationAsync();
        Guid eventId = await InsertEventAsync();
        await InsertBalanceAsync(variant, PhaseBReferenceData.WorkshopLocationId, 10);
        await InsertBalanceAsync(variant, otherWorkshop, 50);
        await InsertBalanceAsync(variant, PhaseBReferenceData.QuarantineLocationId, 100);
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            context.InventoryAllocations.AddRange(
                new InventoryAllocation
                {
                    Id = Guid.NewGuid(),
                    EventId = eventId,
                    VariantId = variant,
                    AllocatedQuantity = 4,
                    FulfilledQuantity = 1,
                    State = AllocationState.Reserved,
                },
                new InventoryAllocation
                {
                    Id = Guid.NewGuid(),
                    EventId = eventId,
                    VariantId = variant,
                    AllocatedQuantity = 20,
                    State = AllocationState.Released,
                });
            await context.SaveChangesAsync();
        }

        await using PenguinPlankDbContext readContext = _fixture.CreateContext();
        Result<int> result = await new EfInventoryReader(readContext)
            .GetAvailableQuantityAsync(variant, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(7, result.Value);
    }

    [Fact]
    public async Task ListBalancesAsync_Paging_UsesStableOrderDefaultAndMaximumSizeAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid[] variants = [.. Enumerable.Range(0, 5).Select(_ => Guid.NewGuid())];
        foreach (Guid variant in variants)
        {
            await InsertBalanceAsync(variant, location, 1);
        }

        var firstQuery = new InventoryBalanceQuery { LocationId = location, Page = new PageRequest(1, 2) };
        var secondQuery = new InventoryBalanceQuery { LocationId = location, Page = new PageRequest(2, 2) };
        var oversizeQuery = new InventoryBalanceQuery { LocationId = location, Page = new PageRequest(1, 5000) };
        var defaultQuery = new InventoryBalanceQuery { LocationId = location, Page = new PageRequest(1) };

        Page<InventoryBalanceView> first = (await ListBalancesAsync(firstQuery, s_owner)).Value;
        Page<InventoryBalanceView> second = (await ListBalancesAsync(secondQuery, s_owner)).Value;
        Page<InventoryBalanceView> oversize = (await ListBalancesAsync(oversizeQuery, s_owner)).Value;
        Page<InventoryBalanceView> defaulted = (await ListBalancesAsync(defaultQuery, s_owner)).Value;

        Assert.Equal(5, first.TotalCount);
        Assert.Equal(4, first.Items.Concat(second.Items).Select(item => item.VariantId).Distinct().Count());
        Assert.Equal(
            oversize.Items.Take(4).Select(item => item.VariantId),
            first.Items.Concat(second.Items).Select(item => item.VariantId));
        Assert.All(oversize.Items, item => Assert.Contains(item.VariantId, variants));
        Assert.Equal(PageRequest.MaximumPageSize, oversize.PageSize);
        Assert.Equal(PageRequest.DefaultPageSize, defaulted.PageSize);
    }

    [Fact]
    public async Task ListMovementsAsync_Filters_ReturnOnlyMatchingMovementsAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid otherLocation = await InsertLocationAsync();
        Guid variant = Guid.NewGuid();
        Guid receipt = await InsertMovementAsync(MovementType.Receipt, null, location, s_baseDate, (variant, 5, 1m));
        Guid damage = await InsertMovementAsync(MovementType.Damage, location, null, s_baseDate.AddDays(2), (variant, 1, 1m));
        await InsertMovementAsync(MovementType.Receipt, null, otherLocation, s_baseDate, (Guid.NewGuid(), 7, 1m));

        Page<InventoryMovementView> byVariant = await ListMovementsAsync(new InventoryMovementQuery { VariantId = variant });
        Page<InventoryMovementView> byType = await ListMovementsAsync(
            new InventoryMovementQuery { LocationId = location, MovementType = MovementType.Damage });
        Page<InventoryMovementView> byDate = await ListMovementsAsync(new InventoryMovementQuery
        {
            LocationId = location,
            FromDate = s_baseDate.AddDays(1),
            ToDate = s_baseDate.AddDays(3),
        });
        Page<InventoryMovementView> upperBoundExclusive = await ListMovementsAsync(new InventoryMovementQuery
        {
            LocationId = location,
            ToDate = s_baseDate.AddDays(2),
        });

        Assert.Equal(2, byVariant.TotalCount);
        Assert.Equal(damage, Assert.Single(byType.Items).MovementId);
        Assert.Equal(damage, Assert.Single(byDate.Items).MovementId);
        Assert.Equal(receipt, Assert.Single(upperBoundExclusive.Items).MovementId);
    }

    [Fact]
    public async Task ListMovementsAsync_SortsByDateThenIdAndIncludesLinesAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = Guid.NewGuid();
        Guid later = await InsertMovementAsync(MovementType.Receipt, null, location, s_baseDate.AddDays(1), (variant, 2, 3m), (variant, 4, 3m));
        Guid earlier = await InsertMovementAsync(MovementType.Receipt, null, location, s_baseDate, (variant, 1, 3m));

        Page<InventoryMovementView> ascending = await ListMovementsAsync(new InventoryMovementQuery { LocationId = location });
        Page<InventoryMovementView> descending = await ListMovementsAsync(new InventoryMovementQuery
        {
            LocationId = location,
            Page = new PageRequest(1, null, null, SortDirection.Descending),
        });

        Assert.Equal([earlier, later], ascending.Items.Select(item => item.MovementId));
        Assert.Equal([later, earlier], descending.Items.Select(item => item.MovementId));
        Assert.Equal(2, ascending.Items[1].Lines.Count);
        Assert.Equal(MovementType.Receipt, ascending.Items[0].MovementType);
    }

    [Fact]
    public async Task ListMovementsAsync_Staff_HidesCarriedCostAsync()
    {
        Guid location = await InsertLocationAsync();
        Guid variant = Guid.NewGuid();
        await InsertMovementAsync(MovementType.Receipt, null, location, s_baseDate, (variant, 2, 7.5m));
        var query = new InventoryMovementQuery { VariantId = variant };

        Page<InventoryMovementView> staffPage = await ListMovementsAsync(query, s_staff);
        Page<InventoryMovementView> ownerPage = await ListMovementsAsync(query, s_owner);

        Assert.Null(staffPage.Items[0].Lines[0].CarriedCost);
        Assert.Equal(7.5m, ownerPage.Items[0].Lines[0].CarriedCost);
    }

    [Fact]
    public async Task ReplayBalanceAsync_AfterStockCommands_MatchesStoredBalanceAsync()
    {
        Guid source = await InsertLocationAsync();
        Guid destination = await InsertLocationAsync();
        Guid variant = await InsertVariantAsync();
        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            var service = new EfStockCommandService(
                context, new EfTransactionRunner(context), new GuidIdentifierGenerator(), TimeProvider.System);
            StockLineRequest Line(int quantity) => new() { VariantId = variant, Quantity = quantity };
            Assert.True((await service.ReceiveAsync(
                new ReceiveStockRequest { LocationId = source, Lines = [Line(10)] }, s_staff, CancellationToken.None)).IsSuccess);
            Assert.True((await service.TransferAsync(
                new TransferStockRequest { SourceLocationId = source, DestinationLocationId = destination, Lines = [Line(4)] },
                s_staff,
                CancellationToken.None)).IsSuccess);
            Assert.True((await service.AdjustAsync(
                new AdjustStockRequest { LocationId = source, VariantId = variant, SignedQuantity = -1, Reason = "Lost" },
                s_owner,
                CancellationToken.None)).IsSuccess);
        }

        Result<int> sourceReplay = await ReplayAsync(variant, source);
        Result<int> destinationReplay = await ReplayAsync(variant, destination);

        Assert.Equal(5, sourceReplay.Value);
        Assert.Equal(4, destinationReplay.Value);
        Assert.Equal(await ReadQuantityAsync(variant, source), sourceReplay.Value);
        Assert.Equal(await ReadQuantityAsync(variant, destination), destinationReplay.Value);
    }

    [Fact]
    public async Task ReplayBalanceAsync_NoLedgerLines_ReturnsZeroAsync()
    {
        Result<int> result = await ReplayAsync(Guid.NewGuid(), Guid.NewGuid());

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value);
    }

    [Fact]
    public async Task ReplayBalanceAsync_EmptyIdentifier_RejectsAsValidationAsync()
    {
        Result<int> result = await ReplayAsync(Guid.Empty, Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    private async Task<Result<Page<InventoryBalanceView>>> ListBalancesAsync(InventoryBalanceQuery query, ActorContext actor)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfInventoryReader(context).ListBalancesAsync(query, actor, CancellationToken.None);
    }

    private async Task<Page<InventoryMovementView>> ListMovementsAsync(InventoryMovementQuery query, ActorContext? actor = null)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        Result<Page<InventoryMovementView>> result =
            await new EfInventoryReader(context).ListMovementsAsync(query, actor ?? s_owner, CancellationToken.None);
        Assert.True(result.IsSuccess);
        return result.Value;
    }

    private async Task<Result<int>> ReplayAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await new EfInventoryReader(context).ReplayBalanceAsync(variantId, locationId, s_owner, CancellationToken.None);
    }

    private async Task<int> ReadQuantityAsync(Guid variantId, Guid locationId)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        return await context.InventoryBalances.AsNoTracking()
            .Where(balance => balance.VariantId == variantId && balance.LocationId == locationId)
            .Select(balance => balance.Quantity)
            .SingleOrDefaultAsync();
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
        var product = new PenguinPlank.Domain.Catalog.Product
        {
            Id = Guid.NewGuid(),
            Name = "Board",
            PublicationState = PenguinPlank.Domain.Catalog.PublicationState.Draft,
            ActiveFlag = true,
        };
        var variant = new PenguinPlank.Domain.Catalog.ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = $"SKU-{Guid.NewGuid():N}",
            TrackingMode = PenguinPlank.Domain.Catalog.TrackingMode.Quantity,
            UnitOfMeasure = "each",
            ActiveFlag = true,
        };
        context.Products.Add(product);
        context.ProductVariants.Add(variant);
        await context.SaveChangesAsync();
        return variant.Id;
    }

    private async Task<Guid> InsertEventAsync()
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var marketEvent = new Event
        {
            Id = Guid.NewGuid(),
            Name = "Available stock test",
            StartDate = s_baseDate,
            EndDate = s_baseDate.AddDays(1),
            Status = "Planned",
        };
        context.Events.Add(marketEvent);
        await context.SaveChangesAsync();
        return marketEvent.Id;
    }

    private async Task InsertBalanceAsync(Guid variantId, Guid locationId, int quantity, decimal unitCost = 0m, decimal totalCost = 0m)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        context.InventoryBalances.Add(new InventoryBalance
        {
            Id = Guid.NewGuid(),
            VariantId = variantId,
            LocationId = locationId,
            Quantity = quantity,
            UnitCost = unitCost,
            TotalCost = totalCost,
        });
        await context.SaveChangesAsync();
    }

    private async Task<Guid> InsertMovementAsync(
        MovementType type,
        Guid? sourceLocationId,
        Guid? destinationLocationId,
        DateTimeOffset movementDate,
        params (Guid VariantId, int Quantity, decimal CarriedCost)[] lines)
    {
        await using PenguinPlankDbContext context = _fixture.CreateContext();
        var movement = new InventoryMovement
        {
            Id = Guid.NewGuid(),
            MovementType = type.ToString(),
            MovementDate = movementDate,
            SourceLocationId = sourceLocationId,
            DestinationLocationId = destinationLocationId,
        };
        context.InventoryMovements.Add(movement);
        foreach ((Guid variantId, int quantity, decimal carriedCost) in lines)
        {
            context.InventoryMovementLines.Add(new InventoryMovementLine
            {
                Id = Guid.NewGuid(),
                InventoryMovementId = movement.Id,
                VariantId = variantId,
                Quantity = quantity,
                CarriedCost = carriedCost,
            });
        }

        await context.SaveChangesAsync();
        return movement.Id;
    }
}
