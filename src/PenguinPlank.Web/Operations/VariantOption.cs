namespace PenguinPlank.Web.Operations;

/// <summary>A variant an Owner can put on a new production batch.</summary>
/// <param name="VariantId">The variant id.</param>
/// <param name="Label">The SKU and name shown to the user.</param>
public sealed record VariantOption(Guid VariantId, string Label);
