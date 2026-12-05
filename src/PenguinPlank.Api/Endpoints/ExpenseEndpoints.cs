using Microsoft.AspNetCore.Antiforgery;
using PenguinPlank.Application.Expenses;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Contracts.Expenses;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Api.Endpoints;

/// <summary>Owner-only business expense ledger endpoints.</summary>
public static class ExpenseEndpoints
{
    public static IEndpointRouteBuilder MapExpenseEndpoints(this IEndpointRouteBuilder routes)
    {
        RouteGroupBuilder group = routes.MapGroup("/api/v1/expenses").RequireAuthorization(AuthorizationPolicyNames.OwnerOnly);
        group.MapGet("/", async (int year, HttpContext context, ExpenseService service) =>
        {
            Result<IReadOnlyList<ExpenseRecord>> result = await service.ListAsync(
                year, ActorContextResolver.Resolve(context.User), context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.Ok(result.Value.Select(item =>
                new ExpenseResponse(item.Id, item.Date, item.Category, item.Vendor, item.Description,
                    item.Amount, item.Currency, item.DeductiblePercent, item.ETag)));
        });

        group.MapPost("/", async (ExpenseContract body, HttpContext context, IAntiforgery antiforgery, ExpenseService service) =>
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
                return Invalid(context, "Expense details are required.");
            }

            Result result = await service.CreateAsync(ToDraft(body), key, ActorContextResolver.Resolve(context.User),
                context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });

        group.MapPut("/{id:guid}", async (Guid id, ExpenseContract body, HttpContext context, IAntiforgery antiforgery, ExpenseService service) =>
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
                return Invalid(context, "Expense details are required.");
            }

            Result result = await service.UpdateAsync(id, ToDraft(body), version, ActorContextResolver.Resolve(context.User),
                context.RequestAborted).ConfigureAwait(false);
            return result.IsFailure ? CatalogResults.Problem(result.Error, context) : Results.NoContent();
        });

        return routes;
    }

    private static ExpenseDraft ToDraft(ExpenseContract body) =>
        new(body.Date, body.Category, body.Vendor, body.Description, body.Amount, body.Currency, body.DeductiblePercent);

    private static IResult Invalid(HttpContext context, string detail) =>
        CatalogResults.Problem(new BusinessError(ErrorCode.Validation, detail), context);
}
