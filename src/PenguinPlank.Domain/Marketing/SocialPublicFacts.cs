namespace PenguinPlank.Domain.Marketing;

/// <summary>
/// The closed allowlist of values a caption template may read. Nothing else from an event,
/// product, order or batch may reach a template, a snapshot or a draft.
/// </summary>
/// <remarks>
/// Adding a property here needs a spec change. A unit test pins the exact property names.
/// Event times are local wall-clock values in <see cref="EventTimezone"/>.
/// </remarks>
/// <param name="EventName">The event name.</param>
/// <param name="EventStartLocal">The event start, local to the event's timezone.</param>
/// <param name="EventEndLocal">The event end, local to the event's timezone.</param>
/// <param name="EventTimezone">The event's IANA timezone id.</param>
/// <param name="EventVenue">The event venue.</param>
/// <param name="EventAddress">The event address.</param>
/// <param name="ProductName">The public product name.</param>
/// <param name="StorefrontUrl">The public storefront URL.</param>
/// <param name="StageLabel">The current workshop stage label.</param>
/// <param name="Availability">The availability of the chosen variant.</param>
public sealed record SocialPublicFacts(
    string? EventName = null,
    DateTime? EventStartLocal = null,
    DateTime? EventEndLocal = null,
    string? EventTimezone = null,
    string? EventVenue = null,
    string? EventAddress = null,
    string? ProductName = null,
    string? StorefrontUrl = null,
    string? StageLabel = null,
    AvailabilityState? Availability = null);
