using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Application.Integrations;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Integrations;
using PenguinPlank.Infrastructure.Persistence;
using static IntegrationTests.Acceptance.ImportSqlHarness;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Requirement 19.3: the catalog import apply against real SQL Server, built from the actual migrations. Each test
/// runs the real <see cref="ApplyImportPreviewUseCase"/> from the real composition root with the real
/// <c>EfImportRunStore</c>, <c>EfExternalReferenceStore</c>, <c>EfImportCatalogFactsReader</c>,
/// <c>EfImportPreviewStore</c>, and <c>EfTransactionRunner</c>. Where a test must make a row fail or hold two applies
/// at the same point, it wraps one boundary (the catalog writer or the preview store) in a decorator that forwards to
/// the real service. The tests do not assert the tracking mode of created variants.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ImportApplySqlServerTests
{
    private const string ShopifyPlatform = "Shopify";

    // The exact ImportAlreadyApplied text of ApplyImportPreviewUseCase when the claim is lost and no run is visible yet.
    private const string ApplyInFlightMessage = "The preview is already being applied.";

    private static readonly TimeSpan s_coordinationTimeout = TimeSpan.FromSeconds(30);

    private readonly ImportSqlHarness _harness;

    public ImportApplySqlServerTests(AcceptanceApiFactory factory)
    {
        _harness = new ImportSqlHarness(factory);
    }

    /// <summary>The exact ImportAlreadyApplied text when the winning run is committed and visible; ids use the "D" format.</summary>
    private static string AlreadyAppliedMessage(Guid runId) => $"The preview was already applied by import run {runId:D}.";

    /// <summary>
    /// Awaits both concurrent applies to completion. When either throws, the failure lists both outcomes so a blocked or
    /// failed sibling is visible, not only the first exception.
    /// </summary>
    private static async Task<Result<ImportRunRecord>[]> AwaitBothAsync(Task<Result<ImportRunRecord>> first, Task<Result<ImportRunRecord>> second)
    {
        Task<Result<ImportRunRecord>>[] tasks = [first, second];
        try
        {
            return await Task.WhenAll(tasks);
        }
        catch (Exception exception)
        {
            // Task.WhenAll completes only after both tasks finished, so each outcome below is final.
            string[] outcomes = [await DescribeAsync(first), await DescribeAsync(second)];
            throw new Xunit.Sdk.XunitException($"A concurrent apply threw. Apply 1: {outcomes[0]} | Apply 2: {outcomes[1]}", exception);
        }
    }

    private static async Task<string> DescribeAsync(Task<Result<ImportRunRecord>> apply)
    {
        try
        {
            return DescribeOutcome(await apply);
        }
        catch (Exception exception)
        {
            return $"threw {exception}";
        }
    }

    private static string DescribeOutcomes(IEnumerable<Result<ImportRunRecord>> results) =>
        string.Join(" | ", results.Select((result, index) => $"Apply {index + 1}: {DescribeOutcome(result)}"));

    private static string DescribeOutcome(Result<ImportRunRecord> result) =>
        result.IsSuccess ? $"succeeded with run {result.Value.RunId:D}" : $"failed with {result.Error.Code}: {result.Error.Message}";

    [Fact]
    public async Task Apply_NewProducts_CreatesDraftProductsVariantsMappingsReferencesAndRunAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        string csv = BuildCsv(TwoVariantProduct(token), DefaultProduct(token));
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, csv);
        TableCounts before = await _harness.CountAsync();

        Result<ImportRunRecord> applied = await _harness.ApplyAsync(preview);

        Assert.True(applied.IsSuccess, applied.IsSuccess ? null : $"{applied.Error.Code}: {applied.Error.Message}");
        ImportRunRecord run = applied.Value;
        Assert.Equal((2, 3, 0, 0), (run.ProductsCreated, run.VariantsCreated, run.ProductsUpdated, run.VariantsUpdated));
        Assert.Equal((5, 5), (run.MappingsCreated, run.ExternalRefsCreated));
        TableCounts after = await _harness.CountAsync();
        Assert.Equal(before.Products + 2, after.Products);
        Assert.Equal(before.Variants + 3, after.Variants);
        Assert.Equal(before.Mappings + 5, after.Mappings);
        Assert.Equal(before.ProductRefs + 2, after.ProductRefs);
        Assert.Equal(before.VariantRefs + 3, after.VariantRefs);
        Assert.Equal(before.Runs + 1, after.Runs);

        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        List<Product> products = await context.Products.Where(product => product.Name.Contains(token)).ToListAsync();
        Assert.Equal(2, products.Count);
        Assert.All(products, product => Assert.Equal(PublicationState.Draft, product.PublicationState));
        Assert.All(products, product => Assert.Null(product.InternalNotes));
        List<ProductVariant> variants = await context.ProductVariants.Where(variant => variant.Sku.Contains(token)).ToListAsync();
        Assert.Equal(3, variants.Count);
        Assert.All(variants, variant => Assert.Equal(UnitOfMeasure, variant.UnitOfMeasure));
        Assert.Equal(24.5m, variants.Single(variant => variant.Sku == $"SMALL-{token}").RetailPrice);

        // Every mapping has an external reference with the same external key on the same record.
        List<EntityMapping> mappings = await context.EntityMappings.Where(mapping => mapping.ConnectionId == connectionId).ToListAsync();
        Assert.Equal(5, mappings.Count);
        Assert.All(mappings, mapping => Assert.Equal(ShopifyPlatform, mapping.Platform));
        foreach (EntityMapping mapping in mappings.Where(mapping => mapping.OwnerType == "Product"))
        {
            Assert.Single(context.ProductExternalRefs, reference =>
                reference.ProductId == mapping.InternalId && reference.ExternalId == mapping.ExternalId && reference.Platform == ShopifyPlatform);
        }

        foreach (EntityMapping mapping in mappings.Where(mapping => mapping.OwnerType == "ProductVariant"))
        {
            Assert.Single(context.VariantExternalRefs, reference =>
                reference.VariantId == mapping.InternalId && reference.ExternalId == mapping.ExternalId && reference.Platform == ShopifyPlatform);
        }
    }

    [Fact]
    public async Task Apply_Success_WritesImportAuditEntriesAndRunInTheSameCommitAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token)));

        Result<ImportRunRecord> applied = await _harness.ApplyAsync(preview);

        ImportRunRecord run = applied.Value;
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        List<AuditEntry> tagged = await context.AuditEntries
            .Where(entry => entry.PermittedChangeSummary.Contains(run.RunId.ToString()))
            .ToListAsync();
        Assert.Equal(1, tagged.Count(entry => entry.EntityType == "Product" && entry.Action == "ProductImportCreated"));
        Assert.Equal(2, tagged.Count(entry => entry.EntityType == "ProductVariant" && entry.Action == "ProductVariantImportCreated"));
        AuditEntry runEntry = Assert.Single(tagged, entry => entry.EntityType == "ImportRun");
        Assert.Equal(run.RunId, runEntry.EntityId);
        Assert.Equal(run.AppliedByUserId, runEntry.ActorId);
        // The catalog writer's own entries for the same variants were written by the same apply.
        Guid[] variantIds = [.. await context.ProductVariants.Where(variant => variant.Sku.Contains(token)).Select(variant => variant.Id).ToListAsync()];
        Assert.Equal(2, variantIds.Length);
        foreach (Guid variantId in variantIds)
        {
            Assert.True(await context.AuditEntries.AnyAsync(entry => entry.EntityId == variantId && entry.Action == "ProductVariantCreated"));
        }
        // All of it is committed together with the preview marked applied.
        await using PenguinPlankDbContext verify = _harness.Factory.CreateContext();
        Assert.Equal(ImportPreviewStatus.Applied, (await verify.ImportPreviews.SingleAsync(row => row.Id == preview.Preview.PreviewId)).Status);
    }

    [Fact]
    public async Task Apply_FinalStepFails_RollsBackCatalogRowsAndAuditEntriesAndKeepsFailureAuditAsync()
    {
        // MarkAppliedAsync is the last step of the transaction: every row, mapping, reference, run, and audit entry has
        // already been written when it fails, so the rollback proves they share one transaction.
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token), DefaultProduct(token)));
        TableCounts before = await _harness.CountAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _harness.ApplyAsync(
            preview,
            overrides: provider => [new InterceptingImportPreviewStore(provider.GetRequiredService<IImportPreviewStore>())
            {
                FailMarkApplied = new InvalidOperationException("Simulated failure after the last write."),
            }]));

        TableCounts after = await _harness.CountAsync();
        Assert.Equal(before with { AuditEntries = before.AuditEntries + 1 }, after);
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        AuditEntry failure = await context.AuditEntries.SingleAsync(entry =>
            entry.Action == "ImportRunFailed" && entry.EntityId == preview.Preview.PreviewId);
        Assert.Equal("ImportPreview", failure.EntityType);
        Assert.Contains("ErrorCode=ImportApplyRejected", failure.PermittedChangeSummary, StringComparison.Ordinal);
        Assert.Equal(ImportPreviewStatus.Active, (await context.ImportPreviews.SingleAsync(row => row.Id == preview.Preview.PreviewId)).Status);

        // The rolled-back preview is still usable.
        Result<ImportRunRecord> retried = await _harness.ApplyAsync(preview);
        Assert.True(retried.IsSuccess, retried.IsSuccess ? null : retried.Error.Message);
        Assert.Equal(3, retried.Value.VariantsCreated);
    }

    [Fact]
    public async Task Apply_SecondRowFailsAfterFirstRowWritten_RollsBackEverythingAndReplaysTheFailureAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token), DefaultProduct(token)));
        TableCounts before = await _harness.CountAsync();
        string key = Guid.NewGuid().ToString("N");
        Func<IServiceProvider, object[]> failSecondVariant = provider => [new InterceptingCatalogWriter(provider.GetRequiredService<ICatalogWriter>())
        {
            BeforeCreateVariantAsync = (_, ordinal) => Task.FromResult<Result<Guid>?>(ordinal == 2
                ? Result.Failure<Guid>(ErrorCode.Validation, "Simulated row failure.")
                : null),
        }];

        Result<ImportRunRecord> failed = await _harness.ApplyAsync(preview, key, failSecondVariant);

        Assert.True(failed.IsFailure);
        Assert.Equal(ErrorCode.ImportApplyRejected, failed.Error.Code);
        Assert.Contains("Simulated row failure.", failed.Error.Message, StringComparison.Ordinal);
        Assert.Equal(before with { AuditEntries = before.AuditEntries + 1 }, await _harness.CountAsync());
        await using (PenguinPlankDbContext context = _harness.Factory.CreateContext())
        {
            Assert.Single(context.AuditEntries, entry => entry.Action == "ImportRunFailed" && entry.EntityId == preview.Preview.PreviewId);
            Assert.Equal(ImportPreviewStatus.Active, (await context.ImportPreviews.SingleAsync(row => row.Id == preview.Preview.PreviewId)).Status);
        }

        // The same key replays the stored failure without running the apply again.
        Result<ImportRunRecord> replayed = await _harness.ApplyAsync(preview, key);
        Assert.True(replayed.IsFailure);
        Assert.Equal(ErrorCode.ImportApplyRejected, replayed.Error.Code);
        Assert.Equal(before with { AuditEntries = before.AuditEntries + 1 }, await _harness.CountAsync());

        // A new key applies the still-active preview.
        Result<ImportRunRecord> retried = await _harness.ApplyAsync(preview);
        Assert.True(retried.IsSuccess, retried.IsSuccess ? null : retried.Error.Message);
        Assert.Equal((2, 3), (retried.Value.ProductsCreated, retried.Value.VariantsCreated));
    }

    [Fact]
    public async Task Apply_SkuTakenByAnotherCommitAfterPlanning_FailsOnTheUniqueIndexAndRollsBackAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token)));
        TableCounts before = await _harness.CountAsync();
        string takenSku = $"LARGE-{token}";
        Func<IServiceProvider, object[]> takeSkuFirst = provider => [new InterceptingCatalogWriter(provider.GetRequiredService<ICatalogWriter>())
        {
            BeforeCreateVariantAsync = async (request, _) =>
            {
                if (request.Sku != takenSku)
                {
                    return null;
                }

                // Another transaction commits the same SKU after the plan was recomputed and before this row is written.
                await InsertCompetingVariantAsync(takenSku);
                return null;
            },
        }];

        Result<ImportRunRecord> failed = await _harness.ApplyAsync(preview, overrides: takeSkuFirst);

        Assert.True(failed.IsFailure);
        Assert.Equal(ErrorCode.ImportApplyRejected, failed.Error.Code);
        TableCounts after = await _harness.CountAsync();
        // Only the competing product and variant, and the failure audit, were persisted.
        Assert.Equal(before.Products + 1, after.Products);
        Assert.Equal(before.Variants + 1, after.Variants);
        Assert.Equal(before.Mappings, after.Mappings);
        Assert.Equal(before.Runs, after.Runs);
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        Assert.Equal(1, await context.ProductVariants.CountAsync(variant => variant.Sku == takenSku));
        Assert.Equal(0, await context.ProductVariants.CountAsync(variant => variant.Sku == $"SMALL-{token}"));
    }

    [Fact]
    public async Task Apply_SameKeyTwice_ReturnsTheOriginalRunAndWritesNothingMoreAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token)));
        string key = Guid.NewGuid().ToString("N");
        Result<ImportRunRecord> first = await _harness.ApplyAsync(preview, key);
        TableCounts afterFirst = await _harness.CountAsync();

        Result<ImportRunRecord> replay = await _harness.ApplyAsync(preview, key);

        Assert.True(first.IsSuccess, first.IsSuccess ? null : first.Error.Message);
        Assert.True(replay.IsSuccess, replay.IsSuccess ? null : $"{replay.Error.Code}: {replay.Error.Message}");
        Assert.Equal(first.Value, replay.Value);
        Assert.Equal(afterFirst, await _harness.CountAsync());

        // The same key with a different payload is a conflict, not a replay.
        ImportPreviewSummary other = await _harness.CreatePreviewAsync(connectionId, BuildCsv(DefaultProduct(NewToken())));
        Result<ImportRunRecord> mismatched = await _harness.ApplyAsync(other, key);
        Assert.True(mismatched.IsFailure);
        Assert.Equal(ErrorCode.IdempotencyConflict, mismatched.Error.Code);

        // Another key on an applied preview names the original run.
        Result<ImportRunRecord> again = await _harness.ApplyAsync(preview);
        Assert.True(again.IsFailure);
        Assert.Equal(ErrorCode.ImportAlreadyApplied, again.Error.Code);
        Assert.Contains(first.Value.RunId.ToString(), again.Error.Message, StringComparison.Ordinal);

        // The run is readable through the real run store by id, preview, key, and file hash.
        using IServiceScope scope = await _harness.CreateRequestScopeAsync();
        var runs = scope.ServiceProvider.GetRequiredService<IImportRunStore>();
        Assert.Equal(first.Value, await runs.GetAsync(first.Value.RunId, CancellationToken.None));
        Assert.Equal(first.Value, await runs.FindByPreviewAsync(preview.Preview.PreviewId, CancellationToken.None));
        Assert.Equal(first.Value, await runs.FindByIdempotencyKeyAsync(key, CancellationToken.None));
        Assert.Equal(first.Value.AppliedAtUtc, await runs.FindLastAppliedAsync(connectionId, preview.Preview.FileSha256, CancellationToken.None));
    }

    [Fact]
    public async Task CreatePreview_SameKeyTwice_ReturnsTheSamePreviewAndStoresOneAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        string csv = BuildCsv(DefaultProduct(token));
        string key = Guid.NewGuid().ToString("N");
        Result<Guid> first = await _harness.TryCreatePreviewAsync(connectionId, csv, key);
        await using PenguinPlankDbContext before = _harness.Factory.CreateContext();
        int previewsBefore = await before.ImportPreviews.CountAsync();

        Result<Guid> replay = await _harness.TryCreatePreviewAsync(connectionId, csv, key);
        Result<Guid> changed = await _harness.TryCreatePreviewAsync(connectionId, csv.Replace("19.00", "20.00", StringComparison.Ordinal), key);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value, replay.Value);
        Assert.True(changed.IsFailure);
        Assert.Equal(ErrorCode.IdempotencyConflict, changed.Error.Code);
        await using PenguinPlankDbContext after = _harness.Factory.CreateContext();
        Assert.Equal(previewsBefore, await after.ImportPreviews.CountAsync());
    }

    [Fact]
    public async Task Apply_TwoConcurrentAppliesOfOnePreview_ExactlyOneWinsAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token), DefaultProduct(token)));
        TableCounts before = await _harness.CountAsync();
        var rendezvous = new AsyncRendezvous(2, "both applies about to claim the same preview");
        Func<IServiceProvider, object[]> meetBeforeClaim = provider => [new InterceptingImportPreviewStore(provider.GetRequiredService<IImportPreviewStore>())
        {
            BeforeClaimAsync = rendezvous.ArriveAsync,
        }];

        Result<ImportRunRecord>[] results = await AwaitBothAsync(
            Task.Run(() => _harness.ApplyAsync(preview, overrides: meetBeforeClaim)),
            Task.Run(() => _harness.ApplyAsync(preview, overrides: meetBeforeClaim)));

        string outcomes = DescribeOutcomes(results);
        Assert.True(results.Count(result => result.IsSuccess) == 1, "Expected exactly one winner. " + outcomes);
        Result<ImportRunRecord> winner = results.Single(result => result.IsSuccess);
        Result<ImportRunRecord> loser = results.Single(result => result.IsFailure);
        Assert.Equal(ErrorCode.ImportAlreadyApplied, loser.Error.Code);

        // Which message the loser sees depends on whether the winner had committed its run when the loser's claim lost.
        // Both are exact and complete; nothing else is accepted.
        string winnerCommitted = AlreadyAppliedMessage(winner.Value.RunId);
        Assert.True(
            string.Equals(loser.Error.Message, winnerCommitted, StringComparison.Ordinal)
                || string.Equals(loser.Error.Message, ApplyInFlightMessage, StringComparison.Ordinal),
            $"The loser message '{loser.Error.Message}' is neither '{winnerCommitted}' nor '{ApplyInFlightMessage}'.");
        TableCounts after = await _harness.CountAsync();
        Assert.Equal(before.Products + 2, after.Products);
        Assert.Equal(before.Variants + 3, after.Variants);
        Assert.Equal(before.Mappings + 5, after.Mappings);
        Assert.Equal(before.Runs + 1, after.Runs);
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        Assert.Single(context.AuditEntries, entry => entry.Action == "ImportRunFailed" && entry.EntityId == preview.Preview.PreviewId);
    }

    [Fact]
    public async Task Apply_SecondApplyAfterFirstCompleted_RejectsNamingTheWinnerRunAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token), DefaultProduct(token)));
        Result<ImportRunRecord> winner = await _harness.ApplyAsync(preview);
        Assert.True(winner.IsSuccess, winner.IsSuccess ? null : $"{winner.Error.Code}: {winner.Error.Message}");
        TableCounts afterWinner = await _harness.CountAsync();

        Result<ImportRunRecord> loser = await _harness.ApplyAsync(preview);

        Assert.True(loser.IsFailure);
        Assert.Equal(ErrorCode.ImportAlreadyApplied, loser.Error.Code);
        Assert.Equal(AlreadyAppliedMessage(winner.Value.RunId), loser.Error.Message);
        Assert.Equal(afterWinner with { AuditEntries = 0 }, (await _harness.CountAsync()) with { AuditEntries = 0 });
    }

    [Fact]
    public async Task Apply_LoserClaimsAfterWinnerCommitted_RejectsNamingTheWinnerRunAsync()
    {
        // The loser reads the preview while it is still Active, then is held at the claim until the winner has fully
        // committed. Its claim must lose, and the winner's run is visible, so the message names that run.
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token), DefaultProduct(token)));
        TableCounts before = await _harness.CountAsync();
        var loserAtClaim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var winnerCommitted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<IServiceProvider, object[]> holdLoserAtClaim = provider => [new InterceptingImportPreviewStore(provider.GetRequiredService<IImportPreviewStore>())
        {
            BeforeClaimAsync = async () =>
            {
                loserAtClaim.TrySetResult();
                await winnerCommitted.Task.WaitAsync(s_coordinationTimeout);
            },
        }];
        Task<Result<ImportRunRecord>> loserTask = Task.Run(() => _harness.ApplyAsync(preview, overrides: holdLoserAtClaim));

        Task reached = await Task.WhenAny(loserAtClaim.Task, loserTask).WaitAsync(s_coordinationTimeout);
        if (reached != loserAtClaim.Task)
        {
            Assert.Fail("The loser finished before reaching its claim: " + await DescribeAsync(loserTask));
        }

        Result<ImportRunRecord> winner;
        try
        {
            winner = await _harness.ApplyAsync(preview);
        }
        finally
        {
            // Release the loser even if the winner throws, so a failure surfaces at once instead of after the timeout.
            winnerCommitted.TrySetResult();
        }
        Result<ImportRunRecord> loser = await loserTask.WaitAsync(s_coordinationTimeout);

        Assert.True(winner.IsSuccess, winner.IsSuccess ? null : $"{winner.Error.Code}: {winner.Error.Message}");
        Assert.True(loser.IsFailure, "The loser unexpectedly succeeded.");
        Assert.Equal(ErrorCode.ImportAlreadyApplied, loser.Error.Code);
        Assert.Equal(AlreadyAppliedMessage(winner.Value.RunId), loser.Error.Message);
        TableCounts after = await _harness.CountAsync();
        Assert.Equal(before.Products + 2, after.Products);
        Assert.Equal(before.Variants + 3, after.Variants);
        Assert.Equal(before.Mappings + 5, after.Mappings);
        Assert.Equal(before.Runs + 1, after.Runs);
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        Assert.Single(context.AuditEntries, entry => entry.Action == "ImportRunFailed" && entry.EntityId == preview.Preview.PreviewId);
    }

    [Fact]
    public async Task Apply_TwoPreviewsCreatingTheSameSkuConcurrently_StoresOneVariantAndRejectsTheOtherAsync()
    {
        string token = NewToken();
        string sku = $"SHARED-{token}";
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary first = await _harness.CreatePreviewAsync(connectionId, BuildCsv(SingleSkuProduct($"first-{token}", sku)));
        ImportPreviewSummary second = await _harness.CreatePreviewAsync(connectionId, BuildCsv(SingleSkuProduct($"second-{token}", sku)));
        var rendezvous = new AsyncRendezvous(2, "both applies finished reading the catalog, before the first write");
        Func<IServiceProvider, object[]> bothCreateTogether = provider => [new InterceptingCatalogWriter(provider.GetRequiredService<ICatalogWriter>())
        {
            // Both plans were recomputed against a catalog without the SKU and neither apply has written anything yet,
            // so neither holds an uncommitted row the other's catalog read could block on. Meeting later (at the variant
            // create) would let one apply hold its new product row while the other is still reading, and deadlock the test.
            BeforeCreateProductAsync = rendezvous.ArriveAsync,
        }];

        Result<ImportRunRecord>[] results = await AwaitBothAsync(
            Task.Run(() => _harness.ApplyAsync(first, overrides: bothCreateTogether)),
            Task.Run(() => _harness.ApplyAsync(second, overrides: bothCreateTogether)));

        string outcomes = DescribeOutcomes(results);
        Assert.True(results.Count(result => result.IsSuccess) == 1, "Expected exactly one winner. " + outcomes);
        Result<ImportRunRecord> winner = results.Single(result => result.IsSuccess);
        Result<ImportRunRecord> loser = results.Single(result => result.IsFailure);
        Assert.True(loser.Error.Code == ErrorCode.ImportApplyRejected, "Unexpected loser code. " + outcomes);
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        ProductVariant stored = await context.ProductVariants.SingleAsync(variant => variant.Sku == sku);
        ProductExternalRef winnerRef = await context.ProductExternalRefs.SingleAsync(reference => reference.ProductId == stored.ProductId);
        Assert.StartsWith("p:", winnerRef.ExternalId, StringComparison.Ordinal);
        Assert.Equal(1, await context.ImportRuns.CountAsync(run => run.Id == winner.Value.RunId));
        Assert.Equal(1, await context.Products.CountAsync(product => product.Name.Contains(token)));
        AuditEntry failure = await context.AuditEntries.SingleAsync(entry => entry.Action == "ImportRunFailed"
            && (entry.EntityId == first.Preview.PreviewId || entry.EntityId == second.Preview.PreviewId));
        Assert.Contains("ErrorCode=ImportApplyRejected", failure.PermittedChangeSummary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_ReImportWithChannelChanges_UpdatesOnlyChannelOwnedFieldsAndKeepsInternalDataAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        CsvProduct original = DefaultProduct(token);
        ImportPreviewSummary firstPreview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(original), fileName: "first.csv");
        Result<ImportRunRecord> firstRun = await _harness.ApplyAsync(firstPreview);
        Assert.True(firstRun.IsSuccess, firstRun.IsSuccess ? null : firstRun.Error.Message);
        InternalSnapshot internalBefore = await EditInternalDataAsync(token);
        TableCounts countsBefore = await _harness.CountAsync();
        CsvProduct changed = original with
        {
            Title = $"Renamed {original.Title}",
            Description = "<p>New public text</p>",
            Variants = [original.Variants[0] with { Price = 31.25m }],
        };

        ImportPreviewSummary secondPreview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(changed), fileName: "second.csv");
        Assert.Equal((0, 0), (secondPreview.SelectedCreateRows, secondPreview.SelectedUpdateRows));
        secondPreview = await _harness.SelectUpdateRowsAsync(secondPreview);
        Assert.Equal((0, 1), (secondPreview.SelectedCreateRows, secondPreview.SelectedUpdateRows));
        Result<ImportRunRecord> secondRun = await _harness.ApplyAsync(secondPreview);

        Assert.True(secondRun.IsSuccess, secondRun.IsSuccess ? null : $"{secondRun.Error.Code}: {secondRun.Error.Message}");
        Assert.Equal((0, 0, 1, 1), (secondRun.Value.ProductsCreated, secondRun.Value.VariantsCreated, secondRun.Value.ProductsUpdated, secondRun.Value.VariantsUpdated));
        Assert.Equal((0, 0), (secondRun.Value.MappingsCreated, secondRun.Value.ExternalRefsCreated));
        TableCounts countsAfter = await _harness.CountAsync();
        Assert.Equal(countsBefore.Products, countsAfter.Products);
        Assert.Equal(countsBefore.Variants, countsAfter.Variants);
        Assert.Equal(countsBefore.Mappings, countsAfter.Mappings);
        Assert.Equal(countsBefore.ProductRefs, countsAfter.ProductRefs);
        Assert.Equal(countsBefore.VariantRefs, countsAfter.VariantRefs);

        InternalSnapshot internalAfter = await ReadInternalDataAsync(token);
        Assert.Equal(internalBefore, internalAfter with { Name = internalBefore.Name, Description = internalBefore.Description, RetailPrice = internalBefore.RetailPrice });
        Assert.Equal(changed.Title, internalAfter.Name);
        Assert.Equal("New public text", internalAfter.Description);
        Assert.Equal(31.25m, internalAfter.RetailPrice);
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        Assert.Contains(
            await context.AuditEntries.Where(entry => entry.PermittedChangeSummary.Contains(secondRun.Value.RunId.ToString())).ToListAsync(),
            entry => entry.Action == "ProductImportUpdated" && entry.PermittedChangeSummary.Contains("Name", StringComparison.Ordinal));

        // Importing the same file content again plans no change at all.
        ImportPreviewSummary third = await _harness.CreatePreviewAsync(connectionId, BuildCsv(changed), fileName: "third.csv");
        Assert.Equal((0, 0), (third.SelectedCreateRows, third.SelectedUpdateRows));
        Assert.Equal(1, third.OutcomeCounts[ImportRowOutcome.Unchanged]);
        Assert.Equal(0, third.OutcomeCounts[ImportRowOutcome.Create] + third.OutcomeCounts[ImportRowOutcome.Update]);
    }

    [Fact]
    public async Task Apply_ThenFactsReader_ReportsTheCreatedRecordsMappingsAndReferencesAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(TwoVariantProduct(token)));
        Result<ImportRunRecord> applied = await _harness.ApplyAsync(preview);
        Assert.True(applied.IsSuccess, applied.IsSuccess ? null : applied.Error.Message);
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        string account = (await context.IntegrationConnections.SingleAsync(connection => connection.Id == connectionId)).Account;

        using IServiceScope scope = await _harness.CreateRequestScopeAsync();
        ImportCatalogFacts facts = await scope.ServiceProvider.GetRequiredService<IImportCatalogFactsReader>()
            .LoadAsync(ShopifyPlatform, account, CancellationToken.None);

        ExistingVariantFact[] variants = [.. facts.Variants.Where(variant => variant.Sku.Contains(token, StringComparison.Ordinal))];
        Assert.Equal(2, variants.Length);
        Assert.Single(facts.Products, product => product.Name == $"Board {token}");
        Assert.Equal(3, facts.Mappings.Count(mapping => mapping.OwnerType is "Product" or "ProductVariant"
            && (mapping.InternalId == variants[0].ProductId || variants.Any(variant => variant.VariantId == mapping.InternalId))));
        Assert.Equal(3, facts.ExternalRefs.Count(reference => reference.OwnerId == variants[0].ProductId
            || variants.Any(variant => variant.VariantId == reference.OwnerId)));
    }

    [Fact]
    public async Task Mappings_DuplicateExternalKeyOrReference_AreRejectedByTheUniqueIndexesAsync()
    {
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(connectionId, BuildCsv(DefaultProduct(token)));
        Result<ImportRunRecord> applied = await _harness.ApplyAsync(preview);
        Assert.True(applied.IsSuccess, applied.IsSuccess ? null : applied.Error.Message);
        await using PenguinPlankDbContext seed = _harness.Factory.CreateContext();
        EntityMapping productMapping = await seed.EntityMappings.SingleAsync(mapping => mapping.ConnectionId == connectionId && mapping.OwnerType == "Product");
        using IServiceScope scope = await _harness.CreateRequestScopeAsync();
        var classifier = scope.ServiceProvider.GetRequiredService<IUniquenessViolationClassifier>();

        // A second mapping row for the same external key on the same connection.
        await using (PenguinPlankDbContext context = _harness.Factory.CreateContext())
        {
            context.EntityMappings.Add(new EntityMapping
            {
                Id = Guid.NewGuid(),
                ConnectionId = connectionId,
                Platform = productMapping.Platform,
                Account = productMapping.Account,
                ExternalId = productMapping.ExternalId,
                OwnerType = "Product",
                InternalId = Guid.NewGuid(),
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.True(classifier.IsUniquenessViolation(exception));
            Assert.IsType<SqlException>(exception.InnerException);
        }

        // The mapping store refuses the same external key for a different owner.
        var mappingStore = scope.ServiceProvider.GetRequiredService<IEntityMappingStore>();
        Result<EntityMappingRecord> remapped = await mappingStore.MapAsync(
            new EntityMappingRequest(connectionId, productMapping.Platform, productMapping.Account, productMapping.ExternalId, "Product", Guid.NewGuid()),
            CancellationToken.None);
        Assert.True(remapped.IsFailure);

        // A second external reference with the same platform, record, and external id, through the real store.
        await using (PenguinPlankDbContext context = _harness.Factory.CreateContext())
        {
            var store = new PenguinPlank.Infrastructure.Catalog.Import.EfExternalReferenceStore(context, scope.ServiceProvider.GetRequiredService<IIdentifierGenerator>(), TimeProvider.System);
            await store.AddProductRefAsync(productMapping.InternalId, ShopifyPlatform, productMapping.ExternalId, CancellationToken.None);
            DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
            Assert.True(classifier.IsUniquenessViolation(exception));
        }

        // The mapping and reference written by the apply are still the only ones.
        await using PenguinPlankDbContext verify = _harness.Factory.CreateContext();
        Assert.Equal(1, await verify.EntityMappings.CountAsync(mapping => mapping.ConnectionId == connectionId && mapping.ExternalId == productMapping.ExternalId));
        Assert.Equal(1, await verify.ProductExternalRefs.CountAsync(reference => reference.ProductId == productMapping.InternalId));
    }

    private static CsvProduct TwoVariantProduct(string token) => new(
        $"board-{token}",
        $"Board {token}",
        "<p>Two sizes</p>",
        "Cutting Board",
        [new CsvVariant("Small", $"SMALL-{token}", 24.5m), new CsvVariant("Large", $"LARGE-{token}", 39m)]);

    private static CsvProduct DefaultProduct(string token) => new(
        $"tray-{token}",
        $"Tray {token}",
        "<p>One size</p>",
        "Tray",
        [new CsvVariant(string.Empty, $"TRAY-{token}", 19m)]);

    private static CsvProduct SingleSkuProduct(string handle, string sku) => new(
        handle,
        $"Shared {handle}",
        "<p>Shared SKU</p>",
        "Tray",
        [new CsvVariant(string.Empty, sku, 5m)]);

    private async Task InsertCompetingVariantAsync(string sku)
    {
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var product = new Product { Id = Guid.NewGuid(), Name = "Competing " + sku, CreatedAtUtc = now, UpdatedAtUtc = now };
        context.Products.Add(product);
        context.ProductVariants.Add(new ProductVariant
        {
            Id = Guid.NewGuid(),
            ProductId = product.Id,
            Sku = sku,
            TrackingMode = TrackingMode.Quantity,
            UnitOfMeasure = UnitOfMeasure,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        await context.SaveChangesAsync();
    }

    private async Task<InternalSnapshot> EditInternalDataAsync(string token)
    {
        await using (PenguinPlankDbContext context = _harness.Factory.CreateContext())
        {
            Product product = await context.Products.SingleAsync(row => row.Name == $"Tray {token}");
            ProductVariant variant = await context.ProductVariants.SingleAsync(row => row.Sku == $"TRAY-{token}");
            product.InternalNotes = "private supplier note";
            product.PublicationState = PublicationState.PublicApproved;
            variant.WholesalePrice = 12.34m;
            variant.Finish = "Hand-rubbed oil";
            variant.CasePack = 6;
            variant.Name = "Internal variant label";
            await context.SaveChangesAsync();
        }

        return await ReadInternalDataAsync(token);
    }

    private async Task<InternalSnapshot> ReadInternalDataAsync(string token)
    {
        await using PenguinPlankDbContext context = _harness.Factory.CreateContext();
        Product product = await context.Products.AsNoTracking().SingleAsync(row => row.Name.EndsWith($"Tray {token}"));
        ProductVariant variant = await context.ProductVariants.AsNoTracking().SingleAsync(row => row.Sku == $"TRAY-{token}");
        return new InternalSnapshot(
            product.Name,
            product.PublicDescription,
            variant.RetailPrice,
            product.InternalNotes,
            product.PublicationState,
            product.ActiveFlag,
            variant.TrackingMode,
            variant.UnitOfMeasure,
            variant.WholesalePrice,
            variant.Finish,
            variant.CasePack,
            variant.Name,
            variant.ActiveFlag,
            variant.ProductId);
    }

    private sealed record InternalSnapshot(
        string Name,
        string? Description,
        decimal? RetailPrice,
        string? InternalNotes,
        PublicationState PublicationState,
        bool ProductActive,
        TrackingMode TrackingMode,
        string UnitOfMeasure,
        decimal? WholesalePrice,
        string? Finish,
        int? CasePack,
        string? VariantName,
        bool VariantActive,
        Guid ProductId);
}
