namespace PenguinPlank.Domain.Catalog.Import;

/// <summary>The row counts the Owner saw and confirmed when requesting apply.</summary>
/// <param name="ExpectedCreateRows">The number of selected Create rows.</param>
/// <param name="ExpectedUpdateRows">The number of selected Update rows.</param>
public sealed record ApplyExpectation(int ExpectedCreateRows, int ExpectedUpdateRows);
