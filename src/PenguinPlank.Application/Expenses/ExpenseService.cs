using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Expenses;

/// <summary>Values entered by the owner; a null deductible percentage means not yet reviewed.</summary>
public sealed record ExpenseDraft(DateOnly Date, string Category, string Vendor, string Description,
    decimal Amount, string Currency, decimal? DeductiblePercent);

/// <summary>A saved expense and its optimistic-concurrency token.</summary>
public sealed record ExpenseRecord(Guid Id, DateOnly Date, string Category, string Vendor, string Description,
    decimal Amount, string Currency, decimal? DeductiblePercent, string ETag);

/// <summary>Persistence boundary for business expenses.</summary>
public interface IExpenseStore
{
    Task<IReadOnlyList<ExpenseRecord>> ListAsync(int year, CancellationToken cancellationToken);
    Task<Result> CreateAsync(ExpenseDraft draft, CancellationToken cancellationToken);
    Task<Result> UpdateAsync(Guid id, ExpenseDraft draft, byte[] version, CancellationToken cancellationToken);
}

/// <summary>Validates and records owner-reviewed business expenses.</summary>
public sealed class ExpenseService(IExpenseStore store, IdempotencyPipeline idempotency)
{
    public async Task<Result<IReadOnlyList<ExpenseRecord>>> ListAsync(int year, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<IReadOnlyList<ExpenseRecord>>(ErrorCode.Forbidden, "Only the owner can view expenses.");
        }

        if (year is < 1 or > 9999)
        {
            return Result.Failure<IReadOnlyList<ExpenseRecord>>(ErrorCode.Validation, "Enter a valid year.");
        }

        return Result.Success(await store.ListAsync(year, cancellationToken).ConfigureAwait(false));
    }

    public async Task<Result> CreateAsync(ExpenseDraft draft, string? key, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only the owner can add expenses.");
        }

        Result validation = Validate(draft);
        if (validation.IsFailure)
        {
            return validation;
        }

        if (string.IsNullOrWhiteSpace(key) || key.Length > IdempotencyKey.MaxLength)
        {
            return Result.Failure(ErrorCode.Validation, "A valid idempotency key is required.");
        }

        ExpenseDraft normalized = Normalize(draft);
        var outcome = await idempotency.ExecuteAsync(
            new IdempotencyKey(key), Caller.FromActor(actor), new Operation("CreateBusinessExpense"),
            PayloadHasher.Compute(JsonSerializer.Serialize(normalized)),
            async token =>
            {
                Result result = await store.CreateAsync(normalized, token).ConfigureAwait(false);
                return new CommandExecution<Result>(result, new ResultRef(result.IsSuccess ? "success" : $"rejected:{result.Error.Code}"));
            }, cancellationToken).ConfigureAwait(false);

        if (outcome.Conflict is BusinessError conflict)
        {
            return Result.Failure(conflict);
        }

        if (outcome.WasExecuted)
        {
            return outcome.Value;
        }

        string? stored = outcome.StoredResult?.Value;
        if (stored == "success")
        {
            return Result.Success();
        }

        if (stored is not null && stored.StartsWith("rejected:", StringComparison.Ordinal)
            && Enum.TryParse(stored["rejected:".Length..], out ErrorCode code) && code != ErrorCode.None)
        {
            return Result.Failure(code, "The original expense request was rejected. Review it and try again.");
        }

        return Result.Failure(ErrorCode.IdempotencyConflict, "The original request is still pending. Reload before retrying.");
    }

    public async Task<Result> UpdateAsync(Guid id, ExpenseDraft draft, string? eTag, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only the owner can edit expenses.");
        }

        Result validation = Validate(draft);
        if (validation.IsFailure)
        {
            return validation;
        }

        if (id == Guid.Empty)
        {
            return Result.Failure(ErrorCode.Validation, "An expense is required.");
        }

        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the expense before saving.");
        }

        return await store.UpdateAsync(id, Normalize(draft), version, cancellationToken).ConfigureAwait(false);
    }

    private static Result Validate(ExpenseDraft draft)
    {
        if (draft.Date == default || string.IsNullOrWhiteSpace(draft.Category) || draft.Category.Trim().Length > 64
            || string.IsNullOrWhiteSpace(draft.Vendor) || draft.Vendor.Trim().Length > 200
            || draft.Description is null || draft.Description.Trim().Length > 500)
        {
            return Result.Failure(ErrorCode.Validation, "Enter a date, category, vendor, and a description of at most 500 characters.");
        }

        if (draft.Amount <= 0m || draft.Amount > 999999999999999.99m || decimal.Round(draft.Amount, 2) != draft.Amount)
        {
            return Result.Failure(ErrorCode.Validation, "Enter a positive amount with at most two decimal places.");
        }

        if (draft.Currency is null || draft.Currency.Trim().Length != 3
            || !draft.Currency.Trim().All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z'))
        {
            return Result.Failure(ErrorCode.Validation, "Enter a three-letter currency code.");
        }

        if (draft.DeductiblePercent is decimal percent
            && (percent < 0m || percent > 100m || decimal.Round(percent, 2) != percent))
        {
            return Result.Failure(ErrorCode.Validation, "The deductible percentage must be between 0 and 100 with at most two decimal places.");
        }

        return Result.Success();
    }

    private static ExpenseDraft Normalize(ExpenseDraft draft) => draft with
    {
        Category = draft.Category.Trim(),
        Vendor = draft.Vendor.Trim(),
        Description = draft.Description.Trim(),
        Currency = draft.Currency.Trim().ToUpperInvariant(),
    };
}
