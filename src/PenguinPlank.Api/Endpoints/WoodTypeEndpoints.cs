using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Costing;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.Costing;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only endpoints for the list of wood types and their prices per board foot.</summary>
public static class WoodTypeEndpoints
{
    /// <summary>Maps the wood type endpoints.</summary>
    public static IEndpointRouteBuilder MapWoodTypeEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        RouteGroupBuilder group = routes.MapGroup("/api/v1/costing/wood-types").RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapGet(string.Empty, async (HttpContext context, WoodTypeService service, bool includeArchived = false) =>
        {
            ActorContext actor = ActorContextResolver.Resolve(context.User);
            Result<IReadOnlyList<WoodTypeRecord>> result = await service.ListAsync(includeArchived, actor, context.RequestAborted).ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, context);
            }

            return Results.Ok(new WoodTypeListResponse
            {
                Items = [.. result.Value.Select(record => new WoodTypeResponse
                {
                    Id = record.Id,
                    Name = record.Name,
                    PricePerBoardFoot = record.PricePerBoardFoot,
                    IsActive = record.IsActive,
                    ETag = record.ETag,
                })],
            });
        });

        group.MapPost(string.Empty, async (
            WoodTypeContract body, HttpContext context, IAntiforgery antiforgery, WoodTypeService service) =>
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

            if (body is null)
            {
                return Invalid(context, "Enter a wood type name and price.");
            }

            ActorContext actor = ActorContextResolver.Resolve(context.User);
            Result result = await service.CreateAsync(
                new WoodTypeDraft(body.Name, body.PricePerBoardFoot, IsActive: true), key, actor, context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });

        group.MapPut("/{id:guid}", async (
            Guid id, WoodTypeContract body, HttpContext context, IAntiforgery antiforgery, WoodTypeService service) =>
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

            if (body is null)
            {
                return Invalid(context, "Enter a wood type name and price.");
            }

            ActorContext actor = ActorContextResolver.Resolve(context.User);
            Result result = await service.UpdateAsync(
                id, new WoodTypeDraft(body.Name, body.PricePerBoardFoot, body.IsActive), version, actor, context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });

        return routes;
    }

    private static IResult Invalid(HttpContext context, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), context);
}
