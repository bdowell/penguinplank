using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Net.Http.Headers;
using PenguinPlank.Api.Composition;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the thin Owner-only catalog CSV import endpoints under <c>/api/v1/catalog-imports</c>:
/// preview upload, preview and row reads, decisions, the error report, apply, and run lookup
/// (requirements 5.3, 5.6, 7.1, 7.5, 7.6, 7.11, 8.1, 8.10, 9.1, 13.1 to 13.4, 13.6, 13.7).
/// </summary>
/// <remarks>
/// <para>
/// Every handler is thin (coding-standards §3): it checks the antiforgery token on a mutation, reads the
/// request headers and query, resolves the actor, calls one Application use case, and maps the typed
/// <see cref="Result"/> to HTTP through <see cref="CatalogResults.Problem"/>. The use cases own the
/// idempotency pipeline, the Owner check, and every business rule.
/// </para>
/// <para>
/// The whole group runs under <see cref="AuthorizationPolicyNames.OwnerOnly"/>: Staff receive 403 and an
/// anonymous caller receives 401 before a handler runs. Preview creation and apply also use the
/// <c>costly</c> rate-limit policy. A preview upload is a raw <c>text/csv</c> body; its options travel in
/// the query string (design decision D2).
/// </para>
/// </remarks>
public static class CatalogImportEndpoints
{
    /// <summary>The route prefix of the catalog import endpoints.</summary>
    public const string RoutePrefix = "/api/v1/catalog-imports";

    private const string ReportFileName = "catalog-import-report.csv";
    private const string ReportContentType = "text/csv; charset=utf-8";

    /// <summary>Maps the catalog import endpoints onto the route builder.</summary>
    /// <param name="routes">The endpoint route builder to map onto.</param>
    /// <returns>The same <paramref name="routes"/> instance, enabling fluent chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="routes"/> is <see langword="null"/>.</exception>
    public static IEndpointRouteBuilder MapCatalogImportEndpoints(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        RouteGroupBuilder group = routes
            .MapGroup(RoutePrefix)
            .RequireAuthorization(AuthorizationPolicyNames.OwnerOnly)
            .DescribeGroup();

        MapPreviewEndpoints(group);
        MapRunEndpoints(group);

        return routes;
    }

    private static void MapPreviewEndpoints(RouteGroupBuilder group)
    {
        RouteGroupBuilder previews = group.MapGroup("/previews");

        previews.MapPost("/", CreatePreviewAsync)
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)
            .DescribeCreatePreview();

        previews.MapGet("/{id:guid}", async (HttpContext httpContext, GetImportPreviewUseCase useCase, Guid id) =>
        {
            Result<ImportPreviewSummary> result = await useCase
                .ExecuteAsync(id, ResolveActor(httpContext), httpContext.RequestAborted)
                .ConfigureAwait(false);
            return PreviewResult(httpContext, result, created: false);
        }).DescribeGetPreview();

