using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Concurrency;
using PenguinPlank.Application.Costing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;
using PenguinPlank.Infrastructure.Persistence;

namespace PenguinPlank.Infrastructure.Costing;

/// <summary>Persists per-variant lumber recipes in SQL Server.</summary>
public sealed class EfLumberRecipeStore : ILumberRecipeStore
{
    private readonly PenguinPlankDbContext _context;
    private readonly IConcurrentUpdateExecutor _concurrency;
    private readonly IIdentifierGenerator _ids;
    private readonly TimeProvider _clock;

    /// <summary>Initializes the store.</summary>
    public EfLumberRecipeStore(PenguinPlankDbContext context, IConcurrentUpdateExecutor concurrency, IIdentifierGenerator ids, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(concurrency);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(clock);
        _context = context;
        _concurrency = concurrency;
        _ids = ids;
        _clock = clock;
    }

    /// <inheritdoc />
    public async Task<RecipeSnapshot?> GetAsync(Guid variantId, CancellationToken cancellationToken)
    {
        var rows = await (
            from recipe in _context.LumberRecipes.AsNoTracking()
            join strip in _context.LumberRecipeStrips.AsNoTracking() on recipe.Id equals strip.LumberRecipeId into strips
            from strip in strips.DefaultIfEmpty()
            join wood in _context.WoodSpecies.AsNoTracking() on strip!.WoodSpeciesId equals wood.Id into woods
            from wood in woods.DefaultIfEmpty()
            where recipe.VariantId == variantId
            orderby wood!.Name, strip!.WidthInches, strip.Id
            select new { Recipe = recipe, Strip = strip, Wood = wood })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        if (rows.Count == 0)
        {
            return null;
        }

        if (rows.Any(row => row.Strip is null || row.Wood is null))
        {
            throw new InvalidOperationException("The saved lumber recipe has missing strips or wood species.");
        }

        LumberRecipe savedRecipe = rows[0].Recipe;
        return new RecipeSnapshot(
            new RecipeDraft(
                savedRecipe.VariantId, savedRecipe.Grain, savedRecipe.LengthInches, savedRecipe.WidthInches,
                savedRecipe.ThicknessInches, savedRecipe.WastePercent,
                [.. rows.Select(row => new RecipeStripDraft(row.Wood!.Name, row.Strip!.Count, row.Strip.WidthInches, row.Strip.PricePerBoardFoot))]),
            ETag.Encode(savedRecipe.RowVersion));
    }

