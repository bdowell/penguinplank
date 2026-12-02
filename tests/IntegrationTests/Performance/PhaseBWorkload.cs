using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PenguinPlank.Infrastructure.Persistence.ReferenceData;

namespace IntegrationTests.Performance;

/// <summary>
/// The repeatable per-user Phase B workload (task 17.2; requirements 18.13 and 18.14). Each iteration issues
/// eight reads (dashboard, search, balances, ledger movements, batch list and detail, sale detail) and one
/// mutation, rotating through a stock receipt, a transfer, a sale and a production-batch creation. Every
/// user mutates only its own slice of variants so the run measures latency, not concurrency conflicts.
/// All randomness comes from the injected <see cref="Random"/>.
/// </summary>
internal sealed class PhaseBWorkload
{
    /// <summary>The number of reads issued per iteration.</summary>
    public const int ReadsPerIteration = 8;

    private const string CsrfHeaderName = "X-CSRF-TOKEN";
    private const string IdempotencyHeaderName = "Idempotency-Key";
    private const int PageSize = 50;
    private const int MutationShapeCount = 4;
    private static readonly Guid s_workshop = PhaseBReferenceData.WorkshopLocationId;
    private static readonly Guid s_quarantine = PhaseBReferenceData.QuarantineLocationId;

    private readonly HttpClient _client;
    private readonly string _csrfToken;
    private readonly LatencyRecorder _recorder;
    private readonly Random _random;
    private readonly Guid _workflowId;
    private readonly List<Guid> _variantIds;
    private readonly IReadOnlyList<Guid> _saleIds;
    private readonly IReadOnlyList<Guid> _batchIds;
    private readonly ConcurrentQueue<string> _failures;

    public PhaseBWorkload(
        HttpClient client,
        string csrfToken,
        LatencyRecorder recorder,
        Random random,
        int userIndex,
        int userCount,
        PhaseBDatasetSample sample,
        IReadOnlyList<Guid> saleIds,
        IReadOnlyList<Guid> batchIds,
        ConcurrentQueue<string> failures)
    {
        _client = client;
        _csrfToken = csrfToken;
        _recorder = recorder;
        _random = random;
        _workflowId = sample.WorkflowId;
        _saleIds = saleIds;
        _batchIds = batchIds;
        _failures = failures;
        _variantIds = [.. sample.QuantityVariantIds.Where((_, index) => index % userCount == userIndex)];
        if (_variantIds.Count == 0)
        {
            throw new InvalidOperationException(
                $"The dataset has {sample.QuantityVariantIds.Count} quantity variant(s) but {userCount} users; every user needs its own slice.");
        }
    }

