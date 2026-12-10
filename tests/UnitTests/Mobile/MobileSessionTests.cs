using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Time.Testing;
using PenguinPlank.Contracts.Authentication;
using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Dashboard;
using PenguinPlank.Contracts.Markets;
using PenguinPlank.Contracts.Production;
using PenguinPlank.Mobile;

namespace UnitTests.Mobile;

public sealed class MobileSessionTests
{
    [Fact]
    public async Task SignIn_NonHttpsOrigin_RejectsAddressAsync()
    {
        using var session = new MobileSession(TimeProvider.System);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SignInAsync("http://example.test", "staff@example.test", "password"));
        Assert.Null(session.Actor);
    }

    [Fact]
    public async Task Events_MultiplePages_ReturnsOnlyUpcomingNonCanceledEventsAsync()
    {
        var handler = new FakeHandler();
        using var session = new MobileSession(() => handler, TimeProvider.System);
        await session.SignInAsync("https://example.test", "staff@example.test", "password");

        IReadOnlyList<EventResponse> events = await session.EventsAsync();

        Assert.Equal(["Soon", "Later"], events.Select(e => e.Name));
        Assert.Equal(2, handler.EventPages);
        Assert.True(handler.LoginHadCsrf);
        Assert.All(handler.Methods.Where(x => x.Path.StartsWith("/api/v1/events", StringComparison.Ordinal)),
            x => Assert.Equal(HttpMethod.Get, x.Method));
    }

    [Theory]
    [InlineData(0, new[] { "Soon", "Later" })]
    [InlineData(1, new[] { "Later" })]
    public async Task Events_ClockAtOrPastEventStart_FiltersByInjectedTimeAsync(int secondsAfterSoonStart, string[] expected)
    {
        var handler = new FakeHandler();
        var clock = new FakeTimeProvider(new DateTimeOffset(2098, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(secondsAfterSoonStart));
        using var session = new MobileSession(() => handler, clock);
        await session.SignInAsync("https://example.test", "staff@example.test", "password");
        IReadOnlyList<EventResponse> events = await session.EventsAsync();
        Assert.Equal(expected, events.Select(e => e.Name));
    }
    [Fact]
    public async Task Workshop_OpenBatch_ShowsLinesWithoutFetchingClosedDetailsAsync()
    {
        var handler = new FakeHandler();
        using var session = new MobileSession(() => handler, TimeProvider.System);
        await session.SignInAsync("https://example.test", "staff@example.test", "password");

        var board = await session.WorkshopAsync();

        var batch = Assert.Single(board.Batches);
        var line = Assert.Single(batch.OpenLines);
        Assert.Equal("Carpentry", batch.WorkflowName);
        Assert.Equal("SKU Tray", line.VariantLabel);
        Assert.Equal("Cutting", line.StageName);
        Assert.Equal(3, line.Quantity);
        Assert.DoesNotContain(handler.Methods, x => x.Path.EndsWith(handler.ClosedBatchId.ToString(), StringComparison.Ordinal));
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Guid _batchId = Guid.NewGuid();
        private readonly Guid _workflowId = Guid.NewGuid();
        private readonly Guid _variantId = Guid.NewGuid();
        private readonly Guid _stageId = Guid.NewGuid();
        public Guid ClosedBatchId { get; } = Guid.NewGuid();
        public int EventPages { get; private set; }
        public bool LoginHadCsrf { get; private set; }
        public List<(HttpMethod Method, string Path)> Methods { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            Methods.Add((request.Method, path));
            if (path == "/api/v1/auth/csrf")
            {
                return Json(new AntiforgeryTokenResponse { HeaderName = "X-CSRF-TOKEN", RequestToken = "token" });
            }

            if (path == "/api/v1/auth/login")
            {
                LoginHadCsrf = request.Headers.Contains("X-CSRF-TOKEN");
                return Json(new CurrentActorResponse { UserId = Guid.NewGuid(), Email = "staff@example.test", Role = "Staff" });
            }

            if (path == "/api/v1/events")
            {
                EventPages++;
                EventResponse[] items = EventPages == 1
                    ? [Event("Later", 2099, "Planned"), Event("Past", 2000, "Planned")]
                    : [Event("Soon", 2098, "Planned"), Event("Canceled", 2097, "Canceled")];
                return Json(new PagedResponse<EventResponse> { Items = items, PageNumber = EventPages, PageSize = 2, TotalCount = 4 });
            }

            if (path == "/api/v1/production-workflows")
            {
                return Page(new WorkflowResponse
                {
                    WorkflowId = _workflowId,
                    Name = "Carpentry",
                    ActiveFlag = true,
                    ETag = "1",
                    Stages = [],
                });
            }

            if (path == "/api/v1/production-batches")
            {
                return Page(
                    new ProductionBatchResponse { BatchId = _batchId, WorkflowId = _workflowId, Status = "InProgress" },
                    new ProductionBatchResponse { BatchId = ClosedBatchId, Status = "Completed" });
            }

            if (path == $"/api/v1/production-batches/{_batchId:D}")
            {
                return Json(new ProductionBatchDetailResponse
                {
                    BatchId = _batchId,
                    WorkflowId = _workflowId,
                    Status = "InProgress",
                    Stages = [new BatchStageResponse { StageId = _stageId, Name = "Cutting", SequenceOrder = 1 }],
                    Lines = [new ProductionBatchLineResponse { VariantId = _variantId, CurrentStageId = _stageId, PlannedQuantity = 3 }],
                });
            }

            if (path == "/api/v1/variants")
            {
                return Page(new VariantResponse
                {
                    VariantId = _variantId,
                    ProductId = Guid.NewGuid(),
                    Sku = "SKU",
                    Name = "Tray",
                    TrackingMode = "Quantity",
                    UnitOfMeasure = "Each",
                    Currency = "USD",
                    IsActive = true,
                    ETag = "1",
                });
            }

            if (path == "/api/v1/dashboard")
            {
                return Json(new DashboardResponse
                {
                    GeneratedAtUtc = DateTimeOffset.UtcNow,
                    NextEvents = [],
                    ProductionDeadlines = [],
                    BlockedStages = [],
                    Shortages = [],
                    MissingEquipment = [],
                    UnpackedConsumables = [],
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static Task<HttpResponseMessage> Page<T>(params T[] items) =>
            Json(new PagedResponse<T> { Items = items, TotalCount = items.Length, PageNumber = 1, PageSize = 200 });

        private static EventResponse Event(string name, int year, string status) => new()
        {
            EventId = Guid.NewGuid(),
            Name = name,
            Timezone = "UTC",
            Start = new DateTime(year, 1, 1),
            End = new DateTime(year, 1, 2),
            Status = status,
            PublicationState = "Draft",
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            ETag = "1",
        };

        private static Task<HttpResponseMessage> Json<T>(T value) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(value) });
    }
}
