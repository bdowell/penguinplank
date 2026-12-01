namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The Owner confirmed a tracking mode for one Shopify type.</summary>
/// <param name="TypeKey">The normalized type key from the Type table row.</param>
/// <param name="TrackingMode">"Serialized" or "Quantity".</param>
public sealed record ImportTypeChoice(string TypeKey, string TrackingMode);
