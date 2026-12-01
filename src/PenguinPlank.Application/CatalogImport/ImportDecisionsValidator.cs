using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>Pure validation of Owner decisions against the shape of a stored preview (requirement 7.5).</summary>
public static class ImportDecisionsValidator
{
    /// <summary>Checks the decisions.</summary>
    /// <param name="decisions">The decisions to check.</param>
    /// <param name="recordCount">The number of data records in the file.</param>
    /// <returns>
    /// Success, or an <see cref="ErrorCode.Validation"/> failure when a Type key is blank or not in its canonical
    /// form, a tracking mode is undefined, a record number is outside the file, or a suggestion is both accepted
    /// and declined.
    /// </returns>
    public static Result Validate(ImportDecisions decisions, int recordCount)
    {
        ArgumentNullException.ThrowIfNull(decisions);

        foreach ((string typeKey, TrackingMode mode) in decisions.TypeTracking)
        {
            if (string.IsNullOrWhiteSpace(typeKey) || !string.Equals(typeKey, TypeTrackingSuggestion.TypeKey(typeKey), StringComparison.Ordinal))
            {
                return Invalid($"The type '{typeKey}' is not a valid type key.");
            }

            if (!Enum.IsDefined(mode))
            {
                return Invalid($"The tracking mode for type '{typeKey}' is not valid.");
            }
        }

        IEnumerable<int> referenced = decisions.AcceptedSuggestions
            .Concat(decisions.DeclinedSuggestions)
            .Concat(decisions.SelectionOverrides.Keys);
        foreach (int recordNumber in referenced)
        {
            if (recordNumber < 1 || recordNumber > recordCount)
            {
                return Invalid($"Record {recordNumber} is not in the file.");
            }
        }

        return decisions.AcceptedSuggestions.Overlaps(decisions.DeclinedSuggestions)
            ? Invalid("A suggestion cannot be both accepted and declined.")
            : Result.Success();
    }

    private static Result Invalid(string message)
    {
        return Result.Failure(ErrorCode.Validation, message);
    }
}
