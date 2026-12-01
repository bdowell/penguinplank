namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The Owner accepted or declined the SKU suggestion of one row.</summary>
/// <param name="RecordNumber">The one-based record number of the row.</param>
/// <param name="IsAccepted"><see langword="true"/> to accept the suggestion; <see langword="false"/> to decline it.</param>
public sealed record ImportSuggestionChange(int RecordNumber, bool IsAccepted);
