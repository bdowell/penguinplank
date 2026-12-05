using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.UnitTests.Fulfillment;

public sealed class WorkshopShopifyLocationServiceTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly Guid s_connection = Guid.NewGuid();
    private static readonly Guid s_oldShopifyLocation = Guid.NewGuid();
    private static readonly Guid s_variantA = Guid.NewGuid();
    private static readonly Guid s_variantB = Guid.NewGuid();

    [Fact]
    public async Task SetAsync_Owner_EmptiesRetiredLocationsThroughCorrectionsThenMapsAsync()
    {
        var store = new FakeStore { Balances = [new(s_oldShopifyLocation, s_variantA, 3), new(s_oldShopifyLocation, s_variantB, 2)] };
        var stock = new FakeStock();
        store.Stock = stock;
        var service = new WorkshopShopifyLocationService(store, stock);

        Result result = await service.SetAsync(s_connection, "gid://shopify/Location/1", s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal([(s_variantA, -3), (s_variantB, -2)], stock.Corrections.Select(item => (item.VariantId, item.SignedQuantity)));
        Assert.All(stock.Corrections, item => Assert.Equal(WorkshopShopifyLocationService.RetireReason, item.Reason));
        Assert.Equal(("gid://shopify/Location/1", true), (store.MappedLocation, store.MappedAfterCorrections));
    }

    [Fact]
    public async Task SetAsync_CorrectionFails_DoesNotChangeTheMappingAsync()
    {
        var store = new FakeStore { Balances = [new(s_oldShopifyLocation, s_variantA, 3)] };
        var service = new WorkshopShopifyLocationService(store, new FakeStock { Fail = true });

        Result result = await service.SetAsync(s_connection, "gid://shopify/Location/1", s_owner, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Null(store.MappedLocation);
    }

    [Fact]
    public async Task SetAsync_NothingLeftToRetire_StillMapsSoARetryFinishesTheJobAsync()
    {
        var store = new FakeStore();
        var stock = new FakeStock();

        Result result = await new WorkshopShopifyLocationService(store, stock).SetAsync(s_connection, "gid://shopify/Location/1", s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(stock.Corrections);
        Assert.Equal("gid://shopify/Location/1", store.MappedLocation);
    }

    [Fact]
    public async Task SetAsync_Staff_IsForbiddenAndChangesNothingAsync()
    {
        var store = new FakeStore { Balances = [new(s_oldShopifyLocation, s_variantA, 3)] };
        var stock = new FakeStock();

        Result result = await new WorkshopShopifyLocationService(store, stock)
            .SetAsync(s_connection, "gid://shopify/Location/1", new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(stock.Corrections);
        Assert.Null(store.MappedLocation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task SetAsync_NoLocationChosen_IsAValidationFailureAsync(string? location)
    {
        Result result = await new WorkshopShopifyLocationService(new FakeStore(), new FakeStock()).SetAsync(s_connection, location, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task ListAsync_Staff_IsForbiddenAsync()
    {
        Result<IReadOnlyList<ShopifyLocationChoice>> result = await new WorkshopShopifyLocationService(new FakeStore(), new FakeStock())
            .ListAsync(new ActorContext(Guid.NewGuid(), Role.Staff), CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
    }

    private sealed class FakeStore : IWorkshopShopifyLocationStore
    {
        public List<RetiredBalance> Balances { get; init; } = [];

        public string? MappedLocation { get; private set; }

        public bool MappedAfterCorrections { get; private set; }

        public FakeStock? Stock { get; set; }

        public Task<IReadOnlyList<ShopifyLocationChoice>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ShopifyLocationChoice>>([]);

        public Task<Result<IReadOnlyList<RetiredBalance>>> FindBalancesToRetireAsync(Guid connectionId, string shopifyLocationId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success<IReadOnlyList<RetiredBalance>>(Balances));

        public Task<Result> MapToWorkshopAsync(Guid connectionId, string shopifyLocationId, CancellationToken cancellationToken)
        {
            MappedLocation = shopifyLocationId;
            MappedAfterCorrections = Stock is not null && Stock.Corrections.Count == Balances.Count;
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class FakeStock : IStockCommandService
    {
        public bool Fail { get; init; }

        public List<CorrectionRequest> Corrections { get; } = [];

        public Task<Result<Guid>> RecordCorrectionAsync(CorrectionRequest request, ActorContext actor, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                return Task.FromResult(Result.Failure<Guid>(ErrorCode.Validation, "Rejected."));
            }

            Corrections.Add(request);
            return Task.FromResult(Result.Success(Guid.NewGuid()));
        }

        public Task<Result<Guid>> ReceiveAsync(ReceiveStockRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> TransferAsync(TransferStockRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> AdjustAsync(AdjustStockRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> RecordDamageOrDonationAsync(DamageOrDonationRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> RecordSaleMovementAsync(SaleMovementRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<Guid>> RecordReturnAsync(ReturnMovementRequest request, ActorContext actor, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
