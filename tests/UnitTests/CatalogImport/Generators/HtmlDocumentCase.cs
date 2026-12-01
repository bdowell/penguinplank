namespace UnitTests.CatalogImport.Generators;

/// <summary>A generated HTML document and the plain text the model renderer expects from it.</summary>
/// <param name="Source">The HTML.</param>
/// <param name="ExpectedText">The expected plain text.</param>
public sealed record HtmlDocumentCase(string Source, string ExpectedText);
