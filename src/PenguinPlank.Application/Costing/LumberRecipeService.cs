using System.Text.Json;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.Application.Costing;

/// <summary>One wood strip group in a recipe.</summary>
public sealed record RecipeStripDraft(string Wood, int Count, decimal WidthInches, decimal? PricePerBoardFoot);

/// <summary>The editable values of one part of a recipe.</summary>
public sealed record RecipePartDraft(
    string Name,
    int Quantity,
    LumberGrain Grain,
    decimal LengthInches,
    decimal WidthInches,
    decimal ThicknessInches,
    decimal WastePercent,
    IReadOnlyList<RecipeStripDraft> Strips);

/// <summary>The editable values of a recipe for a variant.</summary>
public sealed record RecipeDraft(Guid VariantId, IReadOnlyList<RecipePartDraft> Parts);

/// <summary>A saved recipe, including its concurrency token.</summary>
public sealed record RecipeSnapshot(RecipeDraft Recipe, string ETag);

/// <summary>A variant and the requested quantity for an estimate.</summary>
public sealed record OrderItemRequest(Guid VariantId, int Quantity);

/// <summary>Persistence boundary for saved lumber recipes.</summary>
public interface ILumberRecipeStore
{
    /// <summary>Reads a saved recipe by variant.</summary>
    Task<RecipeSnapshot?> GetAsync(Guid variantId, CancellationToken cancellationToken);

    /// <summary>Returns the subset of the given variants that have a saved recipe.</summary>
    Task<IReadOnlyList<Guid>> FindVariantsWithRecipesAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken);

    /// <summary>Creates a recipe and any new wood reference records atomically.</summary>
    Task<Result> CreateAsync(RecipeDraft draft, CancellationToken cancellationToken);

    /// <summary>Replaces a recipe and its strips under the supplied row version.</summary>
    Task<Result> UpdateAsync(RecipeDraft draft, byte[] expectedVersion, CancellationToken cancellationToken);
}

/// <summary>Validates, saves, and estimates reusable per-variant lumber recipes.</summary>
public sealed class LumberRecipeService
{
    private readonly ILumberRecipeStore _store;
    private readonly IdempotencyPipeline _idempotency;

