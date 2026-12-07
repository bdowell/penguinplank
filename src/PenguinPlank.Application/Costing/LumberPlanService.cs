using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.Application.Costing;

/// <summary>Reads the current price per board foot of wood types by name.</summary>
public interface IWoodPriceReader
{
    /// <summary>Gets the price of each named wood type; a wood type without a price maps to null and an unknown name is absent.</summary>
    /// <param name="woodNames">The wood type names.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task<IReadOnlyDictionary<string, decimal?>> GetPricesAsync(IReadOnlyCollection<string> woodNames, CancellationToken cancellationToken);
}

/// <summary>The lumber a plan needs and the products that could not be included.</summary>
/// <param name="Rows">One row per wood type.</param>
/// <param name="MissingRecipeVariantIds">Products to make that have no saved recipe.</param>
/// <param name="InvalidRecipeVariantIds">Products whose saved recipe no longer passes validation.</param>
public sealed record LumberPlanResult(IReadOnlyList<LumberPlanRow> Rows, IReadOnlyList<Guid> MissingRecipeVariantIds, IReadOnlyList<Guid> InvalidRecipeVariantIds);

/// <summary>
/// Builds the lumber shopping-list requirements for products to make. Unlike the recipe estimate, a product without a recipe
/// and a wood without a price are reported instead of failing the whole plan, so a partial list can still be shown.
/// </summary>
public sealed class LumberPlanService
{
    /// <summary>The most products one request may include.</summary>
    public const int MaximumItems = 200;

    // The recipe policy checks strip shapes, not which species they use, so validation uses a placeholder species id.
    private static readonly Guid s_validationSpeciesId = new("00000000-0000-0000-0000-000000000001");

    private readonly ILumberRecipeStore _recipes;
    private readonly IWoodPriceReader _prices;

    /// <summary>Creates the service.</summary>
    /// <param name="recipes">Reads saved recipes.</param>
    /// <param name="prices">Reads wood type prices.</param>
    public LumberPlanService(ILumberRecipeStore recipes, IWoodPriceReader prices)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(prices);
        _recipes = recipes;
        _prices = prices;
    }

    /// <summary>Calculates the requirements.</summary>
    /// <param name="order">The products and the quantities to make; the same product may appear more than once.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The requirements, or a validation failure for an empty, oversized or invalid request.</returns>
    public async Task<Result<LumberPlanResult>> PlanAsync(IReadOnlyList<OrderItemRequest> order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        if (order.Count is 0 or > MaximumItems || order.Any(item => item is null || item.VariantId == Guid.Empty || item.Quantity <= 0))
        {
            return Result.Failure<LumberPlanResult>(ErrorCode.Validation, $"Enter 1 to {MaximumItems} products with positive quantities.");
        }

        List<(Guid VariantId, int Quantity)> merged;
        try
        {
            merged = [.. order.GroupBy(item => item.VariantId).Select(group => (group.Key, checked(group.Sum(item => item.Quantity))))];
        }
        catch (OverflowException)
        {
            return Result.Failure<LumberPlanResult>(ErrorCode.Validation, "The plan is too large to calculate.");
        }

        List<Guid> missing = [];
        List<Guid> invalid = [];
        List<(int Quantity, RecipeDraft Recipe)> recipes = [];
        foreach ((Guid variantId, int quantity) in merged)
        {
            RecipeSnapshot? snapshot = await _recipes.GetAsync(variantId, cancellationToken).ConfigureAwait(false);
            if (snapshot is null)
            {
                missing.Add(variantId);
            }
            else if (!IsValid(snapshot.Recipe))
            {
                invalid.Add(variantId);
            }
            else
            {
                recipes.Add((quantity, snapshot.Recipe));
            }
        }

        string[] woods = [.. recipes.SelectMany(item => item.Recipe.Parts).SelectMany(part => part.Strips).Select(strip => strip.Wood.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
        IReadOnlyDictionary<string, decimal?> prices = woods.Length == 0
            ? new Dictionary<string, decimal?>()
            : await _prices.GetPricesAsync(woods, cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<LumberPlanRow> rows = LumberPlanCalculator.Calculate(
                [.. recipes.Select(item => new LumberPlanItem(item.Quantity, [.. item.Recipe.Parts.Select(part => new LumberPlanPart(
                    part.LengthInches,
                    part.ThicknessInches,
                    part.Quantity,
                    part.WastePercent,
                    [.. part.Strips.Select(strip => new LumberPlanStrip(strip.Wood, strip.Count, strip.WidthInches, strip.PricePerBoardFoot))]))]))],
                prices);
            return Result.Success(new LumberPlanResult(rows, missing, invalid));
        }
        catch (OverflowException)
        {
            return Result.Failure<LumberPlanResult>(ErrorCode.Validation, "The plan is too large to calculate.");
        }
    }

    private static bool IsValid(RecipeDraft recipe) =>
        recipe.Parts.Count > 0
        && recipe.Parts.All(part => part.Strips.Count > 0 && part.Strips.All(strip => !string.IsNullOrWhiteSpace(strip.Wood)))
        && LumberRecipePolicy.Validate(
            new LumberRecipe { VariantId = recipe.VariantId },
            [.. recipe.Parts.Select(part => new LumberPartDetail(
                new LumberRecipePart
                {
                    Name = part.Name?.Trim() ?? string.Empty,
                    Quantity = part.Quantity,
                    Grain = part.Grain,
                    LengthInches = part.LengthInches,
                    WidthInches = part.WidthInches,
                    ThicknessInches = part.ThicknessInches,
                    WastePercent = part.WastePercent,
                },
                [.. part.Strips.Select(strip => new LumberRecipeStrip { WoodSpeciesId = s_validationSpeciesId, Count = strip.Count, WidthInches = strip.WidthInches, PricePerBoardFoot = strip.PricePerBoardFoot })]))]).IsSuccess;
}
