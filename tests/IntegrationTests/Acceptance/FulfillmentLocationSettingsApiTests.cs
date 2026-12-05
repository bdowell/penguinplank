using System.Net;
using System.Net.Http.Json;
using PenguinPlank.Contracts.Fulfillment;
using PenguinPlank.Domain.Inventory;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

[Collection(AcceptanceApiTestGroup.Name)]
public sealed class FulfillmentLocationSettingsApiTests(AcceptanceApiFactory factory)
{
    private const string Route = "/api/v1/fulfillment/locations";

    [Fact]
    public async Task Selection_RequiresOwnerCsrfAndCurrentVersionAsync()
    {
        Guid locationId = Guid.NewGuid();
        await using (PenguinPlankDbContext context = factory.CreateContext())
        {
            context.Locations.Add(new Location
            {
                Id = locationId,
                LocationCode = $"LOC-{locationId:N}",
                Name = "Fulfillment API test",
                Type = LocationType.Workshop,
            });
            await context.SaveChangesAsync();
        }

        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");
        var choices = await owner.GetFromJsonAsync<List<FulfillmentLocationSettingResponse>>(Route);
        FulfillmentLocationSettingResponse location = Assert.Single(choices!, item => item.Id == locationId);
        Assert.False(location.Enabled);
        using HttpResponseMessage forbiddenRead = await staff.GetAsync(Route);
        using HttpResponseMessage forbiddenWrite = await SetAsync(staff, locationId, true, location.ETag);
        using HttpResponseMessage noCsrf = await SetAsync(owner, locationId, true, location.ETag, csrf: false);
        using HttpResponseMessage missingVersion = await SetAsync(owner, locationId, true, null);
        using HttpResponseMessage missingSelection = await SetAsync(owner, locationId, null, location.ETag);
        using HttpResponseMessage updated = await SetAsync(owner, locationId, true, location.ETag);
        using HttpResponseMessage stale = await SetAsync(owner, locationId, false, location.ETag);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenRead.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenWrite.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingVersion.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missingSelection.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        choices = await owner.GetFromJsonAsync<List<FulfillmentLocationSettingResponse>>(Route);
        Assert.True(Assert.Single(choices!, item => item.Id == locationId).Enabled);
    }

    private static async Task<HttpResponseMessage> SetAsync(HttpClient client, Guid id, bool? enabled, string? version, bool csrf = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{Route}/{id:D}")
        {
            Content = JsonContent.Create(new SetFulfillmentLocationContract(enabled)),
        };
        if (csrf)
        {
            request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        }

        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", version);
        }

        return await client.SendAsync(request);
    }
}
