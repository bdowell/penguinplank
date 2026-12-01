using PenguinPlank.Domain.Catalog;

namespace UnitTests.CatalogImport.Support;

/// <summary>A product in the <see cref="InMemoryImportCatalog"/>, including the fields the import must never change.</summary>
public sealed record ModelProduct(
    Guid ProductId,
    string Name,
    string? Category,
    string? PublicDescription,
    string? InternalNotes,
    PublicationState PublicationState,
    bool IsArchived);
