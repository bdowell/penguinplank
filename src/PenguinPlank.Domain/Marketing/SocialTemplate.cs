namespace PenguinPlank.Domain.Marketing;

/// <summary>The fixed caption template a <see cref="SocialDraft"/> was filled from. Stored as the member name.</summary>
public enum SocialTemplate
{
    /// <summary>Announces an event appearance.</summary>
    MarketAnnouncement = 0,

    /// <summary>Announces a product restock, or a product spotlight when stock is not confirmed.</summary>
    ProductRestock = 1,

    /// <summary>Shows work in progress in the workshop.</summary>
    BehindTheScenes = 2,
}
