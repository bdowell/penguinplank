using System.Text.Json.Serialization;

namespace PenguinPlank.Contracts.Markets;

/// <summary>
/// The transport shape of an Event. The fee fields are present only for an Owner and are omitted from Staff JSON
/// (requirements 6.12, 15.2). Times are local wall-clock values in <see cref="Timezone"/>.
/// </summary>
public sealed record EventResponse
{
    /// <summary>The Event identifier.</summary>
    public required Guid EventId { get; init; }

    /// <summary>The event name.</summary>
    public required string Name { get; init; }

    /// <summary>The venue name.</summary>
    public string? Venue { get; init; }

    /// <summary>The venue address.</summary>
    public string? Address { get; init; }

    /// <summary>The IANA timezone the local times are expressed in.</summary>
    public required string Timezone { get; init; }

    /// <summary>The local start date and time.</summary>
    public required DateTime Start { get; init; }

    /// <summary>The local end date and time.</summary>
    public required DateTime End { get; init; }

    /// <summary>The local setup date and time.</summary>
    public DateTime? Setup { get; init; }

    /// <summary>The local load-out date and time.</summary>
    public DateTime? LoadOut { get; init; }

    /// <summary>The lifecycle status name.</summary>
    public required string Status { get; init; }

    /// <summary>The vendor application status.</summary>
    public string? ApplicationStatus { get; init; }

    /// <summary>The internal notes.</summary>
    public string? Notes { get; init; }

    /// <summary>The internal-only description.</summary>
    public string? InternalDescription { get; init; }

    /// <summary>The public description, stored separately from the internal one.</summary>
    public string? PublicDescription { get; init; }

    /// <summary>The publication state of the public description.</summary>
    public required string PublicationState { get; init; }

    /// <summary>The identifier of the Event's Location.</summary>
    public Guid? LocationId { get; init; }

    /// <summary>The business code of the Event's Location.</summary>
    public string? LocationCode { get; init; }

    /// <summary>The application fee. Owner only; the property is omitted from Staff JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ApplicationFee { get; init; }

    /// <summary>The booth fee. Owner only; the property is omitted from Staff JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? BoothFee { get; init; }

    /// <summary>The instant the Event was created.</summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>The opaque concurrency token.</summary>
    public required string ETag { get; init; }
}
