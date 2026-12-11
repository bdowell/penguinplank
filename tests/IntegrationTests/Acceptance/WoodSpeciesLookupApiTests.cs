using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Acceptance tests for the staff-readable wood species lookup <c>GET /api/v1/wood-species</c>
/// (shop-floor-ui-enhancements requirements 2.9 to 2.12 and 11.5), run against real SQL Server.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class WoodSpeciesLookupApiTests(AcceptanceApiFactory factory)
{
    private const string Route = "/api/v1/wood-species";

    private static readonly string[] s_forbiddenFragments = ["price", "cost", "supplier", "margin"];

    [Fact]
    public async Task GetWoodSpecies_Owner_ReturnsSeededSpeciesAsync()
    {
        string prefix = NewPrefix();
        Guid activeId = await SeedAsync($"{prefix}-Walnut", isActive: true, price: null);
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);

        using HttpResponseMessage response = await owner.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        IReadOnlyList<WoodSpeciesNameResponse> list = await ReadListAsync(response);
        WoodSpeciesNameResponse species = Assert.Single(list, item => item.Id == activeId);
        Assert.Equal($"{prefix}-Walnut", species.Name);
        Assert.False(species.IsArchived);
    }

    [Fact]
    public async Task GetWoodSpecies_Staff_ReturnsSameListAsOwnerAsync()
    {
        string prefix = NewPrefix();
        Guid id = await SeedAsync($"{prefix}-Maple", isActive: true, price: 7.5m);
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");

        using HttpResponseMessage ownerResponse = await owner.GetAsync(Route);
        using HttpResponseMessage staffResponse = await staff.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, staffResponse.StatusCode);
        IReadOnlyList<WoodSpeciesNameResponse> ownerList = await ReadListAsync(ownerResponse);
        IReadOnlyList<WoodSpeciesNameResponse> staffList = await ReadListAsync(staffResponse);
        Assert.Contains(staffList, item => item.Id == id);
        Assert.Equal(ownerList.Select(item => item.Id), staffList.Select(item => item.Id));
    }

    [Fact]
    public async Task GetWoodSpecies_Anonymous_IsRejectedAsync()
    {
        using HttpClient anonymous = factory.CreateClient();

        using HttpResponseMessage response = await anonymous.GetAsync(Route);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetWoodSpecies_ArchivedSpecies_IsIncludedAsArchivedAsync()
    {
        string prefix = NewPrefix();
        Guid archivedId = await SeedAsync($"{prefix}-Cherry", isActive: false, price: null);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");

        using HttpResponseMessage response = await staff.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        WoodSpeciesNameResponse archived = Assert.Single(await ReadListAsync(response), item => item.Id == archivedId);
        Assert.True(archived.IsArchived);
    }

    [Fact]
    public async Task GetWoodSpecies_PricedSpecies_ExposesNoPriceCostSupplierOrMarginAsync()
    {
        string prefix = NewPrefix();
        const decimal price = 12345.6789m;
        await SeedAsync($"{prefix}-Oak", isActive: true, price: price);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");

        using HttpResponseMessage response = await staff.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(json);
        List<string> propertyNames = [];
        CollectPropertyNames(document.RootElement, propertyNames);
        Assert.Contains("name", propertyNames, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            propertyNames,
            name => s_forbiddenFragments.Any(fragment => name.Contains(fragment, StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain("12345", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetWoodSpecies_Species_AreOrderedByNameAsync()
    {
        string prefix = NewPrefix();
        await SeedAsync($"{prefix}-C", isActive: true, price: null);
        await SeedAsync($"{prefix}-A", isActive: false, price: null);
        await SeedAsync($"{prefix}-B", isActive: true, price: null);
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);

        using HttpResponseMessage response = await owner.GetAsync(Route);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        IReadOnlyList<WoodSpeciesNameResponse> list = await ReadListAsync(response);
        string[] mine = [.. list.Where(item => item.Name.StartsWith(prefix, StringComparison.Ordinal)).Select(item => item.Name)];
        Assert.Equal([$"{prefix}-A", $"{prefix}-B", $"{prefix}-C"], mine);
    }

    private static string NewPrefix() => $"Lookup{Guid.NewGuid():N}";

    private static async Task<IReadOnlyList<WoodSpeciesNameResponse>> ReadListAsync(HttpResponseMessage response)
    {
        IReadOnlyList<WoodSpeciesNameResponse>? list = await response.Content.ReadFromJsonAsync<IReadOnlyList<WoodSpeciesNameResponse>>();
        return list ?? throw new InvalidOperationException("The wood species response body was empty.");
    }

    private static void CollectPropertyNames(JsonElement element, List<string> names)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    names.Add(property.Name);
                    CollectPropertyNames(property.Value, names);
                }

                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    CollectPropertyNames(item, names);
                }

                break;
        }
    }

    private async Task<Guid> SeedAsync(string name, bool isActive, decimal? price)
    {
        await using PenguinPlankDbContext context = factory.CreateContext();
        var species = new WoodSpecies { Id = Guid.NewGuid(), Name = name, ActiveFlag = isActive, PricePerBoardFoot = price };
        context.WoodSpecies.Add(species);
        await context.SaveChangesAsync();
        return species.Id;
    }
}
