namespace PenguinPlank.Contracts.Wholesale;

/// <summary>One imported order line and its reviewed catalog mapping. <c>ProductDescription</c> is the matched product name and its wood, such as "Bread Board — Cherry".</summary>
public sealed record FaireOrderLineResponse(Guid Id, string? Sku, string Description, int Quantity, decimal UnitPrice, Guid? VariantId, string? VariantLabel, string ETag, string? ProductDescription = null);

/// <summary>An imported Faire order.</summary>
public sealed record FaireOrderResponse(Guid Id, string OrderNumber, DateOnly OrderDate, DateOnly ShipDate, IReadOnlyList<FaireOrderLineResponse> Lines);

/// <summary>A reviewed product variant selection.</summary>
public sealed record FaireLineMappingContract(Guid VariantId);

/// <summary>An imported order identity.</summary>
public sealed record FaireImportResponse(Guid Id);
