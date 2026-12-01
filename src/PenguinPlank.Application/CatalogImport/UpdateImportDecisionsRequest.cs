using PenguinPlank.Domain.Catalog.Import;

namespace PenguinPlank.Application.CatalogImport;

/// <summary>The inputs of one decisions update, already read from the HTTP request by the API boundary.</summary>
/// <param name="PreviewId">The preview identifier.</param>
/// <param name="Decisions">The complete replacement decisions.</param>
/// <param name="ExpectedVersion">The <c>If-Match</c> token the caller read; required.</param>
/// <param name="IdempotencyKey">The caller's idempotency key; required.</param>
public sealed record UpdateImportDecisionsRequest(
    Guid PreviewId,
    ImportDecisions Decisions,
    string? ExpectedVersion,
    string? IdempotencyKey);
