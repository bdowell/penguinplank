namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// The request body for creating an Event with <c>POST /api/v1/events</c> or editing one with
/// <c>PATCH /api/v1/events/{id}</c>. A create needs an <c>Idempotency-Key</c> header and an edit needs an
/// <c>If-Match</c> header; neither travels in the body.
/// </summary>
/// <remarks>
/// An edit replaces every field listed here, so an optional field left out of an edit is cleared. Times are
/// local wall-clock values in <see cref="Timezone"/> (for example <c>2026-05-02T09:00:00</c>) and must not carry
/// an offset or a trailing <c>Z</c>; the server resolves them with the Event timezone's daylight saving rules.
/// </remarks>
public sealed record EventContract
{
    /// <summary>The event name. Required.</summary>
    public string? Name { get; init; }

    /// <summary>The venue name. Required.</summary>
    public string? Venue { get; init; }

    /// <summary>The optional venue address.</summary>
    public string? Address { get; init; }

    /// <summary>The IANA timezone identifier, for example <c>America/Los_Angeles</c>. Required.</summary>
    public string? Timezone { get; init; }

    /// <summary>The local start date and time. Required.</summary>
    public DateTime? Start { get; init; }

    /// <summary>The local end date and time. Required.</summary>
    public DateTime? End { get; init; }

    /// <summary>The optional local setup date and time. It must not be later than the start.</summary>
    public DateTime? Setup { get; init; }

    /// <summary>The optional local load-out date and time. It must not be earlier than the end.</summary>
    public DateTime? LoadOut { get; init; }

    /// <summary>The optional free-text vendor application status.</summary>
    public string? ApplicationStatus { get; init; }

    /// <summary>The optional application fee. Owner only.</summary>
    public decimal? ApplicationFee { get; init; }

    /// <summary>The optional booth fee. Owner only.</summary>
    public decimal? BoothFee { get; init; }

    /// <summary>The optional internal notes.</summary>
    public string? Notes { get; init; }

    /// <summary>The optional internal-only description.</summary>
    public string? InternalDescription { get; init; }

    /// <summary>The optional public description. A new Event's publication state is Draft.</summary>
    public string? PublicDescription { get; init; }
}
