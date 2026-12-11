using PenguinPlank.Web.Api;
using PenguinPlank.Web.Operations;

namespace PenguinPlank.UnitTests.Web;

public sealed class BulkAdvanceRunnerTests
{
    private static readonly Guid s_cut = Guid.NewGuid();
    private static readonly Guid s_sand = Guid.NewGuid();
    private static readonly IReadOnlyList<StageOption> s_stages = [new(s_cut, "Cut"), new(s_sand, "Sand")];

    private readonly FakeAdvanceService _service = new();
    private readonly BulkAdvanceRunner _runner;

    public BulkAdvanceRunnerTests() => _runner = new BulkAdvanceRunner(_service, new SequentialKeys());

    [Fact]
    public async Task RunAsync_AllSucceed_AdvancesEachLineOnceInOrderWithOwnKeyAndETagAsync()
    {
        QueueRow[] rows = [Row("a"), Row("b"), Row("c")];

        BulkRunResult result = await _runner.RunAsync(PlanOf(rows), null, CancellationToken.None);

        Assert.Equal(rows.Select(row => row.Line.LineId), _service.Calls.Select(call => call.Line.LineId));
        Assert.Equal(["a", "b", "c"], _service.Calls.Select(call => call.Line.ETag));
        Assert.Equal(3, _service.Calls.Select(call => call.IdempotencyKey).Distinct().Count());
        Assert.Equal(3, result.Succeeded.Count);
        Assert.Empty(result.Failed);
        Assert.Empty(result.Stale);
        Assert.Equal(1, _service.MaxConcurrency);
    }

    [Fact]
    public async Task RunAsync_Always_SendsNoOverrideReasonAsync()
    {
        await _runner.RunAsync(PlanOf(Row("a"), Row("b")), null, CancellationToken.None);

        Assert.All(_service.Calls, call => Assert.Null(call.OverrideReason));
    }

    [Fact]
    public async Task RunAsync_EmptyPlan_ReturnsEmptyResultAndReportsZeroOfZeroAsync()
    {
        var progress = new RecordingProgress();

        BulkRunResult result = await _runner.RunAsync(PlanOf(), progress, CancellationToken.None);

        Assert.Empty(result.Outcomes);
        Assert.Empty(_service.Calls);
        Assert.Equal([new BulkProgress(0, 0)], progress.Reports);
    }

    [Fact]
    public async Task RunAsync_Progress_ReportsBeforeFirstAndAfterEachLineAsync()
    {
        var progress = new RecordingProgress();

        await _runner.RunAsync(PlanOf(Row("a"), Row("b")), progress, CancellationToken.None);

        Assert.Equal([new BulkProgress(0, 2), new BulkProgress(1, 2), new BulkProgress(2, 2)], progress.Reports);
    }

    [Fact]
    public async Task RunAsync_LineFails_ContinuesWithRemainingLinesAsync()
    {
        QueueRow first = Row("a");
        QueueRow second = Row("b");
        _service.Script(first.Line.LineId, Failure(AdvanceFailure.Connectivity, ApiErrorKind.Connectivity));

        BulkRunResult result = await _runner.RunAsync(PlanOf(first, second), null, CancellationToken.None);

        Assert.Equal(2, _service.Calls.Count);
        Assert.Equal(first.Line.LineId, Assert.Single(result.Failed).LineId);
        Assert.Equal(second.Line.LineId, Assert.Single(result.Succeeded).LineId);
    }

    [Fact]
    public async Task RetryFailedAsync_ConnectivityFailure_RetriesWithSameKeyAndCombinesResultsAsync()
    {
        QueueRow failing = Row("a");
        QueueRow good = Row("b");
        _service.Script(failing.Line.LineId, Failure(AdvanceFailure.Connectivity, ApiErrorKind.Connectivity));
        BulkRunResult first = await _runner.RunAsync(PlanOf(failing, good), null, CancellationToken.None);
        _service.Calls.Clear();

        BulkRunResult retried = await _runner.RetryFailedAsync(first, null, CancellationToken.None);

        AdvanceRequest call = Assert.Single(_service.Calls);
        Assert.Equal(failing.Line.LineId, call.Line.LineId);
        Assert.Equal(_service.KeysFor(failing.Line.LineId)[0], call.IdempotencyKey);
        Assert.Equal(2, retried.Succeeded.Count);
        Assert.Empty(retried.Failed);
        Assert.Equal([failing.Line.LineId, good.Line.LineId], retried.Outcomes.Select(outcome => outcome.LineId));
    }

    [Fact]
    public async Task RetryFailedAsync_ServerErrorRejection_KeepsKeyAndRetriesAsync()
    {
        QueueRow failing = Row("a");
        _service.Script(failing.Line.LineId, Failure(AdvanceFailure.Rejected, ApiErrorKind.Server));
        BulkRunResult first = await _runner.RunAsync(PlanOf(failing), null, CancellationToken.None);

        BulkRunResult retried = await _runner.RetryFailedAsync(first, null, CancellationToken.None);

        List<string> keys = _service.KeysFor(failing.Line.LineId);
        Assert.Equal(2, keys.Count);
        Assert.Equal(keys[0], keys[1]);
        Assert.Single(retried.Succeeded);
    }

