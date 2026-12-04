using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.IdentityAdministration.Administration;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.IdentityAdministration;
using PenguinPlank.Infrastructure.Persistence;
using PenguinPlank.Infrastructure.Persistence.Concurrency;

namespace IntegrationTests.Persistence;

public sealed class EfBusinessSettingsTests(SqlServerDatabaseFixture fixture) : IClassFixture<SqlServerDatabaseFixture>
{
    [Fact]
    public async Task MigrationAndUpdate_SeedDefaultsAndPreserveWasteForOlderClientsAsync()
    {
        await using PenguinPlankDbContext context = fixture.CreateContext();
        var store = new EfBusinessSettingsStore(context, new EfConcurrentUpdateExecutor(context));
        BusinessSettingsView initial = Assert.IsType<BusinessSettingsView>(await store.GetAsync(CancellationToken.None));
        Assert.Equal(0m, initial.DefaultRecipeWastePercent);

        var request = new UpdateBusinessSettingsRequest
        {
            Timezone = initial.Timezone,
            Currency = initial.Currency,
            DefaultDimensionUnit = initial.DefaultDimensionUnit,
            DefaultLaborRate = initial.DefaultLaborRate,
            DefaultOverheadRate = initial.DefaultOverheadRate,
            ImageSizeLimitBytes = initial.ImageSizeLimitBytes,
            VideoSizeLimitBytes = initial.VideoSizeLimitBytes,
            DefaultRecipeWastePercent = 17.5m,
            ExpectedVersion = initial.ETagToken,
        };
        Result<BusinessSettingsView> saved = await store.UpdateAsync(request, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.True(saved.IsSuccess);
        Assert.Equal(17.5m, saved.Value.DefaultRecipeWastePercent);

        Result<BusinessSettingsView> oldClient = await store.UpdateAsync(
            request with { DefaultRecipeWastePercent = null, ExpectedVersion = saved.Value.ETagToken, Currency = "CAD" },
            DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.True(oldClient.IsSuccess);
        Assert.Equal(17.5m, oldClient.Value.DefaultRecipeWastePercent);

        Result<BusinessSettingsView> stale = await store.UpdateAsync(request, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(ErrorCode.StaleVersion, stale.Error.Code);
        await using PenguinPlankDbContext verify = fixture.CreateContext();
        var stored = await verify.BusinessSettings.SingleAsync();
        Assert.Equal("CAD", stored.Currency);
        Assert.Equal(17.5m, stored.DefaultRecipeWastePercent);
    }
}
