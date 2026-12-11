using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Costing;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Costing;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only recipe and lumber-estimate endpoints.</summary>
public static class LumberCostingEndpoints
{
    /// <summary>Maps the costing endpoints.</summary>
    public static IEndpointRouteBuilder MapLumberCostingEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        RouteGroupBuilder group = routes.MapGroup("/api/v1/costing").RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapGet("/recipes/variants", async (HttpContext context, LumberRecipeService service, Guid[]? variantIds) =>
        {
            ActorContext actor = ActorContextResolver.Resolve(context.User);
            Result<IReadOnlyList<Guid>> result = await service.FindVariantsWithRecipesAsync(
                variantIds ?? [], actor, context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, context)
                : Results.Ok(new LumberRecipeVariantsResponse { VariantIds = result.Value });
        });

        group.MapGet("/recipes/{variantId:guid}", async (Guid variantId, HttpContext context, LumberRecipeService service) =>
        {
            RecipeSnapshot? snapshot = await service.GetAsync(variantId, context.RequestAborted).ConfigureAwait(false);
            if (snapshot is null)
            {
                return CatalogResults.NotFound(context, "This variant has no saved lumber recipe.");
            }

            context.Response.Headers.ETag = snapshot.ETag;
            return Results.Ok(ToResponse(snapshot));
        });

        group.MapPost("/recipes/{variantId:guid}", async (
            Guid variantId, LumberRecipeContract body, HttpContext context, IAntiforgery antiforgery, LumberRecipeService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (!MutationHeaders.TryGetIdempotencyKey(context, out string? key))
            {
                return Invalid(context, "An idempotency key is required.");
            }

            if (!TryMap(variantId, body, out RecipeDraft? draft))
            {
                return Invalid(context, "Enter at least one part with a valid grain orientation and strip groups.");
            }

            ActorContext actor = ActorContextResolver.Resolve(context.User);
            Result result = await service.CreateAsync(draft, key, actor, context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });

        group.MapPut("/recipes/{variantId:guid}", async (
            Guid variantId, LumberRecipeContract body, HttpContext context, IAntiforgery antiforgery, LumberRecipeService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (!MutationHeaders.TryGetIfMatch(context, out string? version))
            {
                return Invalid(context, "The If-Match header is required.");
            }

            if (!TryMap(variantId, body, out RecipeDraft? draft))
            {
                return Invalid(context, "Enter at least one part with a valid grain orientation and strip groups.");
            }

            ActorContext actor = ActorContextResolver.Resolve(context.User);
            Result result = await service.UpdateAsync(draft, version, actor, context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });

        group.MapPost("/estimate", async (
            LumberOrderContract body, HttpContext context, IAntiforgery antiforgery, LumberRecipeService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (body?.Items is null || body.Items.Any(item => item is null))
            {
                return Invalid(context, "Enter the products to estimate.");
            }

            Result<IReadOnlyList<LumberRequirement>> result = await service.EstimateAsync(
                [.. body.Items.Select(item => new OrderItemRequest(item.VariantId, item.Quantity))],
                context.RequestAborted).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, context);
            }

            return Results.Ok(new LumberEstimateResponse
            {
                Requirements = [.. result.Value.Select(line => new LumberRequirementContract
                {
                    Wood = line.Wood,
                    PricePerBoardFoot = line.PricePerBoardFoot,
                    BoardFeet = line.BoardFeet,
                    Cost = line.Cost,
                })],
            });
        });

        group.MapPost("/lumber-plan", async (
            LumberOrderContract body, HttpContext context, IAntiforgery antiforgery, LumberPlanService service) =>
        {
            IResult? csrf = await AntiforgeryGuard.ValidateAsync(context, antiforgery).ConfigureAwait(false);
            if (csrf is not null)
            {
                return csrf;
            }

            if (body?.Items is null || body.Items.Any(item => item is null))
            {
                return Invalid(context, "Enter the products to plan.");
            }

            Result<LumberPlanResult> result = await service.PlanAsync(
                [.. body.Items.Select(item => new OrderItemRequest(item.VariantId, item.Quantity))],
                context.RequestAborted).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, context);
            }

            return Results.Ok(new LumberPlanResponse
            {
                Rows = [.. result.Value.Rows.Select(row => new LumberPlanRowContract
                {
                    Wood = row.Wood,
                    BoardFeet = row.BoardFeet,
                    PricePerBoardFoot = row.PricePerBoardFoot,
                    PriceSource = row.PriceSource.ToString(),
                })],
                MissingRecipeVariantIds = result.Value.MissingRecipeVariantIds,
                InvalidRecipeVariantIds = result.Value.InvalidRecipeVariantIds,
            });
        })
            .WithSummary("Calculate the lumber a plan needs")
            .WithDescription("Returns board feet per wood type for the products to make, with the wood type's price (or the recipe's when the wood type has none). Products without a valid recipe and woods without a price are reported instead of failing. Read-only; nothing is saved. Owner only.");

        return routes;
    }

    private static bool TryMap(Guid variantId, LumberRecipeContract? contract, [NotNullWhen(true)] out RecipeDraft? draft)
    {
        draft = null;
        if (contract?.Parts is null || contract.Parts.Any(part => part?.Strips is null || part.Strips.Any(strip => strip is null)))
        {
            return false;
        }

        var parts = new List<RecipePartDraft>(contract.Parts.Count);
        foreach (LumberPartContract part in contract.Parts)
        {
            if (!Enum.TryParse(part.Grain, ignoreCase: true, out LumberGrain grain) || !Enum.IsDefined(grain))
            {
                return false;
            }

            parts.Add(new RecipePartDraft(
                part.Name, part.Quantity, grain, part.LengthInches, part.WidthInches, part.ThicknessInches, part.WastePercent,
                [.. part.Strips.Select(strip => new RecipeStripDraft(strip.Wood, strip.Count, strip.WidthInches, strip.PricePerBoardFoot))]));
        }

        draft = new RecipeDraft(variantId, parts);
        return true;
    }

    private static LumberRecipeResponse ToResponse(RecipeSnapshot snapshot)
    {
        RecipeDraft recipe = snapshot.Recipe;
        return new LumberRecipeResponse
        {
            VariantId = recipe.VariantId,
            ETag = snapshot.ETag,
            Recipe = new LumberRecipeContract
            {
                Parts = [.. recipe.Parts.Select(part => new LumberPartContract
                {
                    Name = part.Name,
                    Quantity = part.Quantity,
                    Grain = part.Grain.ToString(),
                    LengthInches = part.LengthInches,
                    WidthInches = part.WidthInches,
                    ThicknessInches = part.ThicknessInches,
                    WastePercent = part.WastePercent,
                    Strips = [.. part.Strips.Select(strip => new LumberStripContract
                    {
                        Wood = strip.Wood,
                        Count = strip.Count,
                        WidthInches = strip.WidthInches,
                        PricePerBoardFoot = strip.PricePerBoardFoot,
                    })],
                })],
            },
        };
    }

    private static IResult Invalid(HttpContext context, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), context);
}
