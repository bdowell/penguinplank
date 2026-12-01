using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Catalog;

/// <summary>
/// The pure business policy for the optional <see cref="ProductVariant.Name"/>: trimming,
/// blank-means-absent, the maximum length, and update semantics (requirements 20.3, 20.4, 20.9).
/// </summary>
/// <remarks>
/// The policy receives ordinary values and returns a <see cref="Result{T}"/>; it performs no I/O
/// and mutates nothing. Callers persist the resolved value.
/// </remarks>
public static class VariantNamePolicy
{
    /// <summary>The maximum number of characters allowed in a trimmed variant name.</summary>
    public const int MaximumLength = 200;

    /// <summary>
    /// Resolves the name to store when a variant is updated.
    /// </summary>
    /// <param name="existing">The name currently stored, or <see langword="null"/> when none.</param>
    /// <param name="requested">
    /// The requested name. <see langword="null"/> means unchanged; a blank value clears the name;
    /// any other value is trimmed.
    /// </param>
    /// <returns>
    /// Success carrying the name to store (<see langword="null"/> when cleared or when the
    /// existing name was null and unchanged), or an <see cref="ErrorCode.Validation"/> failure
    /// when the trimmed name exceeds <see cref="MaximumLength"/> characters.
    /// </returns>
    public static Result<string?> ResolveForUpdate(string? existing, string? requested)
    {
        if (requested is null)
        {
            return Result.Success<string?>(existing);
        }

        return NormalizeForCreate(requested);
    }

    /// <summary>
    /// Normalizes the name supplied when a variant is created.
    /// </summary>
    /// <param name="requested">The requested name; may be <see langword="null"/> or blank.</param>
    /// <returns>
    /// Success carrying the trimmed name, or <see langword="null"/> when absent or blank; an
    /// <see cref="ErrorCode.Validation"/> failure when the trimmed name exceeds
    /// <see cref="MaximumLength"/> characters.
    /// </returns>
    public static Result<string?> NormalizeForCreate(string? requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return Result.Success<string?>(null);
        }

        string trimmed = requested.Trim();

        if (trimmed.Length > MaximumLength)
        {
            return Result.Failure<string?>(
                ErrorCode.Validation,
                $"A ProductVariant name must not exceed {MaximumLength} characters.");
        }

        return Result.Success<string?>(trimmed);
    }
}
