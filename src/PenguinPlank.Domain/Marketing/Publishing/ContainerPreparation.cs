namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Whether an Instagram media container may be prepared at a given instant.</summary>
public enum ContainerPreparation
{
    /// <summary>The platform has no container step (Facebook).</summary>
    NotApplicable = 0,

    /// <summary>Instagram, but the instant is outside the preparation window.</summary>
    NotInWindow = 1,

    /// <summary>Instagram and inside the preparation window. This never implies publication eligibility.</summary>
    Eligible = 2,
}
