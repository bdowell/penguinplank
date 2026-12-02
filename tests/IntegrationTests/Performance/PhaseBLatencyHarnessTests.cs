using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using IntegrationTests.Acceptance;
using IntegrationTests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using PenguinPlank.Infrastructure.Persistence;
using Xunit.Abstractions;

namespace IntegrationTests.Performance;

/// <summary>
/// The opt-in Phase B latency verification harness (task 17.2; requirements 18.13 and 18.14). It extends the
/// Phase A catalog harness: the same isolated, migrated SQL Server database, catalog dataset, ten signed-in
/// sessions, <see cref="LatencyRecorder"/> and per-endpoint p95 evaluation (reads under 500 ms, mutations under
/// one second), but it drives stock, sale, production-batch, search and dashboard operations
/// (<see cref="PhaseBWorkload"/>) over a database that also holds opening stock, sales and batches. After the
/// run the ledger is replayed against the balances, so a fast run that corrupted stock still fails.
/// </summary>
/// <remarks>
/// The test is skipped unless <c>PENGUINPLANK_RUN_PERFORMANCE=1</c>. Optional knobs match the catalog harness:
/// <c>PENGUINPLANK_PERF_SCALE=smoke</c>, <c>PENGUINPLANK_PERF_ITERATIONS</c> and
/// <c>PENGUINPLANK_PERF_REPORT_DIR</c>. The harness raises the login and costly-route rate limits on its own
/// host because ten sessions share one address and one account each; the limiter stays enabled, and the
/// measurement is of the service, not of the limiter.
/// </remarks>
[Collection(CatalogPerformanceTestGroup.Name)]
[Trait("Category", PerformanceFactAttribute.TraitCategory)]
public sealed class PhaseBLatencyHarnessTests
{
    private const int DefaultIterationsPerUser = 40;
    private const int WarmUpIterationsPerUser = 4;
    private const int RandomSeed = 20260201;
    private const int SeedSaleCount = 20;
    private const int SeedBatchCount = 20;
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly ITestOutputHelper _output;

    public PhaseBLatencyHarnessTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [PerformanceFact]
    public async Task PhaseBApi_TenConcurrentUsersOnSeededDataset_MeetsDocumentedLatencyTargetsAsync()
    {
        bool smoke = string.Equals(
            Environment.GetEnvironmentVariable("PENGUINPLANK_PERF_SCALE"), "smoke", StringComparison.OrdinalIgnoreCase);
        CatalogDatasetSpec spec = smoke ? CatalogDatasetSpec.Smoke : CatalogDatasetSpec.Reference;
        int iterations = int.TryParse(
            Environment.GetEnvironmentVariable("PENGUINPLANK_PERF_ITERATIONS"),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out int configured) && configured > 0
            ? configured
            : DefaultIterationsPerUser;
        int users = CatalogLatencyTargets.ConcurrentUsers;

        AcceptanceApiFactory factory = new();
        try
        {
            await factory.InitializeAsync();
            await CatalogDatasetSeeder.SeedAsync(factory.ConnectionString, spec, CancellationToken.None);
            CatalogDatasetSample catalog = await CatalogDatasetSeeder.LoadSampleAsync(factory.ConnectionString, CancellationToken.None);
            PhaseBDatasetSample sample;
            await using (PenguinPlankDbContext context = factory.CreateContext())
            {
                sample = await PhaseBDatasetSeeder.SeedAsync(context, catalog, CancellationToken.None);
            }

            string sqlVersion = await ReadSqlServerVersionAsync(factory.ConnectionString);

            using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("RateLimiting:LoginPermitLimit", "1000");
                builder.UseSetting("RateLimiting:CostlyPermitLimit", "1000000");
                builder.UseSetting("Logging:LogLevel:Default", "Warning");
            });

            await BootstrapOwnerAsync(host);
            List<(HttpClient Client, string CsrfToken)> sessions = [];
            for (int index = 0; index < users; index++)
            {
                sessions.Add(await SignInOwnerAsync(host));
            }

