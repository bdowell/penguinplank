using PenguinPlank.Api.Composition;
using PenguinPlank.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);

// The composition root. Application boundary interfaces are bound to their
// Infrastructure implementations here (and only here); later Phase A tasks fill
// this in. Wiring it now proves the single dependency-injection entry point.
builder.Services.AddPenguinPlankServices(builder.Configuration, builder.Environment);

// Registers the one-time, idempotent Owner bootstrap (requirement A2 §5.8). The service and
// its operator-supplied options (email + initial password) are bound here; the actual guarded
// owner-only invocation endpoint is wired in task 9.3. There is no default production password
// and no anonymous endpoint that lets anyone create an Owner.
builder.Services.AddOwnerBootstrap(builder.Configuration);

// Registers the RFC 7807 ProblemDetails error surface (requirement A1 §4.8, A6 §8.5): the
// ProblemDetails service with a correlation-id + stable-code customization, and the
// unhandled-exception handler that turns an unexpected exception into a generic 500 with no
// leaked detail. The matching middleware is added to the pipeline below.
builder.Services.AddPenguinPlankProblemDetails();

// Rate limiting on login/owner-bootstrap and costly operations (requirement A6 §8.5); rejections
// are 429 ProblemDetails. The middleware is added to the pipeline below.
builder.Services.AddPenguinPlankRateLimiting(builder.Configuration);

// The HTTP pipeline is populated by later Phase A tasks. This skeleton only
// establishes the host so the solution builds and the wiring can be verified.
builder.Services.AddOpenApi();

// The route constraint that keeps the Blazor client fallback off /api paths (task 17.6).
builder.Services.AddBlazorClientHosting();

var app = builder.Build();

// First in the pipeline so it catches exceptions thrown by everything that follows and renders
// them as a safe ProblemDetails (requirement A1 §4.8, A6 §8.5).
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (!app.Environment.IsDevelopment())
{
    // Tell browsers to use HTTPS only for this private host (requirement A6 §8.1 HTTPS deployment).
    app.UseHsts();
}

app.UseHttpsRedirection();

// Host the Blazor WebAssembly client from this origin (task 17.6). Static files are served before
// authentication/authorization so the client shell can load before sign-in.
app.UseBlazorClientFiles();

// Authentication must run before authorization so the fallback authenticated-user policy
// (registered in AddPenguinPlankAuthorization) can challenge with a registered scheme.
app.UseAuthentication();
app.UseAuthorization();

// After authentication so the costly policy can partition by the authenticated user.
app.UseRateLimiter();

// Publish the authenticated actor onto the scoped IActorContextAccessor so the audit SaveChanges
// interceptor can attribute a business mutation to its actor (requirements A2 §5.12, A4 §6.7).
// Runs after authentication so the principal is resolved; anonymous requests set nothing (the only
// anonymous mutation, the Owner bootstrap, records the system actor at its own boundary).
app.UseMiddleware<PenguinPlank.Api.Endpoints.ActorContextMiddleware>();

// CSRF protection on mutations (requirement A5 §7.2). UseAntiforgery runs after authentication and
// authorization and before the endpoints so a mutating request is validated against the token the
// browser obtained from GET /api/v1/auth/csrf. It auto-validates form-bound endpoints; the JSON
// admin/auth mutations validate the token explicitly in their handlers (AntiforgeryGuard).
app.UseAntiforgery();

// The thin /api/v1 catalog endpoints (task 9.1). Each resolves the authenticated actor at the
// boundary, maps the versioned Contracts DTOs to Application requests, invokes the catalog
// reader/writer/care-profile store, and maps the typed Result/read model back to HTTP — with
// paging/filter/stable-sort/total-count on lists, Idempotency-Key on mutations, and ETag/If-Match
// on edits. All run under the StaffOrOwner policy so an unauthenticated caller is challenged.
app.MapCatalogEndpoints();
app.MapLumberCostingEndpoints();
app.MapWoodTypeEndpoints();
app.MapFaireOrderEndpoints();
app.MapWillaphantOrderEndpoints();
app.MapFulfillmentStockEndpoints();
app.MapShopifyOrderEndpoints();
app.MapExpenseEndpoints();
app.MapReceiptEndpoints();

// The thin /api/v1/inventory endpoints (Phase B task 4.6): balance and movement reads, and the
// receipt, transfer, adjustment (Owner only), damage, and donation commands. Every command requires an
// Idempotency-Key and a CSRF token; balances expose their row version as an ETag and no endpoint edits
// or deletes a balance directly.
app.MapInventoryEndpoints();

