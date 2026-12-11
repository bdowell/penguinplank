using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Abstractions.Auditing;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Test support for the catalog import integration tests. It runs the real use cases from the real composition root
/// (<c>AcceptanceApiFactory.Services</c>), each call in its own dependency scope as a request would, against
/// the isolated SQL Server database built from the actual migrations.
/// </summary>
internal sealed class ImportSqlHarness
{
    /// <summary>The value written to the "Cost per item" cell of every generated product row.</summary>
    public const string CostSentinel = "COST-SENTINEL-7731.19";

    /// <summary>The unit of measure given to every previewed import.</summary>
    public const string UnitOfMeasure = "each";

    private const string CsvHeader =
        "Handle,Title,Body (HTML),Type,Status,Option1 Name,Option1 Value,Variant SKU,Variant Price,Cost per item\r\n";

    private readonly AcceptanceApiFactory _factory;
    private ActorContext? _owner;

    public ImportSqlHarness(AcceptanceApiFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    public AcceptanceApiFactory Factory => _factory;

    /// <summary>Builds a Shopify export with one row per variant; the first row of a product carries its title.</summary>
    /// <param name="products">The products to write.</param>
    /// <returns>The CSV text.</returns>
    public static string BuildCsv(params CsvProduct[] products)
    {
        ArgumentNullException.ThrowIfNull(products);
        var builder = new StringBuilder(CsvHeader);
        foreach (CsvProduct product in products)
        {
            for (int index = 0; index < product.Variants.Count; index++)
            {
                CsvVariant variant = product.Variants[index];
                bool isFirst = index == 0;
                bool isDefault = product.Variants.Count == 1;
                string optionName = isDefault ? "Title" : isFirst ? "Size" : string.Empty;
                string optionValue = isDefault ? "Default Title" : variant.Option;
                builder.Append(product.Handle).Append(',')
                    .Append(isFirst ? product.Title : string.Empty).Append(',')
                    .Append(isFirst ? product.Description : string.Empty).Append(',')
                    .Append(isFirst ? product.Type : string.Empty).Append(',')
                    .Append(isFirst ? "active" : string.Empty).Append(',')
                    .Append(optionName).Append(',')
                    .Append(optionValue).Append(',')
                    .Append(variant.Sku).Append(',')
                    .Append(variant.Price.ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                    .Append(CostSentinel)
                    .Append("\r\n");
            }
        }

        return builder.ToString();
    }

    /// <summary>Returns a short unique token that keeps handles, titles, and SKUs of one test apart from the others.</summary>
    /// <returns>A twelve-character lowercase token.</returns>
    public static string NewToken()
    {
        return Guid.NewGuid().ToString("N")[..12];
    }

    /// <summary>Provisions the Owner through the real bootstrap and sign-in, then returns the Owner as an actor.</summary>
    /// <returns>The Owner actor context.</returns>
    public async Task<ActorContext> GetOwnerAsync()
    {
        if (_owner is not null)
        {
            return _owner;
        }

        using HttpClient client = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        await using PenguinPlankDbContext context = _factory.CreateContext();
        Guid ownerId = await context.Users
            .Where(user => user.Email == AcceptanceApiFactory.OwnerEmail)
            .Select(user => user.Id)
            .SingleAsync();
        _owner = new ActorContext(ownerId, Role.Owner);
        return _owner;
    }

    /// <summary>
    /// Creates a dependency scope like a request scope: the Owner is published on the scoped actor accessor, as the API's
    /// actor middleware does, so the audit interceptor can attribute the writes.
    /// </summary>
    /// <returns>The scope; the caller disposes it.</returns>
    public async Task<IServiceScope> CreateRequestScopeAsync()
    {
        ActorContext owner = await GetOwnerAsync();
        IServiceScope scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IActorContextAccessor>().SetCurrent(owner);
        return scope;
    }

    /// <summary>Adds a Shopify connection with a unique account.</summary>
    /// <returns>The connection identifier.</returns>
    public async Task<Guid> SeedConnectionAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        var connection = new IntegrationConnection
        {
            Id = Guid.NewGuid(),
            Platform = "Shopify",
            Account = $"shop-{NewToken()}.myshopify.com",
            Scopes = "read",
            ApiVersion = "v1",
            EnabledCapabilities = "orders",
            CredentialReference = "vault://test/secret",
        };
        context.IntegrationConnections.Add(connection);
        await context.SaveChangesAsync();
        return connection.Id;
    }

    /// <summary>Creates a preview through the real use case and reads its summary.</summary>
    /// <param name="connectionId">The connection to import under.</param>
    /// <param name="csv">The export text.</param>
    /// <param name="key">The idempotency key; a new one when omitted.</param>
    /// <param name="fileName">The uploaded file name.</param>
    /// <returns>The preview summary, with the selected create and update counts apply expects.</returns>
    public async Task<ImportPreviewSummary> CreatePreviewAsync(
        Guid connectionId,
        string csv,
        string? key = null,
        string fileName = "export.csv")
    {
        Result<Guid> created = await TryCreatePreviewAsync(connectionId, csv, key, fileName);
        Assert.True(created.IsSuccess, created.IsSuccess ? null : $"Preview creation failed: {created.Error.Code}: {created.Error.Message}");
        return await ReadPreviewAsync(created.Value);
    }

    /// <summary>Creates a preview through the real use case and returns its result without reading the summary.</summary>
    /// <param name="connectionId">The connection to import under.</param>
    /// <param name="csv">The export text.</param>
    /// <param name="key">The idempotency key; a new one when omitted.</param>
    /// <param name="fileName">The uploaded file name.</param>
    /// <returns>The preview identifier or the failure.</returns>
    public async Task<Result<Guid>> TryCreatePreviewAsync(
        Guid connectionId,
        string csv,
        string? key = null,
        string fileName = "export.csv")
    {
        ActorContext owner = await GetOwnerAsync();
        using IServiceScope scope = await CreateRequestScopeAsync();
        var useCase = scope.ServiceProvider.GetRequiredService<CreateImportPreviewUseCase>();
        var request = new CreateImportPreviewRequest(
            connectionId,
            UnitOfMeasure,
            IncludeArchived: false,
            fileName,
            new ReadOnlyMemory<byte>(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(csv)),
            key ?? Guid.NewGuid().ToString("N"));
        return await useCase.ExecuteAsync(request, owner, CancellationToken.None);
    }

    /// <summary>Reads a preview summary through the real use case.</summary>
    /// <param name="previewId">The preview identifier.</param>
    /// <returns>The summary.</returns>
    public async Task<ImportPreviewSummary> ReadPreviewAsync(Guid previewId)
    {
        ActorContext owner = await GetOwnerAsync();
        using IServiceScope scope = await CreateRequestScopeAsync();
        var reader = scope.ServiceProvider.GetRequiredService<GetImportPreviewUseCase>();
        Result<ImportPreviewSummary> summary = await reader.ExecuteAsync(previewId, owner, CancellationToken.None);
        Assert.True(summary.IsSuccess, summary.IsSuccess ? null : $"Preview read failed: {summary.Error.Code}: {summary.Error.Message}");
        return summary.Value;
    }

    /// <summary>
    /// Selects every Update row of a preview through the real decisions use case. Updates are never selected by
    /// default, so the Owner opts in to each one, as the review page does with its row checkboxes.
    /// </summary>
    /// <param name="summary">The previewed import.</param>
    /// <returns>The preview summary after the decision, with the selected counts apply expects.</returns>
    public async Task<ImportPreviewSummary> SelectUpdateRowsAsync(ImportPreviewSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        using IServiceScope scope = await CreateRequestScopeAsync();
        ImportPlan plan = (await scope.ServiceProvider.GetRequiredService<IImportPreviewStore>()
            .GetPlanAsync(summary.Preview.PreviewId, CancellationToken.None))!;
        Dictionary<int, bool> overrides = plan.Rows
            .Where(row => row.Outcome == ImportRowOutcome.Update)
            .ToDictionary(row => row.RecordNumber, _ => true);
        ImportDecisions decisions = summary.Preview.Decisions with { SelectionOverrides = overrides };
        var useCase = scope.ServiceProvider.GetRequiredService<UpdateImportDecisionsUseCase>();
        Result<ImportPreviewSummary> updated = await useCase.ExecuteAsync(
            new UpdateImportDecisionsRequest(summary.Preview.PreviewId, decisions, summary.Preview.ETagToken, Guid.NewGuid().ToString("N")),
            await GetOwnerAsync(),
            CancellationToken.None);
        Assert.True(updated.IsSuccess, updated.IsSuccess ? null : $"Decision failed: {updated.Error.Code}: {updated.Error.Message}");
        return updated.Value;
    }

    /// <summary>Applies a preview through the real use case in its own scope.</summary>
    /// <param name="summary">The previewed import; its selected counts are the expectation sent with the apply.</param>
    /// <param name="key">The idempotency key; a new one when omitted.</param>
    /// <param name="overrides">
    /// Builds boundary substitutes (decorators around the real services) that replace the matching constructor
    /// dependencies of the apply use case; it receives the scope's provider so a decorator can wrap the real service.
    /// </param>
    /// <returns>The run or the failure.</returns>
    public async Task<Result<ImportRunRecord>> ApplyAsync(
        ImportPreviewSummary summary,
        string? key = null,
        Func<IServiceProvider, object[]>? overrides = null)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ActorContext owner = await GetOwnerAsync();
        using IServiceScope scope = await CreateRequestScopeAsync();
        ApplyImportPreviewUseCase useCase = overrides is null
            ? scope.ServiceProvider.GetRequiredService<ApplyImportPreviewUseCase>()
            : ActivatorUtilities.CreateInstance<ApplyImportPreviewUseCase>(scope.ServiceProvider, overrides(scope.ServiceProvider));
        var request = new ApplyImportPreviewRequest(
            summary.Preview.PreviewId,
            key ?? Guid.NewGuid().ToString("N"),
            summary.SelectedCreateRows,
            summary.SelectedUpdateRows);
        return await useCase.ExecuteAsync(request, owner, CancellationToken.None);
    }

