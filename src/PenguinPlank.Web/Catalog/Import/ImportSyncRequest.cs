namespace PenguinPlank.Web.Catalog.Import;

/// <summary>A request from the panel to sync a connection from Shopify instead of uploading a file.</summary>
/// <param name="ConnectionId">The Shopify connection.</param>
/// <param name="UnitOfMeasure">The unit of measure for new variants.</param>
public sealed record ImportSyncRequest(Guid ConnectionId, string UnitOfMeasure);