// The thin /api/v1/production-workflows endpoints (task 6.3): Owner-only create and edit (Idempotency-Key on
// create, If-Match on edit); reads expose the row version as an ETag.
app.MapProductionWorkflowEndpoints();
app.MapProductionAttachmentEndpoints();

// The thin /api/v1/production-batches endpoint (task 6.4): Owner-only, idempotent batch creation.
app.MapProductionBatchEndpoints();

// The thin /api/v1/events endpoints (task 8.3): Owner-only idempotent create and If-Match edit, Staff-or-Owner
// status change, and role-projected reads.
app.MapEventEndpoints();

// The thin packing endpoints (task 8.4): packing templates, the Event packing-plan copy, and the Event packing
// items grouped by kind. Open to Staff and Owner.
app.MapPackingEndpoints();

// The thin allocation endpoints (task 8.5): the Event allocation list for Staff and Owner, and Owner-only
// idempotent create and If-Match release. Allocations never move stock.
app.MapAllocationEndpoints();

// The thin pack, check, return-stock and cancel endpoints (task 8.6): pack and return move stock by an explicit
// transfer, check records checklist state only, and cancel releases allocations and requires stock to be returned.
app.MapEventStockEndpoints();

// The thin /api/v1/sales endpoints (Phase B task 10.3): record a sale and read it back.
app.MapSalesEndpoints();

// The thin Event reconciliation endpoints (Phase B task 11.3): preview, ending count, Owner-only variance resolution,
// and close. A closed Event rejects new sales.
app.MapEventReconciliationEndpoints();

// The thin GET /api/v1/dashboard endpoint (Phase B task 12.2): on-request, rate-limited operational dashboard.
app.MapDashboardEndpoints();
app.MapPackingListEndpoints();

// The thin /api/v1/media endpoints (task 9.2): validated upload via IFileStore, authorized
// download, and metadata read/edit. All run under the StaffOrOwner policy so an unauthenticated
// caller is challenged — a public-approved asset is never anonymously downloadable (requirement
// 6.11).
app.MapMediaEndpoints();

// The thin Owner-only administration endpoints (task 9.3): /settings, /users, /audit under the
// OwnerOnly policy, plus the one-time Owner bootstrap mapped anonymously (first run has no Owner).
// Each resolves the authenticated actor at the boundary and maps the use-case Result/read model to
// HTTP; the settings edit enforces If-Match optimistic concurrency.
app.MapAdministrationEndpoints();

// The thin Owner-only integration management endpoints (task 13.3): /integrations/connections,
// /mappings, /sync-runs, /exceptions plus pause, resume, and retry. All run under the OwnerOnly
// policy so Staff never reach credential state or integration controls; no response carries a
// credential reference or secret, and mutations require an Idempotency-Key.
app.MapIntegrationEndpoints();

// The thin Owner-only catalog CSV import endpoints (spec catalog-csv-import, task 12.4): preview
// upload, review, decisions, error report, apply, and run lookup under /api/v1/catalog-imports.
app.MapCatalogImportEndpoints();
app.MapShopifySyncEndpoints();

// The Owner-only social content planner (spec social-content-planner, task 5): drafts, photos, warnings and the zip
// under /api/v1/social-drafts. Every route is OwnerOnly, so Staff and anonymous callers never reach a draft or its photos.
app.MapSocialDraftEndpoints();

// The thin authentication/session endpoints (task 9.3): login, logout, current-actor, and the CSRF
// token. Login/logout depend only on the IStaffAuthenticator abstraction so a future mobile client
// can use OIDC+PKCE behind the same contract; the Phase A implementation is the secure HttpOnly
// same-origin cookie, with no bearer token in browser storage.
app.MapAuthEndpoints();

// The provider webhook endpoints (task 13.1): anonymous by design but accepted only after provider
// signature and payload-size validation; they expose no business-read data.
app.MapWebhookEndpoints();

// Client-side routes fall back to index.html. Registered last and excluded for /api paths so an
// unknown API path remains a 404 and the authorization fallback policy is unchanged.
app.MapBlazorClientFallback();

app.Run();

// The host uses top-level statements, so the compiler generates an INTERNAL Program class. The
// in-process acceptance tests (task 9.6) start the API with WebApplicationFactory<Program>, which
// requires the entry-point type to be accessible from the test assembly. This one-line partial
// declaration promotes the generated class to public purely as a test-accessibility shim; it adds
// no behavior and no production surface.
public partial class Program;
