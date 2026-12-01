using PenguinPlank.Contracts.CatalogImport;

namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The Owner selected or deselected one Create or Update row.</summary>
/// <param name="Row">The row.</param>
/// <param name="IsSelected">The new selection.</param>
public sealed record ImportRowSelectionChange(ImportPreviewRowResponse Row, bool IsSelected);
