namespace PenguinPlank.Domain.Marketing;

/// <summary>The stable code of a draft warning.</summary>
public enum SocialWarningCode
{
    /// <summary>The source no longer exists.</summary>
    SourceMissing = 0,

    /// <summary>The event name changed.</summary>
    EventNameChanged = 1,

    /// <summary>The event start or end date changed.</summary>
    EventDateChanged = 2,

    /// <summary>The event start or end time of day, or its timezone, changed.</summary>
    EventHoursChanged = 3,

    /// <summary>The event venue or address changed.</summary>
    EventLocationChanged = 4,

    /// <summary>The product name changed.</summary>
    ProductNameChanged = 5,

    /// <summary>The storefront URL changed.</summary>
    StorefrontUrlChanged = 6,

    /// <summary>The workshop stage changed.</summary>
    StageChanged = 7,

    /// <summary>The availability state changed.</summary>
    AvailabilityChanged = 8,
}

/// <summary>A warning that a saved draft may be out of date. It never rewrites a caption.</summary>
/// <param name="Code">The stable warning code.</param>
/// <param name="Message">A caller-safe sentence for the Owner.</param>
public sealed record SocialWarning(SocialWarningCode Code, string Message);

/// <summary>Compares the facts saved with a draft against the current facts and lists the differences.</summary>
public static class SocialFactsComparer
{
    /// <summary>Compares a saved snapshot with the current facts.</summary>
    /// <param name="snapshot">The facts saved when the draft was created or last refreshed.</param>
    /// <param name="current">The current facts. Ignored when the source is missing.</param>
    /// <param name="sourceExists">Whether the source still exists.</param>
    /// <returns>
    /// Warnings in a fixed order: SourceMissing, EventNameChanged, EventDateChanged, EventHoursChanged,
    /// EventLocationChanged, ProductNameChanged, StorefrontUrlChanged, StageChanged, AvailabilityChanged.
    /// When the source is missing, only SourceMissing is returned. Blank and missing text compare as equal.
    /// </returns>
    public static IReadOnlyList<SocialWarning> Compare(
        SocialPublicFacts snapshot,
        SocialPublicFacts current,
        bool sourceExists)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(current);

        var warnings = new List<SocialWarning>();
        if (!sourceExists)
        {
            warnings.Add(new SocialWarning(SocialWarningCode.SourceMissing, "The source of this draft no longer exists."));
            return warnings;
        }

        AddIf(
            warnings,
            TextDiffers(snapshot.EventName, current.EventName),
            SocialWarningCode.EventNameChanged,
            "The event name has changed since this draft was made.");

        AddIf(
            warnings,
            snapshot.EventStartLocal?.Date != current.EventStartLocal?.Date
                || snapshot.EventEndLocal?.Date != current.EventEndLocal?.Date,
            SocialWarningCode.EventDateChanged,
            "The event date has changed since this draft was made.");

        AddIf(
            warnings,
            snapshot.EventStartLocal?.TimeOfDay != current.EventStartLocal?.TimeOfDay
                || snapshot.EventEndLocal?.TimeOfDay != current.EventEndLocal?.TimeOfDay
                || TextDiffers(snapshot.EventTimezone, current.EventTimezone),
            SocialWarningCode.EventHoursChanged,
            "The event hours have changed since this draft was made.");

        AddIf(
            warnings,
            TextDiffers(snapshot.EventVenue, current.EventVenue) || TextDiffers(snapshot.EventAddress, current.EventAddress),
            SocialWarningCode.EventLocationChanged,
            "The event location has changed since this draft was made.");

        AddIf(
            warnings,
            TextDiffers(snapshot.ProductName, current.ProductName),
            SocialWarningCode.ProductNameChanged,
            "The product name has changed since this draft was made.");

        AddIf(
            warnings,
            TextDiffers(snapshot.StorefrontUrl, current.StorefrontUrl),
            SocialWarningCode.StorefrontUrlChanged,
            "The storefront link has changed since this draft was made.");

        AddIf(
            warnings,
            TextDiffers(snapshot.StageLabel, current.StageLabel),
            SocialWarningCode.StageChanged,
            "The workshop stage has changed since this draft was made.");

        AddIf(
            warnings,
            snapshot.Availability != current.Availability,
            SocialWarningCode.AvailabilityChanged,
            "The availability has changed since this draft was made.");

        return warnings;
    }

    private static void AddIf(List<SocialWarning> warnings, bool changed, SocialWarningCode code, string message)
    {
        if (changed)
        {
            warnings.Add(new SocialWarning(code, message));
        }
    }

    private static bool TextDiffers(string? left, string? right)
    {
        return !string.Equals(Normalize(left), Normalize(right), StringComparison.Ordinal);
    }

    private static string Normalize(string? value) => value?.Trim() ?? string.Empty;
}
