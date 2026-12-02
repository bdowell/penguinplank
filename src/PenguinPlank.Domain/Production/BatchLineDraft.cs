namespace PenguinPlank.Domain.Production;

/// <summary>One line of a batch creation request as an Owner submitted it.</summary>
/// <param name="VariantId">The variant to produce.</param>
/// <param name="Quantity">The planned whole quantity.</param>
public sealed record BatchLineDraft(Guid? VariantId, int? Quantity);
