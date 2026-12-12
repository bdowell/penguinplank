using PenguinPlank.Contracts.Catalog;

namespace PenguinPlank.Web.Catalog;

/// <summary>The variants of one product shown under a header when grouping is on.</summary>
/// <param name="ProductId">The owning product's identifier, also the stable group key.</param>
/// <param name="Name">The header text: the product name, or <see cref="VariantGrouping.UnknownProduct"/>.</param>
/// <param name="Variants">The group's variants in input order.</param>
public sealed record VariantGroup(Guid ProductId, string Name, IReadOnlyList<VariantResponse> Variants);