    /// <summary>Counts the rows of every table an apply writes, so a test can prove nothing was persisted.</summary>
    /// <returns>The counts.</returns>
    public async Task<TableCounts> CountAsync()
    {
        await using PenguinPlankDbContext context = _factory.CreateContext();
        return new TableCounts(
            await context.Products.CountAsync(),
            await context.ProductVariants.CountAsync(),
            await context.EntityMappings.CountAsync(),
            await context.ProductExternalRefs.CountAsync(),
            await context.VariantExternalRefs.CountAsync(),
            await context.ImportRuns.CountAsync(),
            await context.AuditEntries.CountAsync());
    }

    /// <summary>One product of a generated export.</summary>
    /// <param name="Handle">The Shopify handle.</param>
    /// <param name="Title">The product title.</param>
    /// <param name="Description">The Body (HTML) cell.</param>
    /// <param name="Type">The Shopify Type cell.</param>
    /// <param name="Variants">The variants; one default variant when the list has a single element.</param>
    public sealed record CsvProduct(
        string Handle,
        string Title,
        string Description,
        string Type,
        IReadOnlyList<CsvVariant> Variants);

    /// <summary>One variant row of a generated export.</summary>
    /// <param name="Option">The Option1 value; ignored for the only variant of a product.</param>
    /// <param name="Sku">The SKU.</param>
    /// <param name="Price">The price.</param>
    public sealed record CsvVariant(string Option, string Sku, decimal Price);

    /// <summary>The row counts of the tables an apply writes.</summary>
    public sealed record TableCounts(
        int Products,
        int Variants,
        int Mappings,
        int ProductRefs,
        int VariantRefs,
        int Runs,
        int AuditEntries);
}
