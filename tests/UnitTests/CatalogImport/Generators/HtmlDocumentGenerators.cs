using CsCheck;
using PenguinPlank.UnitTests.Catalog.Import;

namespace UnitTests.CatalogImport.Generators;

/// <summary>
/// Generators for HTML documents with the expected plain text. This reuses <see cref="HtmlTreeGenerator"/> (the tree
/// model) and <see cref="HtmlModelRenderer"/> (the model renderer) from the Property 10 tests rather than duplicating
/// them.
/// </summary>
public static class HtmlDocumentGenerators
{
    /// <summary>Gets a generator of HTML documents paired with the text <c>HtmlToPlainText</c> must produce.</summary>
    /// <returns>The generator.</returns>
    public static Gen<HtmlDocumentCase> Document()
    {
        return HtmlTreeGenerator.Document()
            .Select(fragment => new HtmlDocumentCase(fragment.Source, HtmlModelRenderer.Render(fragment.Tokens)));
    }
}
