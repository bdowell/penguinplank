using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.Web.Markets;

/// <summary>The editable form values for an Event. The server remains the authority on validity.</summary>
public sealed class EventDraft
{
    /// <summary>The longest name the form accepts before the server is asked.</summary>
    public const int MaximumNameLength = 200;

    /// <summary>The longest venue or address the form accepts.</summary>
    public const int MaximumVenueLength = 400;

    /// <summary>Gets or sets the Event name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the venue.</summary>
    public string Venue { get; set; } = string.Empty;

    /// <summary>Gets or sets the address.</summary>
    public string? Address { get; set; }

    /// <summary>Gets or sets the IANA timezone identifier. New Events default to the business timezone.</summary>
    public string Timezone { get; set; } = TimezoneOptions.DefaultTimezoneId;

    /// <summary>Gets or sets the local start.</summary>
    public DateTime? Start { get; set; }

    /// <summary>Gets or sets the local end.</summary>
    public DateTime? End { get; set; }

    /// <summary>Gets or sets the local setup time.</summary>
    public DateTime? Setup { get; set; }

    /// <summary>Gets or sets the local load-out time.</summary>
    public DateTime? LoadOut { get; set; }

    /// <summary>Gets or sets the application status text.</summary>
    public string? ApplicationStatus { get; set; }

    /// <summary>Gets or sets the application fee. Only an Owner session reads or writes it.</summary>
    public decimal? ApplicationFee { get; set; }

    /// <summary>Gets or sets the booth fee. Only an Owner session reads or writes it.</summary>
    public decimal? BoothFee { get; set; }

    /// <summary>Gets or sets the notes.</summary>
    public string? Notes { get; set; }

    /// <summary>Gets or sets the internal description.</summary>
    public string? InternalDescription { get; set; }

    /// <summary>Gets or sets the public description.</summary>
    public string? PublicDescription { get; set; }

    /// <summary>Creates a draft holding the values of a loaded Event.</summary>
    /// <param name="response">The loaded Event.</param>
    /// <returns>The draft.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="response"/> is <see langword="null"/>.</exception>
    public static EventDraft From(EventResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return new EventDraft
        {
            Name = response.Name,
            Venue = response.Venue ?? string.Empty,
            Address = response.Address,
            Timezone = response.Timezone,
            Start = response.Start,
            End = response.End,
            Setup = response.Setup,
            LoadOut = response.LoadOut,
            ApplicationStatus = response.ApplicationStatus,
            ApplicationFee = response.ApplicationFee,
            BoothFee = response.BoothFee,
            Notes = response.Notes,
            InternalDescription = response.InternalDescription,
            PublicDescription = response.PublicDescription,
        };
    }

    /// <summary>Checks the values the form can verify without the server.</summary>
    /// <returns>The problems found, or an empty list.</returns>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
        {
            problems.Add("Name is required.");
        }
        else if (Name.Trim().Length > MaximumNameLength)
        {
            problems.Add($"Name must be {MaximumNameLength} characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(Venue))
        {
            problems.Add("Venue is required.");
        }
        else if (Venue.Trim().Length > MaximumVenueLength)
        {
            problems.Add($"Venue must be {MaximumVenueLength} characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(Timezone))
        {
            problems.Add("Timezone is required.");
        }

        if (Start is null)
        {
            problems.Add("Start is required.");
        }

        if (End is null)
        {
            problems.Add("End is required.");
        }
        else if (Start is { } start && End < start)
        {
            problems.Add("End must not be before the start.");
        }

        if (ApplicationFee is < 0m || BoothFee is < 0m)
        {
            problems.Add("Fees must not be negative.");
        }

        return problems;
    }

    /// <summary>Builds the request, trimming text and treating blank optional text as absent.</summary>
    /// <param name="includeFees">Whether to send fees; a Staff session never sends them.</param>
    /// <returns>The request.</returns>
    public EventContract ToContract(bool includeFees) => new()
    {
        Name = Name.Trim(),
        Venue = Venue.Trim(),
        Address = DraftText.OrNull(Address),
        Timezone = Timezone.Trim(),
        Start = Start,
        End = End,
        Setup = Setup,
        LoadOut = LoadOut,
        ApplicationStatus = DraftText.OrNull(ApplicationStatus),
        ApplicationFee = includeFees ? ApplicationFee : null,
        BoothFee = includeFees ? BoothFee : null,
        Notes = DraftText.OrNull(Notes),
        InternalDescription = DraftText.OrNull(InternalDescription),
        PublicDescription = DraftText.OrNull(PublicDescription),
    };
}
