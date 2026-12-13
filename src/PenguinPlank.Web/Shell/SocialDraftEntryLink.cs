namespace PenguinPlank.Web.Shell;

/// <summary>
/// Builds the "Create social draft" link from a source page to the create page, using the route and query
/// contract <c>marketing/content-planner/new?sourceType=&amp;sourceId=</c>.
/// </summary>
public static class SocialDraftEntryLink
{
    /// <summary>The visible text of every entry point.</summary>
    public const string Label = "Create social draft";

    /// <summary>Builds the link for an event.</summary>
    /// <param name="eventId">The event id.</param>
    /// <returns>A relative URL.</returns>
    public static string ForEvent(Guid eventId) => For("Event", eventId);

    /// <summary>Builds the link for a product.</summary>
    /// <param name="productId">The product id.</param>
    /// <returns>A relative URL.</returns>
    public static string ForProduct(Guid productId) => For("Product", productId);

    /// <summary>Builds the link for a variant.</summary>
    /// <param name="variantId">The variant id.</param>
    /// <returns>A relative URL.</returns>
    public static string ForVariant(Guid variantId) => For("Variant", variantId);

    /// <summary>Builds the link for a workshop batch.</summary>
    /// <param name="batchId">The batch id.</param>
    /// <returns>A relative URL.</returns>
    public static string ForBatch(Guid batchId) => For("Batch", batchId);

    private static string For(string sourceType, Guid sourceId) =>
        $"{NavigationCatalog.ContentPlannerRoute}/new?sourceType={sourceType}&sourceId={sourceId:D}";
}
