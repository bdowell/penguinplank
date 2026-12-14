namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Which of the two occurrences of a repeated (fall-back) wall-clock time the Owner means.</summary>
public enum AmbiguousOccurrence
{
    /// <summary>The earlier instant, before the clocks go back (daylight offset). The pre-selected default.</summary>
    First = 0,

    /// <summary>The later instant, after the clocks go back (standard offset).</summary>
    Second = 1,
}