    /// <summary>Runs one workload iteration: eight reads, then one mutation.</summary>
    /// <param name="iteration">The zero-based iteration number for this user.</param>
    /// <returns>A task that completes when the iteration has been recorded.</returns>
    public async Task RunIterationAsync(int iteration)
    {
        await ReadAsync("GET /dashboard", "/api/v1/dashboard").ConfigureAwait(false);
        await ReadAsync("GET /search", $"/api/v1/search?q={CatalogDatasetSpec.SkuPrefix}{_random.Next(0, 99):D4}&pageSize={PageSize}").ConfigureAwait(false);
        await ReadAsync("GET /inventory/balances?variantId", $"/api/v1/inventory/balances?variantId={Pick(_variantIds)}").ConfigureAwait(false);
        await ReadAsync("GET /inventory/balances?locationId (page)", $"/api/v1/inventory/balances?locationId={s_workshop}&page={_random.Next(1, 20)}&pageSize={PageSize}").ConfigureAwait(false);
        await ReadAsync("GET /inventory/movements?variantId", $"/api/v1/inventory/movements?variantId={Pick(_variantIds)}&pageSize={PageSize}").ConfigureAwait(false);
        await ReadAsync("GET /production-batches (page)", $"/api/v1/production-batches?pageSize={PageSize}").ConfigureAwait(false);
        await ReadAsync("GET /production-batches/{id}", $"/api/v1/production-batches/{Pick(_batchIds)}").ConfigureAwait(false);
        await ReadAsync("GET /sales/{id}", $"/api/v1/sales/{Pick(_saleIds)}").ConfigureAwait(false);

        switch (iteration % MutationShapeCount)
        {
            case 0:
                await PostAsync("POST /inventory/receipts", "/api/v1/inventory/receipts", new
                {
                    locationId = s_workshop,
                    lines = new[] { new { variantId = Pick(_variantIds), quantity = 3 } },
                }).ConfigureAwait(false);
                break;
            case 1:
                await PostAsync("POST /inventory/transfers", "/api/v1/inventory/transfers", new
                {
                    sourceLocationId = s_workshop,
                    destinationLocationId = s_quarantine,
                    lines = new[] { new { variantId = Pick(_variantIds), quantity = 1 } },
                }).ConfigureAwait(false);
                break;
            case 2:
                await PostAsync("POST /sales", "/api/v1/sales", SaleBody(Pick(_variantIds))).ConfigureAwait(false);
                break;
            default:
                await PostAsync("POST /production-batches", "/api/v1/production-batches", BatchBody(Pick(_variantIds))).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>Builds a one-line sale request for a quantity-tracked variant.</summary>
    /// <param name="variantId">The variant sold.</param>
    /// <returns>The request body.</returns>
    public static object SaleBody(Guid variantId) => new
    {
        saleDate = "2031-06-07",
        channel = "Market",
        paymentMethod = "Card",
        locationId = s_workshop,
        lines = new[]
        {
            new { variantId, pieceId = (Guid?)null, quantity = 1, unitPrice = 10m, lineDiscount = 0m, tax = 0m },
        },
    };

    /// <summary>Builds a one-line production-batch request.</summary>
    /// <param name="variantId">The variant produced.</param>
    /// <param name="workflowId">The workflow the batch follows.</param>
    /// <returns>The request body.</returns>
    public static object BatchBody(Guid variantId, Guid workflowId) => new
    {
        workflowId,
        targetDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        priority = 2,
        lines = new[] { new { variantId, quantity = 2 } },
    };

    private object BatchBody(Guid variantId) => BatchBody(variantId, _workflowId);

    private Guid Pick(List<Guid> pool) => pool[_random.Next(pool.Count)];

    private Guid Pick(IReadOnlyList<Guid> pool) => pool[_random.Next(pool.Count)];

    private Task ReadAsync(string name, string url) =>
        _recorder.MeasureAsync(name, OperationKind.Read, async () =>
        {
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            return await SendAsync(name, request, HttpStatusCode.OK).ConfigureAwait(false);
        });

    private Task PostAsync(string name, string url, object body) =>
        _recorder.MeasureAsync(name, OperationKind.Mutation, async () =>
        {
            using HttpRequestMessage request = new(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
            request.Headers.Add(CsrfHeaderName, _csrfToken);
            request.Headers.Add(IdempotencyHeaderName, Guid.NewGuid().ToString("N"));
            return await SendAsync(name, request, HttpStatusCode.Created).ConfigureAwait(false);
        });

    private async Task<bool> SendAsync(string name, HttpRequestMessage request, HttpStatusCode expected)
    {
        using HttpResponseMessage response = await _client.SendAsync(request).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (response.StatusCode == expected)
        {
            return true;
        }

        _failures.Enqueue($"{name}: expected {(int)expected} but received {(int)response.StatusCode}: {Truncate(body)}");
        return false;
    }

    private static string Truncate(string text) => text.Length <= 300 ? text : text[..300];

    /// <summary>Reads the id property of a created-resource response.</summary>
    /// <param name="json">The response body.</param>
    /// <param name="propertyName">The property holding the id.</param>
    /// <returns>The id.</returns>
    public static Guid ReadId(string json, string propertyName)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty(propertyName).GetGuid();
    }
}
