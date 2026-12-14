namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Everything <see cref="ApprovalReadiness.Check"/> needs. All values are explicit; nothing is read from a clock or store.</summary>
public sealed record ApprovalReadinessRequest
{
    /// <summary>Gets the destination platform.</summary>
    public required PublishingPlatform Platform { get; init; }

    /// <summary>Gets the number of photos chosen for the draft.</summary>
    public required int PhotoCount { get; init; }

    /// <summary>Gets the final caption for the platform.</summary>
    public required string Caption { get; init; }

    /// <summary>Gets the platform caption limits.</summary>
    public required CaptionLimits CaptionLimits { get; init; }

    /// <summary>Gets the planned publication instant.</summary>
    public required DateTimeOffset PlannedAtUtc { get; init; }

    /// <summary>Gets the current instant.</summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>Gets the minimum lead between now and the planned time.</summary>
    public required TimeSpan MinimumLead { get; init; }

    /// <summary>Gets the draft's source type.</summary>
    public required SocialSourceType SourceType { get; init; }

    /// <summary>Gets the Owner-chosen intent, or <see langword="null"/> when none was chosen.</summary>
    public PostIntent? PostIntent { get; init; }

    /// <summary>Gets the event instants, or <see langword="null"/> when the source has no event.</summary>
    public EventInstants? EventInstants { get; init; }

    /// <summary>Gets the draft's current warning codes.</summary>
    public required IReadOnlyCollection<SocialWarningCode> CurrentWarningCodes { get; init; }

    /// <summary>Gets the warning codes the Owner acknowledged.</summary>
    public required IReadOnlyCollection<SocialWarningCode> AcknowledgedWarningCodes { get; init; }

    /// <summary>Gets a value indicating whether the Owner confirmed the final prepared image.</summary>
    public required bool IsImageConfirmed { get; init; }

    /// <summary>Gets when the availability in the content was captured, or <see langword="null"/> when it carries none.</summary>
    public DateTimeOffset? AvailabilityCapturedAtUtc { get; init; }

    /// <summary>Gets the longest acceptable age of the availability capture.</summary>
    public required TimeSpan AvailabilityStalenessWindow { get; init; }
}
