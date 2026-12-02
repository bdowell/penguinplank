using PenguinPlank.Contracts.Markets;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Markets;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Pure view-model behavior behind the Event pages: drafts, status actions, return lines, and key reuse.</summary>
public sealed class EventViewModelTests
{
    private static readonly Guid s_variantA = Guid.Parse("11111111-0000-0000-0000-00000000000a");
    private static readonly Guid s_variantB = Guid.Parse("11111111-0000-0000-0000-00000000000b");
    private static readonly Guid s_piece = Guid.Parse("22222222-0000-0000-0000-000000000001");

    [Fact]
    public void Validate_EmptyDraft_ReportsEveryRequiredField()
    {
        EventDraft draft = new() { Timezone = string.Empty };

        IReadOnlyList<string> problems = draft.Validate();

        Assert.Equal(
            ["Name is required.", "Venue is required.", "Timezone is required.", "Start is required.", "End is required."],
            problems);
    }

    [Fact]
    public void NewDraft_Timezone_DefaultsToTheBusinessTimezone()
    {
        Assert.Equal("America/Los_Angeles", new EventDraft().Timezone);
    }

    [Fact]
    public void Validate_EndBeforeStartOrNegativeFee_ReportsBoth()
    {
        var draft = ValidDraft();
        draft.End = draft.Start!.Value.AddHours(-1);
        draft.BoothFee = -1m;

        IReadOnlyList<string> problems = draft.Validate();

        Assert.Equal(["End must not be before the start.", "Fees must not be negative."], problems);
    }

    [Fact]
    public void ToContract_StaffSession_OmitsFeesAndTrimsText()
    {
        var draft = ValidDraft();
        draft.Name = "  Fair ";
        draft.Address = "   ";
        draft.BoothFee = 50m;

        EventContract staff = draft.ToContract(includeFees: false);
        EventContract owner = draft.ToContract(includeFees: true);

        Assert.Equal("Fair", staff.Name);
        Assert.Null(staff.Address);
        Assert.Null(staff.BoothFee);
        Assert.Equal(50m, owner.BoothFee);
    }

    [Theory]
    [InlineData("Planned", new[] { "Applied", "Accepted" })]
    [InlineData("Applied", new[] { "Planned", "Accepted" })]
    [InlineData("Accepted", new[] { "InProgress" })]
    [InlineData("InProgress", new string[0])]
    [InlineData("Closed", new string[0])]
    [InlineData("Canceled", new string[0])]
    public void NextStatuses_ByStatus_OffersOnlyForwardActions(string status, string[] expected)
    {
        Assert.Equal(expected, EventStatusActions.NextStatuses(status));
    }

    [Theory]
    [InlineData("Closed", true)]
    [InlineData("Canceled", true)]
    [InlineData("InProgress", false)]
    public void IsFinal_ByStatus_IdentifiesTerminalEvents(string status, bool expected)
    {
        Assert.Equal(expected, EventStatusActions.IsFinal(status));
        Assert.Equal(!expected, EventStatusActions.AllowsStockMovement(status));
    }

    [Fact]
    public void Build_QuantitiesAndPieces_ProducesLinesAndIgnoresZeroAndUnselected()
    {
        ReturnRow[] rows =
        [
            new(s_variantA, "Plank", 5, []),
            new(s_variantB, "Bowl", 2, [s_piece]),
        ];

        ReturnStockContract? request = ReturnLineBuilder.Build(
            rows,
            new Dictionary<Guid, int> { [s_variantA] = 9 },
            new HashSet<Guid> { s_piece });

        Assert.NotNull(request);
        Assert.Collection(
            request.Lines!,
            line =>
            {
                Assert.Equal(s_variantA, line.VariantId);
                Assert.Equal(5, line.Quantity);
                Assert.Null(line.PieceId);
            },
            line =>
            {
                Assert.Equal(s_variantB, line.VariantId);
                Assert.Equal(s_piece, line.PieceId);
                Assert.Equal(1, line.Quantity);
            });
    }

    [Fact]
    public void Build_NothingEntered_ReturnsNull()
    {
        ReturnStockContract? request = ReturnLineBuilder.Build(
            [new ReturnRow(s_variantA, "Plank", 5, [])],
            new Dictionary<Guid, int> { [s_variantA] = 0 },
            new HashSet<Guid>());

        Assert.Null(request);
    }

    [Fact]
    public async Task RunAsync_ConnectivityLossThenSameCommand_ReusesKeyAsync()
    {
        var session = new MarketCommandSession(new SequentialKeys());
        var keys = new List<string>();
        Task<ApiResult> Fail(string key, CancellationToken token)
        {
            keys.Add(key);
            return Task.FromResult(ApiResult.Failure(new ApiError(ApiErrorKind.Connectivity, null, null, "offline", null, null)));
        }

        Task<ApiResult> Succeed(string key, CancellationToken token)
        {
            keys.Add(key);
            return Task.FromResult(ApiResult.Success());
        }

        await session.RunAsync("pack:a", Fail);
        Assert.Equal(MarketCommandStatus.Unsaved, session.Status);
        await session.RunAsync("pack:a", Succeed);
        await session.RunAsync("pack:a", Succeed);

        Assert.Equal(["key-1", "key-1", "key-2"], keys);
        Assert.Equal(MarketCommandStatus.Succeeded, session.Status);
    }

    [Fact]
    public async Task RunAsync_DifferentCommandAfterFailure_GetsNewKeyAndStaleIsReportedAsync()
    {
        var session = new MarketCommandSession(new SequentialKeys());
        var keys = new List<string>();
        Task<ApiResult> Stale(string key, CancellationToken token)
        {
            keys.Add(key);
            return Task.FromResult(ApiResult.Failure(new ApiError(ApiErrorKind.StaleVersion, 412, null, "stale", null, null)));
        }

        await session.RunAsync("status:a", Stale);
        Assert.Equal(MarketCommandStatus.StaleVersion, session.Status);
        Assert.Null(session.PendingIdempotencyKey);
        await session.RunAsync("status:b", Stale);

        Assert.Equal(["key-1", "key-2"], keys);
    }

    private static EventDraft ValidDraft() => new()
    {
        Name = "Fair",
        Venue = "Hall",
        Timezone = "America/Chicago",
        Start = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Unspecified),
        End = new DateTime(2026, 6, 1, 17, 0, 0, DateTimeKind.Unspecified),
    };

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }
}
