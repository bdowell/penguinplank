namespace PenguinPlank.Infrastructure.Wholesale;

/// <summary>Configuration options for the Faire Brand API client.</summary>
public sealed class FaireApiOptions
{
    /// <summary>The configuration section the options bind from.</summary>
    public const string SectionName = "Faire";

    /// <summary>Gets or sets the Faire Brand API access token.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Gets or sets how often Faire orders are synchronized automatically, in minutes. Zero turns automatic sync off.</summary>
    public int OrderSyncIntervalMinutes { get; set; } = 30;

    /// <summary>Gets or sets how long after startup the first automatic order sync waits, in seconds.</summary>
    public int OrderSyncStartDelaySeconds { get; set; } = 30;

    /// <summary>Gets or sets the request timeout in seconds.</summary>
    public int RequestTimeoutSeconds { get; set; } = 60;

    /// <summary>Gets whether the values are usable.</summary>
    /// <returns><see langword="true"/> when every value is valid.</returns>
    public bool IsValid()
    {
        return OrderSyncIntervalMinutes >= 0
            && OrderSyncStartDelaySeconds >= 0
            && RequestTimeoutSeconds > 0;
    }
}
