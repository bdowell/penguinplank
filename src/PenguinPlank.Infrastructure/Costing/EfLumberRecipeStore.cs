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

/// <summary>Persists per-variant lumber recipes, their parts and wood strips in SQL Server.</summary>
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
        LumberRecipe? recipe = await _context.LumberRecipes.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.VariantId == variantId, cancellationToken).ConfigureAwait(false);
        if (recipe is null)
        {
            return null;
        }

        List<LumberRecipePart> parts = await _context.LumberRecipeParts.AsNoTracking()
            .Where(part => part.LumberRecipeId == recipe.Id)
            .OrderBy(part => part.SortOrder)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (parts.Count == 0)
        {
            throw new InvalidOperationException("The saved lumber recipe has no parts.");
        }

        var strips = await (
            from strip in _context.LumberRecipeStrips.AsNoTracking()
            join wood in _context.WoodSpecies.AsNoTracking() on strip.WoodSpeciesId equals wood.Id
            join part in _context.LumberRecipeParts.AsNoTracking() on strip.LumberRecipePartId equals part.Id
            where part.LumberRecipeId == recipe.Id
            orderby wood.Name, strip.WidthInches, strip.Id
            select new { strip.LumberRecipePartId, WoodName = wood.Name, Strip = strip })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (parts.Any(part => strips.All(row => row.LumberRecipePartId != part.Id)))
        {
            throw new InvalidOperationException("The saved lumber recipe has a part without strips.");
        }

        return new RecipeSnapshot(
            new RecipeDraft(
                recipe.VariantId,
                [.. parts.Select(part => new RecipePartDraft(
                    part.Name, part.Quantity, part.Grain, part.LengthInches, part.WidthInches, part.ThicknessInches, part.WastePercent,
                    [.. strips.Where(row => row.LumberRecipePartId == part.Id)
                        .Select(row => new RecipeStripDraft(row.WoodName, row.Strip.Count, row.Strip.WidthInches, row.Strip.PricePerBoardFoot))]))]),
            ETag.Encode(recipe.RowVersion));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> FindVariantsWithRecipesAsync(IReadOnlyList<Guid> variantIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(variantIds);
        Guid[] ids = [.. variantIds];
        return await _context.LumberRecipes.AsNoTracking()
            .Where(recipe => ids.Contains(recipe.VariantId))
            .Select(recipe => recipe.VariantId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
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
        _context.LumberRecipes.Add(recipe);
        await AddPartsAsync(recipe.Id, draft.Parts, now, cancellationToken).ConfigureAwait(false);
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

        List<LumberRecipePart> oldParts = await _context.LumberRecipeParts
            .Where(part => part.LumberRecipeId == recipe.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        Guid[] oldPartIds = [.. oldParts.Select(part => part.Id)];
        List<LumberRecipeStrip> oldStrips = await _context.LumberRecipeStrips
            .Where(strip => oldPartIds.Contains(strip.LumberRecipePartId)).ToListAsync(cancellationToken).ConfigureAwait(false);
        _context.LumberRecipeStrips.RemoveRange(oldStrips);
        _context.LumberRecipeParts.RemoveRange(oldParts);
        DateTimeOffset now = _clock.GetUtcNow();
        recipe.UpdatedAtUtc = now;
        _context.Entry(recipe).Property(item => item.UpdatedAtUtc).IsModified = true;
        await AddPartsAsync(recipe.Id, draft.Parts, now, cancellationToken).ConfigureAwait(false);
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

        string[] names = [.. draft.Parts.SelectMany(part => part.Strips).Select(strip => strip.Wood.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
        bool archived = await _context.WoodSpecies.AsNoTracking()
            .AnyAsync(wood => names.Contains(wood.Name) && !wood.ActiveFlag, cancellationToken).ConfigureAwait(false);
        return archived
            ? Result.Failure(ErrorCode.ArchivedRecord, "An archived wood species cannot be used in a recipe.")
            : Result.Success();
    }

    private async Task AddPartsAsync(Guid recipeId, IReadOnlyList<RecipePartDraft> parts, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var woods = new Dictionary<string, WoodSpecies>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < parts.Count; index++)
        {
            RecipePartDraft draft = parts[index];
            var part = new LumberRecipePart
            {
                Id = _ids.NewId(),
                LumberRecipeId = recipeId,
                Name = draft.Name.Trim(),
                SortOrder = index,
                Quantity = draft.Quantity,
                Grain = draft.Grain,
                LengthInches = draft.LengthInches,
                WidthInches = draft.WidthInches,
                ThicknessInches = draft.ThicknessInches,
                WastePercent = draft.WastePercent,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };
            _context.LumberRecipeParts.Add(part);
            foreach (RecipeStripDraft strip in draft.Strips)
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
                    LumberRecipePartId = part.Id,
                    WoodSpeciesId = wood.Id,
                    Count = strip.Count,
                    WidthInches = strip.WidthInches,
                    PricePerBoardFoot = strip.PricePerBoardFoot,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                });
            }
        }
    }

    private static bool IsDuplicate(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
