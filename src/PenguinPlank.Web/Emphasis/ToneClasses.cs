namespace PenguinPlank.Web.Emphasis;

/// <summary>Maps a <see cref="Tone"/> to the Bootstrap classes that render it.</summary>
public static class ToneClasses
{
    /// <summary>Returns the badge colour classes for <paramref name="tone"/>.</summary>
    /// <param name="tone">The emphasis level.</param>
    /// <returns>Bootstrap classes to place after <c>badge</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The tone is not a defined value.</exception>
    public static string Badge(Tone tone)
    {
        return tone switch
        {
            Tone.Danger => "text-bg-danger",
            Tone.Warning => "text-bg-warning",
            Tone.Success => "text-bg-success",
            Tone.Info => "text-bg-info",
            Tone.Neutral => "text-bg-light border",
            _ => throw new ArgumentOutOfRangeException(nameof(tone), tone, "Unknown tone."),
        };
    }
}
