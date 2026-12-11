namespace PenguinPlank.Web.Emphasis;

/// <summary>Text and tone for one status badge.</summary>
/// <param name="Text">The visible badge text.</param>
/// <param name="Tone">The emphasis level that picks the badge colour.</param>
public sealed record StatusBadgeModel(string Text, Tone Tone);
