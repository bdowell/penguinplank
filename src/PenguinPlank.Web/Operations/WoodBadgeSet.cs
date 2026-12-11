namespace PenguinPlank.Web.Operations;

/// <summary>The badges to show for a variant and how many more exist.</summary>
/// <param name="Visible">The badges to display, in order.</param>
/// <param name="OverflowCount">The number of badges not displayed.</param>
public sealed record WoodBadgeSet(IReadOnlyList<WoodBadge> Visible, int OverflowCount);