    [Fact]
    public async Task RetryFailedAsync_DefiniteRejection_IsNotRetriedAsync()
    {
        QueueRow rejected = Row("a");
        _service.Script(rejected.Line.LineId, Failure(AdvanceFailure.Rejected, ApiErrorKind.Validation));
        BulkRunResult first = await _runner.RunAsync(PlanOf(rejected), null, CancellationToken.None);

        BulkRunResult retried = await _runner.RetryFailedAsync(first, null, CancellationToken.None);

        Assert.Single(_service.Calls);
        Assert.Single(retried.Failed);
    }

    [Fact]
    public async Task RetryFailedAsync_StaleAndSucceededLines_AreNeverCalledAgainAsync()
    {
        QueueRow stale = Row("a");
        QueueRow good = Row("b");
        _service.Script(stale.Line.LineId, Failure(AdvanceFailure.Stale, ApiErrorKind.StaleVersion));
        BulkRunResult first = await _runner.RunAsync(PlanOf(stale, good), null, CancellationToken.None);
        _service.Calls.Clear();
        var progress = new RecordingProgress();

        BulkRunResult retried = await _runner.RetryFailedAsync(first, progress, CancellationToken.None);

        Assert.Empty(_service.Calls);
        Assert.Equal([new BulkProgress(0, 0)], progress.Reports);
        Assert.Single(retried.Stale);
        Assert.Single(retried.Succeeded);
    }

    [Fact]
    public async Task RunAsync_CancelledBeforeStart_ReturnsEmptyResultWithoutCallsAsync()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        BulkRunResult result = await _runner.RunAsync(PlanOf(Row("a")), null, source.Token);

        Assert.Empty(result.Outcomes);
        Assert.Empty(_service.Calls);
    }

    [Fact]
    public async Task RunAsync_CancelledBetweenLines_StopsAndReturnsResultsSoFarAsync()
    {
        using var source = new CancellationTokenSource();
        _service.AfterCall = source.Cancel;

        BulkRunResult result = await _runner.RunAsync(PlanOf(Row("a"), Row("b"), Row("c")), null, source.Token);

        Assert.Single(_service.Calls);
        Assert.Single(result.Succeeded);
    }

    private static BulkAdvancePlan PlanOf(params QueueRow[] rows) =>
        new(rows, [], rows.Sum(row => row.Line.Quantity));

    private static AdvanceOutcome Failure(AdvanceFailure failure, ApiErrorKind kind) =>
        new(null, failure, new ApiError(kind, null, null, "title", null, null));

    private static QueueRow Row(string eTag)
    {
        Guid batchId = Guid.NewGuid();
        BoardLine line = new(
            batchId, Guid.NewGuid(), "Board", 1, s_cut, "Cut", s_sand, "Sand",
            null, eTag, 0, null, false, false, false, Guid.NewGuid());
        BoardBatch batch = new(batchId, Guid.Empty, "Boards", "Planned", 0, null, 1, 0, false, false, [line], s_stages);
        return new QueueRow(line, batch, "Board", null, null, 1, 2, QueueReadiness.Ready, new WaitStatus(false, string.Empty));
    }

    private sealed class FakeAdvanceService : ILineAdvanceService
    {
        private readonly Dictionary<Guid, Queue<AdvanceOutcome>> _scripts = [];
        private int _inFlight;

        public List<AdvanceRequest> Calls { get; } = [];

        public int MaxConcurrency { get; private set; }

        public Action? AfterCall { get; set; }

        public void Script(Guid lineId, params AdvanceOutcome[] outcomes) => _scripts[lineId] = new Queue<AdvanceOutcome>(outcomes);

        public List<string> KeysFor(Guid lineId) =>
            [.. Calls.Where(call => call.Line.LineId == lineId).Select(call => call.IdempotencyKey)];

        public async Task<AdvanceOutcome> AdvanceAsync(AdvanceRequest request, CancellationToken cancellationToken)
        {
            _inFlight++;
            MaxConcurrency = Math.Max(MaxConcurrency, _inFlight);
            Calls.Add(request);
            await Task.Yield();
            _inFlight--;
            AfterCall?.Invoke();
            return _scripts.TryGetValue(request.Line.LineId, out Queue<AdvanceOutcome>? queue) && queue.Count > 0
                ? queue.Dequeue()
                : new AdvanceOutcome(null, AdvanceFailure.None, null);
        }
    }

    private sealed class RecordingProgress : IProgress<BulkProgress>
    {
        public List<BulkProgress> Reports { get; } = [];

        public void Report(BulkProgress value) => Reports.Add(value);
    }

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }
}