            try
            {
                (IReadOnlyList<Guid> saleIds, IReadOnlyList<Guid> batchIds) =
                    await SeedSalesAndBatchesAsync(sessions[0], sample);

                LatencyRecorder warmUp = new(TimeProvider.System);
                await RunUsersAsync(sessions, warmUp, sample, saleIds, batchIds, WarmUpIterationsPerUser, new ConcurrentQueue<string>());

                LatencyRecorder recorder = new(TimeProvider.System);
                ConcurrentQueue<string> failures = new();
                await RunUsersAsync(sessions, recorder, sample, saleIds, batchIds, iterations, failures);

                IReadOnlyList<TargetEvaluation> evaluations = CatalogLatencyTargets.EvaluateEndpoints(recorder.Samples);
                PerformanceRun run = new(
                    ReferenceEnvironmentInfo.Capture(sqlVersion), spec, users, iterations, recorder.Samples, evaluations);
                string report = PerformanceReportFormatter.Format(run)
                    .Replace("# Catalog latency run", "# Phase B latency run", StringComparison.Ordinal);
                await WriteReportAsync(report);

                Assert.True(
                    recorder.FailureCount() == 0,
                    $"{recorder.FailureCount()} request(s) did not return the expected status, so the latencies are not valid evidence. First failures: "
                    + string.Join(" | ", failures.Take(5)));
                Assert.True(
                    evaluations.All(evaluation => evaluation.Passed),
                    CatalogLatencyTargets.DescribeAll(evaluations));

                IReadOnlyList<LedgerMismatch> mismatches =
                    await LedgerReconciliation.FindMismatchesAsync(factory.ConnectionString, CancellationToken.None);
                Assert.True(
                    mismatches.Count == 0,
                    "The ledger replay differs from the balances after the load run: " + string.Join("; ", mismatches.Take(5)));
            }
            finally
            {
                foreach ((HttpClient client, _) in sessions)
                {
                    client.Dispose();
                }
            }
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }

    private static async Task<(IReadOnlyList<Guid> SaleIds, IReadOnlyList<Guid> BatchIds)> SeedSalesAndBatchesAsync(
        (HttpClient Client, string CsrfToken) session,
        PhaseBDatasetSample sample)
    {
        List<Guid> saleIds = [];
        List<Guid> batchIds = [];
        for (int index = 0; index < SeedSaleCount; index++)
        {
            Guid variantId = sample.QuantityVariantIds[index % sample.QuantityVariantIds.Count];
            string body = await PostSeedAsync(session, "/api/v1/sales", PhaseBWorkload.SaleBody(variantId));
            saleIds.Add(PhaseBWorkload.ReadId(body, "saleId"));
        }

        for (int index = 0; index < SeedBatchCount; index++)
        {
            Guid variantId = sample.QuantityVariantIds[index % sample.QuantityVariantIds.Count];
            string body = await PostSeedAsync(
                session, "/api/v1/production-batches", PhaseBWorkload.BatchBody(variantId, sample.WorkflowId));
            batchIds.Add(PhaseBWorkload.ReadId(body, "id"));
        }

        return (saleIds, batchIds);
    }

    private static async Task<string> PostSeedAsync((HttpClient Client, string CsrfToken) session, string url, object body)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add(CsrfHeaderName, session.CsrfToken);
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using HttpResponseMessage response = await session.Client.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Seeding POST {url} returned {(int)response.StatusCode}: {text}");
        return text;
    }

    private static async Task RunUsersAsync(
        List<(HttpClient Client, string CsrfToken)> sessions,
        LatencyRecorder recorder,
        PhaseBDatasetSample sample,
        IReadOnlyList<Guid> saleIds,
        IReadOnlyList<Guid> batchIds,
        int iterations,
        ConcurrentQueue<string> failures)
    {
        TaskCompletionSource startGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<Task> userTasks = [];
        for (int userIndex = 0; userIndex < sessions.Count; userIndex++)
        {
            PhaseBWorkload workload = new(
                sessions[userIndex].Client,
                sessions[userIndex].CsrfToken,
                recorder,
                new Random(RandomSeed + userIndex),
                userIndex,
                sessions.Count,
                sample,
                saleIds,
                batchIds,
                failures);
            userTasks.Add(RunUserAsync(workload, iterations, startGate.Task));
        }

        // Release every user at once so the measured window really has ten concurrent sessions.
        startGate.SetResult();
        await Task.WhenAll(userTasks);
    }

    private static async Task RunUserAsync(PhaseBWorkload workload, int iterations, Task startGate)
    {
        await startGate;
        for (int iteration = 0; iteration < iterations; iteration++)
        {
            await workload.RunIterationAsync(iteration);
        }
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task BootstrapOwnerAsync(WebApplicationFactory<Program> host)
    {
        using HttpClient client = CreateClient(host);
        string csrf = await AcceptanceApiSession.FetchCsrfTokenAsync(client);
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/owner-bootstrap");
        request.Headers.Add(CsrfHeaderName, csrf);
        using HttpResponseMessage response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    private static async Task<(HttpClient Client, string CsrfToken)> SignInOwnerAsync(WebApplicationFactory<Program> host)
    {
        HttpClient client = CreateClient(host);
        await AcceptanceApiSession.SignInAsync(client, AcceptanceApiFactory.OwnerEmail, AcceptanceApiFactory.OwnerPassword);
        string csrf = await AcceptanceApiSession.FetchCsrfTokenAsync(client);
        return (client, csrf);
    }

    private static async Task<string> ReadSqlServerVersionAsync(string connectionString)
    {
        await using SqlConnection connection = new(connectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new("SELECT @@VERSION", connection);
        string version = (string?)await command.ExecuteScalarAsync() ?? "unknown";
        return version.Split('\n')[0].Trim();
    }

    private async Task WriteReportAsync(string report)
    {
        string directory = Environment.GetEnvironmentVariable("PENGUINPLANK_PERF_REPORT_DIR") is { Length: > 0 } configured
            ? configured
            : Path.GetTempPath();
        Directory.CreateDirectory(directory);
        string stamp = TimeProvider.System.GetUtcNow().ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        string path = Path.Combine(directory, $"phaseb-latency-{stamp}.md");
        await File.WriteAllTextAsync(path, report);
        _output.WriteLine(report);
        _output.WriteLine($"Report written to {path}");
    }
}
