namespace PenguinPlank.Domain.Markets;

/// <summary>
/// The caller's raw event inputs, before validation. Times are local wall-clock values in
/// <see cref="Timezone"/>; they carry no offset.
/// </summary>
/// <param name="Name">The event name. Required.</param>
/// <param name="Venue">The venue name. Required.</param>
/// <param name="Address">The optional venue address.</param>
/// <param name="Timezone">The IANA timezone identifier the local times are interpreted in. Required.</param>
/// <param name="Start">The local start date and time. Required.</param>
/// <param name="End">The local end date and time. Required.</param>
/// <param name="Setup">The optional local setup date and time.</param>
/// <param name="LoadOut">The optional local load-out date and time.</param>
/// <param name="ApplicationStatus">The optional free-text vendor application status.</param>
/// <param name="ApplicationFee">The optional application fee.</param>
/// <param name="BoothFee">The optional booth fee.</param>
/// <param name="Notes">The optional internal notes.</param>
/// <param name="InternalDescription">The optional internal-only description.</param>
/// <param name="PublicDescription">The optional public description. Stored separately from the internal one.</param>
public sealed record EventDetailsDraft(
    string? Name,
    string? Venue,
    string? Address,
    string? Timezone,
    DateTime? Start,
    DateTime? End,
    DateTime? Setup,
    DateTime? LoadOut,
    string? ApplicationStatus,
    decimal? ApplicationFee,
    decimal? BoothFee,
    string? Notes,
    string? InternalDescription,
    string? PublicDescription);

/// <summary>Validated, normalized event details with every time resolved to an instant.</summary>
/// <param name="Name">The trimmed event name.</param>
/// <param name="Venue">The trimmed venue name.</param>
/// <param name="Address">The trimmed address, or <see langword="null"/>.</param>
/// <param name="Timezone">The trimmed IANA timezone identifier.</param>
/// <param name="Start">The start instant with the timezone's offset.</param>
/// <param name="End">The end instant with the timezone's offset.</param>
/// <param name="Setup">The setup instant, or <see langword="null"/>.</param>
/// <param name="LoadOut">The load-out instant, or <see langword="null"/>.</param>
/// <param name="ApplicationStatus">The trimmed application status, or <see langword="null"/>.</param>
/// <param name="ApplicationFee">The rounded application fee, or <see langword="null"/>.</param>
/// <param name="BoothFee">The rounded booth fee, or <see langword="null"/>.</param>
/// <param name="Notes">The trimmed notes, or <see langword="null"/>.</param>
/// <param name="InternalDescription">The trimmed internal description, or <see langword="null"/>.</param>
/// <param name="PublicDescription">The trimmed public description, or <see langword="null"/>.</param>
public sealed record EventDetails(
    string Name,
    string Venue,
    string? Address,
    string Timezone,
    DateTimeOffset Start,
    DateTimeOffset End,
    DateTimeOffset? Setup,
    DateTimeOffset? LoadOut,
    string? ApplicationStatus,
    decimal? ApplicationFee,
    decimal? BoothFee,
    string? Notes,
    string? InternalDescription,
    string? PublicDescription);
