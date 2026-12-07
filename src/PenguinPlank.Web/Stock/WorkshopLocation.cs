using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Web.Api;

namespace PenguinPlank.Web.Stock;

/// <summary>
/// Loads the Workshop Location for forms that move stock. The business holds stock only at the workshop, so the forms
/// send it without asking for a location.
/// </summary>
public static class WorkshopLocation
{
    /// <summary>Loads the Workshop Location identifier as form text.</summary>
    /// <param name="client">The inventory API client.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The identifier text, or <see langword="null"/> when it could not be loaded.</returns>
    public static async Task<string?> LoadAsync(IInventoryApiClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ApiResult<WorkshopLocationResponse> result = await client.GetWorkshopLocationAsync(cancellationToken);
        return result.Value is { } workshop ? workshop.LocationId.ToString("D") : null;
    }
}
