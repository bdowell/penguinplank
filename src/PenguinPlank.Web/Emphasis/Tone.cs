namespace PenguinPlank.Web.Emphasis;

/// <summary>Visual emphasis level shared by status badges and highlighted values.</summary>
public enum Tone
{
    /// <summary>No emphasis; informational state that needs no attention.</summary>
    Neutral,

    /// <summary>In progress or worth noticing.</summary>
    Info,

    /// <summary>Complete or correct.</summary>
    Success,

    /// <summary>Needs attention soon.</summary>
    Warning,

    /// <summary>Wrong or blocking; needs attention now.</summary>
    Danger,
}
