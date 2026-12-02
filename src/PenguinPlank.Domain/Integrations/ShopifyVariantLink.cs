using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Integrations;

/// <summary>
/// Links a local product variant to its Shopify variant and inventory item for one connection, so a repeat
/// sync updates the same records instead of creating duplicates.
/// </summary>
/// <remarks>
/// Both Shopify identifiers are Shopify global ids (for example <c>gid://shopify/ProductVariant/1</c>). A
/// Shopify variant and a local variant each appear at most once per connection.
/// </remarks>
public class ShopifyVariantLink : Entity
{
    /// <summary>The Shopify connection the link belongs to.</summary>
    public Guid ConnectionId { get; set; }

    /// <summary>The linked local variant.</summary>
    public Guid VariantId { get; set; }

    /// <summary>The Shopify variant global id.</summary>
    public string ShopifyVariantId { get; set; } = string.Empty;

    /// <summary>The Shopify inventory item global id of the variant.</summary>
    public string ShopifyInventoryItemId { get; set; } = string.Empty;
}
