namespace PenguinPlank.Web.Catalog.Import;

/// <summary>One labelled number in a count grid.</summary>
/// <param name="Label">The text that names the count.</param>
/// <param name="Value">The count.</param>
/// <param name="Tone">An optional style hint: "create", "update", "warning", or "error". The label always carries the meaning.</param>
public sealed record ImportCountItem(string Label, int Value, string? Tone = null);
