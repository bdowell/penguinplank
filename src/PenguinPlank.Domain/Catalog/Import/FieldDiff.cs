namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>One channel-owned field whose imported value differs from the catalog value.</summary>
/// <param name="Field">One of <c>Name</c>, <c>Category</c>, <c>PublicDescription</c>, <c>RetailPrice</c>, <c>Barcode</c>.</param>
/// <param name="Before">The current catalog value, or <see langword="null"/> when empty.</param>
/// <param name="After">The value the import would write, or <see langword="null"/> when it would be empty.</param>
public sealed record FieldDiff(string Field, string? Before, string? After);
