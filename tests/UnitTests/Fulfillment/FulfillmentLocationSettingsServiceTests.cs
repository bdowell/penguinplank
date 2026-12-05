using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Fulfillment;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.UnitTests.Fulfillment;

public sealed class FulfillmentLocationSettingsServiceTests
{
    [Fact]
    public async Task StaffCannotReadOrChangeSelectionsAsync()
    {
        var store = new Store();
        var service = new FulfillmentLocationSettingsService(store);
        var staff = new ActorContext(Guid.NewGuid(), Role.Staff);
        var read = await service.ListAsync(staff, CancellationToken.None);
        Result write = await service.SetAsync(Guid.NewGuid(), true, ETag.Encode(new byte[8]), staff, CancellationToken.None);
        Assert.Equal(ErrorCode.Forbidden, read.Error.Code);
        Assert.Equal(ErrorCode.Forbidden, write.Error.Code);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task InvalidVersionIsRejectedBeforeStoreAsync()
    {
        var store = new Store();
        var service = new FulfillmentLocationSettingsService(store);
        Result result = await service.SetAsync(Guid.NewGuid(), true, "bad", new ActorContext(Guid.NewGuid(), Role.Owner), CancellationToken.None);
        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Equal(0, store.Calls);
    }

    private sealed class Store : IFulfillmentLocationSettings
    {
        public int Calls { get; private set; }
        public Task<IReadOnlyList<FulfillmentLocationSetting>> ListAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<FulfillmentLocationSetting>>([]);
        }

        public Task<Result> SetAsync(Guid id, bool enabled, byte[] version, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Result.Success());
        }
    }
}
