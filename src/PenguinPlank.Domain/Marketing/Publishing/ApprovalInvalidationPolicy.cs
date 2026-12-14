namespace PenguinPlank.Domain.Marketing.Publishing;

/// <summary>Decides whether an approved snapshot still holds. Pure.</summary>
public static class ApprovalInvalidationPolicy
{
    /// <summary>Evaluates the fingerprint at approval against the current one.</summary>
    /// <remarks>
    /// Only an <see cref="ApprovalState.Approved"/> state can change. Any other state is returned unchanged with no
    /// trigger. The fact-based triggers come from <see cref="SocialFactsComparer.Compare"/>: event name, date, hours
    /// (including timezone) and location map to EventDetailsChanged, product name and storefront URL to
    /// ProductDetailsChanged. A missing source reports only SourceMissing. Trigger precedence: SourceMissing,
    /// CaptionEdited, PhotosChanged, PlannedDateChanged, ChannelChanged, then the fact triggers in comparer order.
    /// </remarks>
    /// <param name="state">The current approval state.</param>
    /// <param name="approved">The fingerprint saved at approval.</param>
    /// <param name="current">The fingerprint of the current draft and facts.</param>
    /// <returns>The state after evaluation and the triggers that applied.</returns>
    public static ApprovalInvalidationResult Evaluate(
        ApprovalState state,
        InvalidationFingerprint approved,
        InvalidationFingerprint current)
    {
        ArgumentNullException.ThrowIfNull(approved);
        ArgumentNullException.ThrowIfNull(current);

        if (state != ApprovalState.Approved)
        {
            return new ApprovalInvalidationResult(state, []);
        }

        List<InvalidationTrigger> triggers = [];
        AddIf(triggers, !current.SourceExists, InvalidationTrigger.SourceMissing);
        AddIf(triggers, !string.Equals(approved.Caption, current.Caption, StringComparison.Ordinal), InvalidationTrigger.CaptionEdited);
        AddIf(triggers, !approved.Photos.SequenceEqual(current.Photos), InvalidationTrigger.PhotosChanged);
        AddIf(triggers, approved.PlannedAtUtc != current.PlannedAtUtc, InvalidationTrigger.PlannedDateChanged);
        AddIf(triggers, approved.Platform != current.Platform, InvalidationTrigger.ChannelChanged);

        foreach (SocialWarning warning in SocialFactsComparer.Compare(approved.Facts, current.Facts, current.SourceExists))
        {
            InvalidationTrigger mapped = MapWarning(warning.Code);
            if (!triggers.Contains(mapped))
            {
                triggers.Add(mapped);
            }
        }

        return new ApprovalInvalidationResult(triggers.Count > 0 ? ApprovalState.Invalidated : state, triggers);
    }

    private static void AddIf(List<InvalidationTrigger> triggers, bool changed, InvalidationTrigger trigger)
    {
        if (changed)
        {
            triggers.Add(trigger);
        }
    }

    private static InvalidationTrigger MapWarning(SocialWarningCode code)
    {
        return code switch
        {
            SocialWarningCode.SourceMissing => InvalidationTrigger.SourceMissing,
            SocialWarningCode.EventNameChanged
                or SocialWarningCode.EventDateChanged
                or SocialWarningCode.EventHoursChanged
                or SocialWarningCode.EventLocationChanged => InvalidationTrigger.EventDetailsChanged,
            SocialWarningCode.ProductNameChanged or SocialWarningCode.StorefrontUrlChanged => InvalidationTrigger.ProductDetailsChanged,
            SocialWarningCode.StageChanged => InvalidationTrigger.StageChanged,
            SocialWarningCode.AvailabilityChanged => InvalidationTrigger.AvailabilityChanged,
            _ => throw new ArgumentOutOfRangeException(nameof(code)),
        };
    }
}
