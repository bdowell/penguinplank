using PenguinPlank.Web.Api;
using PenguinPlank.Web.Stock;

namespace PenguinPlank.UnitTests.Web;

/// <summary>Tests of the stock entry draft, the filter draft, and idempotency-key tracking (requirements 16.3, 16.8).</summary>
public sealed class StockDraftTests
{
    private static readonly Guid s_variantId = Guid.Parse("22222222-2222-2222-2222-111111111111");
    private static readonly Guid s_locationId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid s_otherLocationId = Guid.Parse("44444444-4444-4444-4444-555555555555");

    [Fact]
    public void Validate_EmptyReceipt_ListsEveryMissingField()
    {
        IReadOnlyList<string> problems = new StockEntryDraft().Validate(StockEntryKind.Receipt);

        Assert.Equal(["Choose a variant.", "Enter a quantity of at least 1.", "Enter the location id."], problems);
    }

    [Fact]
    public void Validate_TransferToSameLocation_Rejects()
    {
        StockEntryDraft draft = ValidDraft();
        draft.DestinationLocationId = draft.LocationId;

        Assert.Contains("The destination must differ from the source.", draft.Validate(StockEntryKind.Transfer));
    }

    [Fact]
    public void Validate_AdjustmentWithoutReason_Rejects()
    {
        StockEntryDraft draft = ValidDraft();
        draft.SignedQuantity = -2;
        draft.Reason = "   ";

        Assert.Equal(["A reason is required for an adjustment."], draft.Validate(StockEntryKind.Adjustment));
    }

    [Fact]
    public void Validate_AdjustmentOfZero_Rejects()
    {
        StockEntryDraft draft = ValidDraft();
        draft.SignedQuantity = 0;
        draft.Reason = "Recount";

        Assert.Equal(["Enter a quantity change other than zero."], draft.Validate(StockEntryKind.Adjustment));
    }

    [Fact]
    public void ToRemoval_Donation_UsesDonationMovementTypeAndTrimsReason()
    {
        StockEntryDraft draft = ValidDraft();
        draft.Reason = "  Charity auction ";

        var contract = draft.ToRemoval(StockEntryKind.Donation);

        Assert.Equal("Donation", contract.MovementType);
        Assert.Equal("Charity auction", contract.Reason);
        Assert.Equal(s_locationId, contract.SourceLocationId);
        Assert.Equal(3, Assert.Single(contract.Lines).Quantity);
    }

    [Fact]
    public void ToTransfer_ValidDraft_MapsLocationsAndLine()
    {
        StockEntryDraft draft = ValidDraft();
        draft.DestinationLocationId = s_otherLocationId.ToString();

        var contract = draft.ToTransfer();

        Assert.Equal(s_locationId, contract.SourceLocationId);
        Assert.Equal(s_otherLocationId, contract.DestinationLocationId);
        Assert.Equal(s_variantId, Assert.Single(contract.Lines).VariantId);
    }

    [Fact]
    public void ToMovementQuery_ToDate_IsInclusiveByExtendingToNextDayStart()
    {
        var filter = new StockFilterDraft
        {
            FromDate = new DateTime(2026, 3, 1),
            ToDate = new DateTime(2026, 3, 31),
            MovementType = "Receipt",
        };

        InventoryMovementQuery query = filter.ToMovementQuery(new PagingOptions(2, 20));

        Assert.Equal(new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero), query.FromDate);
        Assert.Equal(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), query.ToDate);
        Assert.Equal("Receipt", query.MovementType);
        Assert.Equal(2, query.Paging.Page);
    }

    [Fact]
    public void Validate_FilterWithBadLocationAndReversedDates_ListsBothProblems()
    {
        var filter = new StockFilterDraft
        {
            LocationId = "nope",
            FromDate = new DateTime(2026, 3, 5),
            ToDate = new DateTime(2026, 3, 1),
        };

        Assert.Equal(2, filter.Validate().Count);
    }

    [Fact]
    public void KeyFor_SameCommandAfterUnknownOutcome_ReusesKey()
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());

        string first = tracker.KeyFor("a");
        tracker.Record(Error(ApiErrorKind.Connectivity));
        string retry = tracker.KeyFor("a");

        Assert.Equal(first, retry);
    }

    [Fact]
    public void KeyFor_ChangedCommand_GetsNewKey()
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());

        string first = tracker.KeyFor("a");
        tracker.Record(Error(ApiErrorKind.Connectivity));

        Assert.NotEqual(first, tracker.KeyFor("b"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ApiErrorKind.Validation)]
    [InlineData(ApiErrorKind.Conflict)]
    public void KeyFor_AfterSuccessOrDefiniteRejection_GetsNewKey(ApiErrorKind? kind)
    {
        var tracker = new CommandKeyTracker(new SequentialKeys());

        string first = tracker.KeyFor("a");
        tracker.Record(kind is { } k ? Error(k) : null);

        Assert.Null(tracker.PendingKey);
        Assert.NotEqual(first, tracker.KeyFor("a"));
    }

    [Fact]
    public void Describe_ValidationError_ShowsTitleDetailAndCode()
    {
        var error = new ApiError(ApiErrorKind.Validation, 422, "InsufficientStock", "Not enough stock", "Only 2 on hand.", "abc");

        Assert.Equal("Not enough stock: Only 2 on hand. (Code: InsufficientStock) (Reference: abc)", StockMessages.Describe(error));
    }

    private static StockEntryDraft ValidDraft() => new()
    {
        VariantId = s_variantId,
        Quantity = 3,
        LocationId = s_locationId.ToString(),
    };

    private static ApiError Error(ApiErrorKind kind) => new(kind, null, null, "title", null, null);

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }
}
