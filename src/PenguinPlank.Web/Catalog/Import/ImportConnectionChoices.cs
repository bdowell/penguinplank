using PenguinPlank.Contracts.Integrations;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>Picks the connections the import page offers.</summary>
public static class ImportConnectionChoices
{
    /// <summary>The platform name an import connection must have.</summary>
    public const string ShopifyPlatform = "Shopify";

    /// <summary>The message shown when no Shopify connection exists.</summary>
    public const string NoShopifyConnectionMessage =
        "A Shopify connection must be set up first. Add a Shopify connection under Integrations, then return to this page to upload a file.";

    /// <summary>Keeps only Shopify connections, ordered by account name.</summary>
    /// <param name="connections">All connections the server returned.</param>
    /// <returns>The Shopify connections.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="connections"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<ConnectionResponse> ShopifyOnly(IEnumerable<ConnectionResponse> connections)
    {
        ArgumentNullException.ThrowIfNull(connections);
        return
        [
            .. connections
                .Where(connection => string.Equals(connection.Platform, ShopifyPlatform, StringComparison.OrdinalIgnoreCase))
                .OrderBy(connection => connection.Account, StringComparer.OrdinalIgnoreCase),
        ];
    }
}
