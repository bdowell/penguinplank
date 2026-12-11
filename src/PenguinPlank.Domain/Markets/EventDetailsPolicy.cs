using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Markets;

/// <summary>
/// Validates and normalizes the inputs of an Event create or edit (requirements 6.1, 6.2, 6.5).
/// </summary>
/// <remarks>
/// Pure apart from reading the system timezone database to resolve the Event's timezone. Local wall-clock times
/// are converted to instants with <see cref="LocalDateConverter.ToStoredInstant"/> in the Event's own zone, so
/// daylight saving rules of that zone apply. Ordering is then checked on the instants by
/// <see cref="EventDateRangePolicy"/>, so a zone change between setup and start is compared correctly.
/// </remarks>
public static class EventDetailsPolicy
{
    /// <summary>The longest permitted event name.</summary>
    public const int MaximumNameLength = 200;

    /// <summary>The longest permitted venue or address.</summary>
    public const int MaximumVenueLength = 400;

    /// <summary>The longest permitted timezone identifier or application status.</summary>
    public const int MaximumShortTextLength = 64;

    /// <summary>The longest permitted notes or description.</summary>
    public const int MaximumLongTextLength = 4000;

    /// <summary>Validates the draft and resolves its times.</summary>
    /// <param name="draft">The raw inputs.</param>
    /// <returns>The normalized details, or a <see cref="ErrorCode.Validation"/> failure naming the first problem.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="draft"/> is <see langword="null"/>.</exception>
    public static Result<EventDetails> Resolve(EventDetailsDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        Result<EventDetails>? required = CheckRequired(draft);
        if (required is not null)
        {
            return required;
        }

        Result<EventDetails>? lengths = CheckLengths(draft);
        if (lengths is not null)
        {
            return lengths;
        }

        Result<EventDetails>? fees = CheckFees(draft);
        if (fees is not null)
        {
            return fees;
        }

        // CheckRequired succeeded above: the name, venue, timezone, start and end are present.
        string timezoneId = draft.Timezone!.Trim();
        if (!TryFindTimeZone(timezoneId, out TimeZoneInfo? zone))
        {
            return Fail("The timezone is not a recognized IANA timezone identifier.");
        }

        DateTimeOffset start = LocalDateConverter.ToStoredInstant(draft.Start!.Value, zone);
        DateTimeOffset end = LocalDateConverter.ToStoredInstant(draft.End!.Value, zone);
        DateTimeOffset? setup = draft.Setup is { } setupLocal ? LocalDateConverter.ToStoredInstant(setupLocal, zone) : null;
        DateTimeOffset? loadOut = draft.LoadOut is { } loadOutLocal ? LocalDateConverter.ToStoredInstant(loadOutLocal, zone) : null;

        Result range = EventDateRangePolicy.Validate(start, end, setup, loadOut);
        if (range.IsFailure)
        {
            return Result.Failure<EventDetails>(range.Error);
        }

        return Result.Success(new EventDetails(
            // CheckRequired guaranteed the name and venue.
            draft.Name!.Trim(),
            draft.Venue!.Trim(),
            Normalize(draft.Address),
            timezoneId,
            start,
            end,
            setup,
            loadOut,
            Normalize(draft.ApplicationStatus),
            RoundFee(draft.ApplicationFee),
            RoundFee(draft.BoothFee),
            Normalize(draft.Notes),
            Normalize(draft.InternalDescription),
            Normalize(draft.PublicDescription)));
    }

    /// <summary>Finds a timezone by identifier without throwing.</summary>
    /// <param name="timezoneId">The IANA timezone identifier.</param>
    /// <param name="zone">The zone when found.</param>
    /// <returns><see langword="true"/> when the identifier names a known zone.</returns>
    public static bool TryFindTimeZone(string? timezoneId, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (string.IsNullOrWhiteSpace(timezoneId))
        {
            return false;
        }

        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timezoneId.Trim());
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            // An unknown identifier is caller input, so it is a validation outcome, not a fault.
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    private static Result<EventDetails>? CheckRequired(EventDetailsDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Name))
        {
            return Fail("An event name is required.");
        }

        if (string.IsNullOrWhiteSpace(draft.Venue))
        {
            return Fail("An event venue is required.");
        }

        if (string.IsNullOrWhiteSpace(draft.Timezone))
        {
            return Fail("An event timezone is required.");
        }

        if (draft.Start is null)
        {
            return Fail("An event start date and time is required.");
        }

        return draft.End is null ? Fail("An event end date and time is required.") : null;
    }

    private static Result<EventDetails>? CheckLengths(EventDetailsDraft draft)
    {
        (string? Value, int Max, string Label)[] limits =
        [
            (draft.Name?.Trim(), MaximumNameLength, "The event name"),
            (draft.Venue?.Trim(), MaximumVenueLength, "The venue"),
            (draft.Address?.Trim(), MaximumVenueLength, "The address"),
            (draft.Timezone?.Trim(), MaximumShortTextLength, "The timezone"),
            (draft.ApplicationStatus?.Trim(), MaximumShortTextLength, "The application status"),
            (draft.Notes?.Trim(), MaximumLongTextLength, "The notes"),
            (draft.InternalDescription?.Trim(), MaximumLongTextLength, "The internal description"),
            (draft.PublicDescription?.Trim(), MaximumLongTextLength, "The public description"),
        ];

        foreach ((string? value, int max, string label) in limits)
        {
            if (value is not null && value.Length > max)
            {
                return Fail($"{label} must be at most {max} characters.");
            }
        }

        return null;
    }

    private static Result<EventDetails>? CheckFees(EventDetailsDraft draft)
    {
        if (draft.ApplicationFee is < 0m || draft.BoothFee is < 0m)
        {
            return Fail("Event fees must not be negative.");
        }

        return null;
    }

    private static decimal? RoundFee(decimal? fee) => fee is { } amount ? MoneyRounding.Round(amount) : null;

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<EventDetails> Fail(string message) => Result.Failure<EventDetails>(ErrorCode.Validation, message);
}
