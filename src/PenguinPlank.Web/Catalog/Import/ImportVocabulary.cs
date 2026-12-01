namespace PenguinPlank.Web.Catalog.Import;

/// <summary>The stable outcome, severity, and tracking-mode strings the import API uses, with their display order.</summary>
public static class ImportVocabulary
{
    /// <summary>The Create row outcome.</summary>
    public const string OutcomeCreate = "Create";

    /// <summary>The Update row outcome.</summary>
    public const string OutcomeUpdate = "Update";

    /// <summary>The Unchanged row outcome.</summary>
    public const string OutcomeUnchanged = "Unchanged";

    /// <summary>The Skipped row outcome.</summary>
    public const string OutcomeSkipped = "Skipped";

    /// <summary>The Error row outcome.</summary>
    public const string OutcomeError = "Error";

    /// <summary>The Info severity.</summary>
    public const string SeverityInfo = "Info";

    /// <summary>The Warning severity.</summary>
    public const string SeverityWarning = "Warning";

    /// <summary>The Error severity.</summary>
    public const string SeverityError = "Error";

    /// <summary>The Serialized tracking mode.</summary>
    public const string TrackingSerialized = "Serialized";

    /// <summary>The Quantity tracking mode.</summary>
    public const string TrackingQuantity = "Quantity";

    /// <summary>The suggestion state before the Owner decides.</summary>
    public const string SuggestionPending = "Pending";

    /// <summary>The suggestion state after the Owner accepts.</summary>
    public const string SuggestionAccepted = "Accepted";

    /// <summary>The suggestion state after the Owner declines.</summary>
    public const string SuggestionDeclined = "Declined";

    /// <summary>Gets the row outcomes in display order.</summary>
    public static IReadOnlyList<string> Outcomes { get; } =
        [OutcomeCreate, OutcomeUpdate, OutcomeUnchanged, OutcomeSkipped, OutcomeError];

    /// <summary>Gets the severities in display order.</summary>
    public static IReadOnlyList<string> Severities { get; } = [SeverityInfo, SeverityWarning, SeverityError];

    /// <summary>Gets the tracking modes the Owner can confirm.</summary>
    public static IReadOnlyList<string> TrackingModes { get; } = [TrackingSerialized, TrackingQuantity];

    /// <summary>Reads a count from a map keyed by outcome or severity, treating a missing key as zero.</summary>
    /// <param name="counts">The counts from the preview.</param>
    /// <param name="key">The outcome or severity name.</param>
    /// <returns>The count, or zero when the key is absent.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.</exception>
    public static int CountOf(IReadOnlyDictionary<string, int> counts, string key)
    {
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentNullException.ThrowIfNull(key);
        return counts.TryGetValue(key, out int count) ? count : 0;
    }
}