        previews.MapGet("/{id:guid}/rows", async (
            HttpContext httpContext,
            ListImportPreviewRowsUseCase useCase,
            Guid id,
            string? outcome,
            string? severity,
            int? page,
            int? pageSize) =>
        {
            ListImportPreviewRowsRequest request;
            try
            {
                request = new ListImportPreviewRowsRequest(
                    id,
                    CatalogImportContractMapper.ParseOutcome(outcome),
                    CatalogImportContractMapper.ParseSeverity(severity),
                    page ?? 1,
                    pageSize);
            }
            catch (CatalogContractFormatException exception)
            {
                return ValidationProblem(httpContext, exception.Message);
            }

            Result<ImportPreviewRowsPage> result = await useCase
                .ExecuteAsync(request, ResolveActor(httpContext), httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.Ok(CatalogImportContractMapper.ToResponse(result.Value));
        }).DescribeListPreviewRows();

        previews.MapPut("/{id:guid}/decisions", UpdateDecisionsAsync).DescribeUpdateDecisions();

        previews.MapGet("/{id:guid}/report", async (HttpContext httpContext, BuildImportReportUseCase useCase, Guid id) =>
        {
            Result<string> result = await useCase
                .ExecuteAsync(id, ResolveActor(httpContext), httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.File(
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(result.Value),
                    ReportContentType,
                    ReportFileName);
        }).DescribeGetReport();

        previews.MapPost("/{id:guid}/apply", ApplyAsync)
            .RequireRateLimiting(RateLimitingOptions.CostlyPolicyName)
            .DescribeApply();
    }

    private static void MapRunEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/runs/{id:guid}", async (HttpContext httpContext, GetImportRunUseCase useCase, Guid id) =>
        {
            Result<ImportRunRecord> result = await useCase
                .ExecuteAsync(id, ResolveActor(httpContext), httpContext.RequestAborted)
                .ConfigureAwait(false);
            return result.IsFailure
                ? CatalogResults.Problem(result.Error, httpContext)
                : Microsoft.AspNetCore.Http.Results.Ok(CatalogImportContractMapper.ToResponse(result.Value));
        }).DescribeGetRun();
    }

    private static async Task<IResult> CreatePreviewAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        CatalogImportOptions options,
        CreateImportPreviewUseCase useCase,
        GetImportPreviewUseCase reader,
        Guid? connectionId,
        string? unitOfMeasure,
        bool includeArchived = false,
        string? fileName = null)
    {
        IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (csrfFailure is not null)
        {
            return csrfFailure;
        }

        if (!MutationHeaders.TryGetIdempotencyKey(httpContext, out string? key))
        {
            return MissingIdempotencyKey(httpContext);
        }

        if (connectionId is null || connectionId == Guid.Empty)
        {
            return ValidationProblem(httpContext, "The 'connectionId' query parameter is required.");
        }

        Result<ImportUpload> upload = await ImportUploadReader
            .ReadAsync(httpContext.Request, options.MaxFileBytes, httpContext.RequestAborted)
            .ConfigureAwait(false);
        if (upload.IsFailure)
        {
            return CatalogResults.Problem(upload.Error, httpContext);
        }

        ActorContext actor = ResolveActor(httpContext);
        var request = new CreateImportPreviewRequest(
            connectionId.Value,
            unitOfMeasure,
            includeArchived,
            fileName,
            upload.Value.Content,
            key);

        Result<Guid> created = await useCase.ExecuteAsync(request, actor, httpContext.RequestAborted).ConfigureAwait(false);
        if (created.IsFailure)
        {
            return CatalogResults.Problem(created.Error, httpContext);
        }

        Result<ImportPreviewSummary> summary = await reader
            .ExecuteAsync(created.Value, actor, httpContext.RequestAborted)
            .ConfigureAwait(false);
        return PreviewResult(httpContext, summary, created: true);
    }

    private static async Task<IResult> UpdateDecisionsAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        UpdateImportDecisionsUseCase useCase,
        Guid id,
        ImportDecisionsContract body)
    {
        IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (csrfFailure is not null)
        {
            return csrfFailure;
        }

        if (body is null)
        {
            return ValidationProblem(httpContext, "A request body is required.");
        }

        if (!MutationHeaders.TryGetIfMatch(httpContext, out string? expectedVersion))
        {
            return ValidationProblem(httpContext, "The 'If-Match' header is required to change the decisions (optimistic concurrency).");
        }

        if (!MutationHeaders.TryGetIdempotencyKey(httpContext, out string? key))
        {
            return MissingIdempotencyKey(httpContext);
        }

        ImportDecisions decisions;
        try
        {
            decisions = CatalogImportContractMapper.ToDecisions(body);
        }
        catch (CatalogContractFormatException exception)
        {
            return ValidationProblem(httpContext, exception.Message);
        }

        Result<ImportPreviewSummary> result = await useCase
            .ExecuteAsync(
                new UpdateImportDecisionsRequest(id, decisions, expectedVersion, key),
                ResolveActor(httpContext),
                httpContext.RequestAborted)
            .ConfigureAwait(false);
        return PreviewResult(httpContext, result, created: false);
    }

    private static async Task<IResult> ApplyAsync(
        HttpContext httpContext,
        IAntiforgery antiforgery,
        ApplyImportPreviewUseCase useCase,
        Guid id,
        ApplyImportContract body)
    {
        IResult? csrfFailure = await AntiforgeryGuard.ValidateAsync(httpContext, antiforgery).ConfigureAwait(false);
        if (csrfFailure is not null)
        {
            return csrfFailure;
        }

        if (body is null)
        {
            return ValidationProblem(httpContext, "A request body is required.");
        }

        if (!MutationHeaders.TryGetIdempotencyKey(httpContext, out string? key))
        {
            return MissingIdempotencyKey(httpContext);
        }

        Result<ImportRunRecord> result = await useCase
            .ExecuteAsync(
                new ApplyImportPreviewRequest(id, key!, body.ExpectedCreateRows, body.ExpectedUpdateRows),
                ResolveActor(httpContext),
                httpContext.RequestAborted)
            .ConfigureAwait(false);
        return result.IsFailure
            ? CatalogResults.Problem(result.Error, httpContext)
            : Microsoft.AspNetCore.Http.Results.Ok(CatalogImportContractMapper.ToResponse(result.Value));
    }

    private static IResult PreviewResult(HttpContext httpContext, Result<ImportPreviewSummary> result, bool created)
    {
        if (result.IsFailure)
        {
            return CatalogResults.Problem(result.Error, httpContext);
        }

        ImportPreviewResponse response = CatalogImportContractMapper.ToResponse(result.Value);
        httpContext.Response.Headers[HeaderNames.ETag] = MutationHeaders.ToETagHeader(response.ETag);
        return created
            ? Microsoft.AspNetCore.Http.Results.Created($"{RoutePrefix}/previews/{response.PreviewId}", response)
            : Microsoft.AspNetCore.Http.Results.Ok(response);
    }

    private static ActorContext ResolveActor(HttpContext httpContext) =>
        ActorContextResolver.Resolve(httpContext.User);

    private static IResult MissingIdempotencyKey(HttpContext httpContext) =>
        ValidationProblem(httpContext, $"The '{MutationHeaders.IdempotencyKeyHeader}' header is required on a mutating request.");

    private static IResult ValidationProblem(HttpContext httpContext, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), httpContext);
}
