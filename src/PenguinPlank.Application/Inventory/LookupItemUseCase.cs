using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Inventory;

/// <summary>
/// Identifies an item from a scanned or typed code (requirements 11.1 to 11.4, 11.6, 11.7).
/// </summary>
/// <remarks>
/// Read-only: it normalizes the query and asks <see cref="ILookupStore"/>. It never creates a Sale or a stock
/// command. A code that matches nothing is a successful <see langword="null"/> result (a not-found indication),
/// not a failure.
/// </remarks>
public sealed class LookupItemUseCase
{
    private readonly ILookupStore _store;

    /// <summary>Creates the use case.</summary>
    /// <param name="store">The lookup store.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="store"/> is <see langword="null"/>.</exception>
    public LookupItemUseCase(ILookupStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Looks up an item.</summary>
    /// <param name="rawCode">The query as submitted.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The match, <see langword="null"/> when none, or a validation failure for a blank or too-long code.</returns>
    public async Task<Result<LookupResult?>> LookupAsync(string? rawCode, CancellationToken cancellationToken)
    {
        string? code = LookupCodeNormalizer.Normalize(rawCode);
        if (code is null)
        {
            return Result.Failure<LookupResult?>(ErrorCode.Validation, "A SKU, barcode, or piece code is required.");
        }

        if (code.Length > LookupCodeNormalizer.MaximumCodeLength)
        {
            return Result.Failure<LookupResult?>(
                ErrorCode.Validation,
                $"A code may be at most {LookupCodeNormalizer.MaximumCodeLength} characters.");
        }

        LookupResult? match = await _store.FindAsync(code, cancellationToken).ConfigureAwait(false);
        return Result.Success(match);
    }
}
