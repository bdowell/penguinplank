namespace PenguinPlank.Application.Marketing.Publishing;

/// <summary>The Meta login route that produced the connection. Stored as the member name; the numeric values are pinned.</summary>
public enum MetaRoute
{
    /// <summary>The Instagram API with Facebook Login route (provisional).</summary>
    FacebookLogin = 0,

    /// <summary>The Instagram API with Instagram Login route (a candidate).</summary>
    InstagramLogin = 1,
}
