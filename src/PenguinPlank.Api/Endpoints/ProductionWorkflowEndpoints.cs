using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Production;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin <c>/api/v1/production-workflows</c> endpoints onto <see cref="IWorkflowReader"/> and
/// <see cref="WorkflowTemplateUseCase"/> (requirements 3.1, 3.2).
/// </summary>
/// <remarks>
/// <para>
/// <b>Reads.</b> <c>GET /production-workflows</c> and <c>GET /production-workflows/{id}</c> run under the
/// <see cref="AuthorizationPolicyNames.StaffOrOwner"/> policy. A template carries its row version as
/// <c>eTag</c>, and the single-template read also sends it as the <c>ETag</c> header.
/// </para>
/// <para>
/// <b>Commands.</b> Create (<c>POST</c>) and edit (<c>PUT</c>) are mapped under
/// <see cref="AuthorizationPolicyNames.OwnerOnly"/>, so Staff is refused before a handler runs. Each validates
/// the CSRF token and sets the authenticated actor on the scoped <see cref="IActorContextAccessor"/> so the audit
/// interceptor attributes the write. Create requires an <c>Idempotency-Key</c>. Edit requires <c>If-Match</c> and
/// replaces the stage list, so it is a <c>PUT</c> rather than a partial <c>PATCH</c>.
/// </para>
/// </remarks>
public static class ProductionWorkflowEndpoints
{
    /// <summary>The route prefix of the workflow endpoints.</summary>
    public const string RoutePrefix = CatalogEndpoints.RoutePrefix + "/production-workflows";

    /// <summary>Maps the workflow endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapProductionWorkflowEndpoints(this IEndpointRouteBuilder routes)
    {
        System.ArgumentNullException.ThrowIfNull(routes);

        RouteGroupBuilder group = routes
            .MapGroup(RoutePrefix)
            .RequireAuthorization(AuthorizationPolicyNames.StaffOrOwner);

        MapReadEndpoints(group);
        MapCommandEndpoints(group);

        return routes;
    }

    private static void MapReadEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/", async (
            HttpContext httpContext,
            IWorkflowReader reader,
            bool includeInactive = false,
            int? page = null,
            int? pageSize = null) =>
        {
            var query = new WorkflowQuery
            {
                IncludeInactive = includeInactive,
                Page = CatalogQueryBinder.BuildPageRequest(page, pageSize, sort: null, desc: false),
            };

            Page<WorkflowView> result = await reader.ListAsync(query, httpContext.RequestAborted).ConfigureAwait(false);
            return Microsoft.AspNetCore.Http.Results.Ok(
                CatalogContractMapper.ToPagedResponse(result, ProductionWorkflowContractMapper.ToResponse));
        });

        group.MapGet("/{id:guid}", async (HttpContext httpContext, IWorkflowReader reader, Guid id) =>
        {
            WorkflowView? view = await reader.GetAsync(id, httpContext.RequestAborted).ConfigureAwait(false);
            if (view is null)
            {
                return CatalogResults.NotFound(httpContext, "No workflow matches the supplied id.");
            }

            // The read model's token is already a quoted strong ETag (ETag.Encode), so it is the header value
            // as is; quoting it again would produce an invalid entity-tag.
            httpContext.Response.Headers[Microsoft.Net.Http.Headers.HeaderNames.ETag] = view.ETagToken;
            return Microsoft.AspNetCore.Http.Results.Ok(ProductionWorkflowContractMapper.ToResponse(view));
        });
    }

    private static void MapCommandEndpoints(RouteGroupBuilder group)
    {
        // Owner only: the extra policy is evaluated with the group's StaffOrOwner policy, so Staff is
        // refused with 403 before the handler (and before the CSRF check) runs.
        group.MapPost("/", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            WorkflowTemplateUseCase useCase,
            CreateWorkflowContract body) =>
        {
            IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrfFailure is not null)
            {
                return csrfFailure;
            }

            if (body is null)
            {
                return MalformedRequest(httpContext, "A request body is required.");
            }

            if (!MutationHeaders.TryGetIdempotencyKey(httpContext, out string? key))
            {
                return MalformedRequest(
                    httpContext,
                    $"The '{MutationHeaders.IdempotencyKeyHeader}' header is required on a mutating request.");
            }

            ActorContext actor = ResolveActor(httpContext);
            actorAccessor.SetCurrent(actor);

            Result<Guid> result = await useCase
                .CreateAsync(ProductionWorkflowContractMapper.ToRequest(body), key, actor, httpContext.RequestAborted)
                .ConfigureAwait(false);
            if (result.IsFailure)
            {
                return CatalogResults.Problem(result.Error, httpContext);
            }

            return Microsoft.AspNetCore.Http.Results.Created($"{RoutePrefix}/{result.Value}", new { id = result.Value });
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);

        group.MapPut("/{id:guid}", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            IActorContextAccessor actorAccessor,
            WorkflowTemplateUseCase useCase,
            Guid id,
            UpdateWorkflowContract body) =>
        {
            IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
            if (csrfFailure is not null)
            {
                return csrfFailure;
            }

            if (body is null)
            {
                return MalformedRequest(httpContext, "A request body is required.");
            }

            if (!MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion))
            {
                return MalformedRequest(
                    httpContext,
                    "The 'If-Match' header is required to edit a mutable record (optimistic concurrency).");
            }

            ActorContext actor = ResolveActor(httpContext);
            actorAccessor.SetCurrent(actor);

            Result result = await useCase
                .UpdateAsync(
                    ProductionWorkflowContractMapper.ToRequest(body, id, expectedVersion!),
                    actor,
                    httpContext.RequestAborted)
                .ConfigureAwait(false);

            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.NoContent();
        }).RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);
    }

    private static ActorContext ResolveActor(HttpContext httpContext) =>
        ActorContextResolver.Resolve(httpContext.User);

    private static IResult MalformedRequest(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