    /// <inheritdoc />
    public async Task<Result> CreateAsync(RecipeDraft draft, CancellationToken cancellationToken)
    {
        Result check = await CheckVariantAndWoodsAsync(draft, cancellationToken).ConfigureAwait(false);
        if (check.IsFailure)
        {
            return check;
        }

        if (await _context.LumberRecipes.AnyAsync(recipe => recipe.VariantId == draft.VariantId, cancellationToken).ConfigureAwait(false))
        {
            return Result.Failure(ErrorCode.Validation, "This variant already has a recipe. Reload it before editing.");
        }

        DateTimeOffset now = _clock.GetUtcNow();
        var recipe = new LumberRecipe
        {
            Id = _ids.NewId(),
            VariantId = draft.VariantId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        Apply(recipe, draft);
        _context.LumberRecipes.Add(recipe);
        await AddStripsAsync(recipe.Id, draft.Strips, now, cancellationToken).ConfigureAwait(false);

        try
        {
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (IsDuplicate(exception))
        {
            _context.ChangeTracker.Clear();
            return Result.Failure(ErrorCode.Validation, "The recipe or a wood name was created concurrently. Reload and retry.");
        }
    }

    /// <inheritdoc />
    public async Task<Result> UpdateAsync(RecipeDraft draft, byte[] expectedVersion, CancellationToken cancellationToken)
    {
        Result check = await CheckVariantAndWoodsAsync(draft, cancellationToken).ConfigureAwait(false);
        if (check.IsFailure)
        {
            return check;
        }

        LumberRecipe? recipe = await _context.LumberRecipes
            .SingleOrDefaultAsync(candidate => candidate.VariantId == draft.VariantId, cancellationToken).ConfigureAwait(false);
        if (recipe is null)
        {
            return Result.Failure(ErrorCode.NotFound, "This variant has no saved recipe.");
        }

        List<LumberRecipeStrip> oldStrips = await _context.LumberRecipeStrips
            .Where(strip => strip.LumberRecipeId == recipe.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        _context.LumberRecipeStrips.RemoveRange(oldStrips);
        DateTimeOffset now = _clock.GetUtcNow();
        Apply(recipe, draft);
        recipe.UpdatedAtUtc = now;
        _context.Entry(recipe).Property(item => item.UpdatedAtUtc).IsModified = true;
        await AddStripsAsync(recipe.Id, draft.Strips, now, cancellationToken).ConfigureAwait(false);

        try
        {
            return await _concurrency.ExecuteAsync(recipe, expectedVersion, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (IsDuplicate(exception))
        {
            _context.ChangeTracker.Clear();
            return Result.Failure(ErrorCode.Validation, "A wood name was created concurrently. Reload and retry.");
        }
    }

    private async Task<Result> CheckVariantAndWoodsAsync(RecipeDraft draft, CancellationToken cancellationToken)
    {
        bool? active = await _context.ProductVariants.AsNoTracking()
            .Where(variant => variant.Id == draft.VariantId)
            .Select(variant => (bool?)variant.ActiveFlag)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (active is null)
        {
            return Result.Failure(ErrorCode.NotFound, "The selected variant does not exist.");
        }

        if (!active.Value)
        {
            return Result.Failure(ErrorCode.ArchivedRecord, "An archived variant cannot have its recipe changed.");
        }

        string[] names = [.. draft.Strips.Select(strip => strip.Wood.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
        bool archived = await _context.WoodSpecies.AsNoTracking()
            .AnyAsync(wood => names.Contains(wood.Name) && !wood.ActiveFlag, cancellationToken).ConfigureAwait(false);
        return archived
            ? Result.Failure(ErrorCode.ArchivedRecord, "An archived wood species cannot be used in a recipe.")
            : Result.Success();
    }

    private async Task AddStripsAsync(Guid recipeId, IReadOnlyList<RecipeStripDraft> strips, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var woods = new Dictionary<string, WoodSpecies>(StringComparer.OrdinalIgnoreCase);
        foreach (RecipeStripDraft strip in strips)
        {
            string name = strip.Wood.Trim();
            if (!woods.TryGetValue(name, out WoodSpecies? wood))
            {
                wood = await _context.WoodSpecies.SingleOrDefaultAsync(candidate => candidate.Name == name, cancellationToken).ConfigureAwait(false);
                if (wood is null)
                {
                    wood = new WoodSpecies { Id = _ids.NewId(), Name = name, ActiveFlag = true, CreatedAtUtc = now, UpdatedAtUtc = now };
                    _context.WoodSpecies.Add(wood);
                }
                woods.Add(name, wood);
            }

            _context.LumberRecipeStrips.Add(new LumberRecipeStrip
            {
                Id = _ids.NewId(),
                LumberRecipeId = recipeId,
                WoodSpeciesId = wood.Id,
                Count = strip.Count,
                WidthInches = strip.WidthInches,
                PricePerBoardFoot = strip.PricePerBoardFoot,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }
    }

    private static void Apply(LumberRecipe recipe, RecipeDraft draft)
    {
        recipe.Grain = draft.Grain;
        recipe.LengthInches = draft.LengthInches;
        recipe.WidthInches = draft.WidthInches;
        recipe.ThicknessInches = draft.ThicknessInches;
        recipe.WastePercent = draft.WastePercent;
    }

    private static bool IsDuplicate(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