    /// <summary>Initializes the service.</summary>
    public LumberRecipeService(ILumberRecipeStore store, IdempotencyPipeline idempotency)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(idempotency);
        _store = store;
        _idempotency = idempotency;
    }

    /// <summary>Reads a saved recipe.</summary>
    public Task<RecipeSnapshot?> GetAsync(Guid variantId, CancellationToken cancellationToken) =>
        _store.GetAsync(variantId, cancellationToken);

    /// <summary>The most variants one lookup may ask about.</summary>
    public const int MaximumLookupVariants = 100;

    /// <summary>Finds which of the given variants already have a saved recipe.</summary>
    /// <param name="variantIds">The variants to check, up to <see cref="MaximumLookupVariants"/>.</param>
    /// <param name="actor">The authenticated actor; only the owner may look.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    public async Task<Result<IReadOnlyList<Guid>>> FindVariantsWithRecipesAsync(
        IReadOnlyList<Guid> variantIds, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.Forbidden, "Only the owner can view lumber recipes.");
        }

        if (variantIds.Count > MaximumLookupVariants)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ErrorCode.Validation, $"Ask about at most {MaximumLookupVariants} variants at a time.");
        }

        Guid[] distinct = [.. variantIds.Where(id => id != Guid.Empty).Distinct()];
        if (distinct.Length == 0)
        {
            return Result.Success<IReadOnlyList<Guid>>([]);
        }

        return Result.Success(await _store.FindVariantsWithRecipesAsync(distinct, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Creates a recipe idempotently.</summary>
    public async Task<Result> CreateAsync(RecipeDraft draft, string? key, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only the owner can save a lumber recipe.");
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

        IdempotencyPipelineResult<Result> outcome = await _idempotency.ExecuteAsync(
            new IdempotencyKey(key),
            Caller.FromActor(actor),
            new Operation("CreateLumberRecipe"),
            PayloadHasher.Compute(JsonSerializer.Serialize(draft)),
            async token =>
            {
                Result result = await _store.CreateAsync(draft, token).ConfigureAwait(false);
                return new CommandExecution<Result>(
                    result,
                    new ResultRef(result.IsSuccess ? "success" : $"rejected:{result.Error.Code}"));
            },
            cancellationToken).ConfigureAwait(false);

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
            return Result.Failure(code, "The original request was rejected. Reload the recipe and try again.");
        }

        return Result.Failure(ErrorCode.Validation, "The original request has not completed; reload before retrying.");
    }

    /// <summary>Replaces an existing recipe under its last-read version.</summary>
    public async Task<Result> UpdateAsync(RecipeDraft draft, string? eTag, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);
        if (actor.Role != Role.Owner)
        {
            return Result.Failure(ErrorCode.Forbidden, "Only the owner can save a lumber recipe.");
        }

        Result validation = Validate(draft);
        if (validation.IsFailure)
        {
            return validation;
        }

        if (!ETag.TryParse(eTag, out byte[] version) || version.Length != 8)
        {
            return Result.Failure(ErrorCode.StaleVersion, "Reload the recipe before saving.");
        }

        return await _store.UpdateAsync(draft, version, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Estimates an order using the latest saved recipes.</summary>
    public async Task<Result<IReadOnlyList<LumberRequirement>>> EstimateAsync(
        IReadOnlyList<OrderItemRequest> order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Count is 0 or > 100 || order.Any(item => item is null || item.VariantId == Guid.Empty || item.Quantity <= 0))
        {
            return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.Validation, "Enter 1 to 100 products with positive quantities.");
        }

        var items = new List<LumberOrderItem>(order.Count);
        foreach (OrderItemRequest item in order)
        {
            RecipeSnapshot? snapshot = await _store.GetAsync(item.VariantId, cancellationToken).ConfigureAwait(false);
            if (snapshot is null)
            {
                return Result.Failure<IReadOnlyList<LumberRequirement>>(ErrorCode.NotFound, "A selected variant has no saved lumber recipe.");
            }

            RecipeDraft draft = snapshot.Recipe;
            NamedRecipePart[] parts = [.. draft.Parts.Select(part => new NamedRecipePart(
                ToPart(part),
                [.. part.Strips.Select(strip => new NamedRecipeStrip(ToStrip(strip), strip.Wood))]))];
            items.Add(new LumberOrderItem(new LumberRecipe { VariantId = draft.VariantId }, parts, item.Quantity));
        }

        return LumberOrderEstimator.Estimate(items);
    }

    private static Result Validate(RecipeDraft draft)
    {
        if (draft.Parts is null || draft.Parts.Count is 0 or > LumberRecipePolicy.MaximumParts
            || draft.Parts.Any(part => part is null || part.Strips is null))
        {
            return Result.Failure(ErrorCode.Validation, $"Enter 1 to {LumberRecipePolicy.MaximumParts} parts, each with its own wood groups.");
        }

        if (draft.Parts.Any(part => part.Strips.Count is 0 or > 100
            || part.Strips.Any(strip => strip is null || string.IsNullOrWhiteSpace(strip.Wood) || strip.Wood.Trim().Length > 100)))
        {
            return Result.Failure(ErrorCode.Validation, "Enter 1 to 100 strip groups per part with wood names of at most 100 characters.");
        }

        return LumberRecipePolicy.Validate(
            new LumberRecipe { VariantId = draft.VariantId },
            [.. draft.Parts.Select(part => new LumberPartDetail(ToPart(part), [.. part.Strips.Select(ToStrip)]))]);
    }

    private static LumberRecipePart ToPart(RecipePartDraft draft) => new()
    {
        Name = draft.Name?.Trim() ?? string.Empty,
        Quantity = draft.Quantity,
        Grain = draft.Grain,
        LengthInches = draft.LengthInches,
        WidthInches = draft.WidthInches,
        ThicknessInches = draft.ThicknessInches,
        WastePercent = draft.WastePercent,
    };

    private static LumberRecipeStrip ToStrip(RecipeStripDraft draft) => new()
    {
        WoodSpeciesId = new Guid("00000000-0000-0000-0000-000000000001"),
        Count = draft.Count,
        WidthInches = draft.WidthInches,
        PricePerBoardFoot = draft.PricePerBoardFoot,
    };
}
