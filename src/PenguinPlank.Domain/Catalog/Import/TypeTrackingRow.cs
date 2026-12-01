namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>One row of the per-Type tracking table the Owner confirms before apply.</summary>
/// <param name="TypeKey">The normalized type key (see <see cref="TypeTrackingSuggestion"/>).</param>
/// <param name="DisplayType">The type text as it first appeared in the file.</param>
/// <param name="VariantCount">The number of Create rows of this type.</param>
/// <param name="Suggested">The suggested tracking mode.</param>
public sealed record TypeTrackingRow(string TypeKey, string DisplayType, int VariantCount, TrackingMode Suggested);
