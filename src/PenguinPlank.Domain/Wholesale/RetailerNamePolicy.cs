using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Wholesale;

/// <summary>Validates a retailer (store) name on a marketplace order and decides when an import may change it.</summary>
public static class RetailerNamePolicy
{
    /// <summary>The longest retailer name stored.</summary>
    public const int MaximumLength = 200;

    /// <summary>Trims a retailer name; a blank name means none is known.</summary>
    /// <param name="name">The name as entered or read from a packing slip.</param>
    /// <returns>The trimmed name, <see langword="null"/> for none, or a validation failure.</returns>
    public static Result<string?> Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Success<string?>(null);
        }

        string trimmed = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (trimmed.Length > MaximumLength)
        {
            return Result.Failure<string?>(ErrorCode.Validation, $"The retailer name must be {MaximumLength} characters or fewer.");
        }

        if (trimmed.Any(char.IsControl))
        {
            return Result.Failure<string?>(ErrorCode.Validation, "The retailer name cannot contain control characters.");
        }

        return Result.Success<string?>(trimmed);
    }

    /// <summary>
    /// Decides whether a reimported packing slip replaces the stored retailer name. A name the owner entered by hand is kept
    /// unless the owner asked to replace it; a slip without a name never clears one.
    /// </summary>
    /// <param name="slipName">The name read from the slip, or <see langword="null"/>.</param>
    /// <param name="storedName">The stored name, or <see langword="null"/>.</param>
    /// <param name="storedIsManual">Whether the stored name was entered by hand.</param>
    /// <param name="replaceManual">Whether the owner asked the import to replace a hand-entered name.</param>
    /// <returns><see langword="true"/> when the slip name should be stored.</returns>
    public static bool ImportReplaces(string? slipName, string? storedName, bool storedIsManual, bool replaceManual) =>
        slipName is not null
        && !string.Equals(slipName, storedName, StringComparison.Ordinal)
        && (!storedIsManual || replaceManual);
}
