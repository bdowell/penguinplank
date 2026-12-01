namespace PenguinPlank.Application.CatalogImport;

/// <summary>
/// The narrow view of an integration connection that the catalog import needs: which platform and account
/// its mappings belong to. It carries no credential and offers no way to change the connection.
/// </summary>
/// <param name="Id">The connection identifier.</param>
/// <param name="Platform">The external platform, such as Shopify.</param>
/// <param name="Account">The external account or shop.</param>
public sealed record ImportConnection(Guid Id, string Platform, string Account);
