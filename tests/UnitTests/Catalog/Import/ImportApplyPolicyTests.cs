using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Catalog.Import;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.UnitTests.Catalog.Import;

public sealed class ImportApplyPolicyTests
{
    private static readonly DateTimeOffset s_created = new(2025, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Resolve_NoOverrides_SelectsCreatesAndNotUpdatesOrOthers()
    {
        ImportPlan plan = Plan(
            Row(1, ImportRowOutcome.Create, "Tray"),
            Row(2, ImportRowOutcome.Update, "Tray"),
            Row(3, ImportRowOutcome.Unchanged, "Tray"),
            Row(4, ImportRowOutcome.Error, "Tray"),
            Row(5, ImportRowOutcome.Skipped, "Tray"));

        IReadOnlySet<int> selected = ImportSelection.Resolve(plan, Decisions());

        Assert.Equal(1, Assert.Single(selected));
    }

    [Fact]
    public void Resolve_Overrides_AppliedOnlyToCreateAndUpdateRows()
    {
        ImportPlan plan = Plan(
            Row(1, ImportRowOutcome.Create, "Tray"),
            Row(2, ImportRowOutcome.Update, "Tray"),
            Row(3, ImportRowOutcome.Error, "Tray"));
        ImportDecisions decisions = Decisions(overrides: new Dictionary<int, bool> { [1] = false, [2] = true, [3] = true, [99] = true });

        IReadOnlySet<int> selected = ImportSelection.Resolve(plan, decisions);

        Assert.Equal(2, Assert.Single(selected));
    }

    [Fact]
    public void Check_ConfirmedTypesAndMatchingCounts_Succeeds()
    {
        ImportPlan plan = Plan(Row(1, ImportRowOutcome.Create, "Tray"), Row(2, ImportRowOutcome.Update, "Board"));
        ImportDecisions decisions = Decisions(
            types: new Dictionary<string, TrackingMode> { ["tray"] = TrackingMode.Quantity },
            overrides: new Dictionary<int, bool> { [2] = true });

        Result result = ImportApplyPreconditions.Check(plan, decisions, new ApplyExpectation(1, 1));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Check_NothingSelected_Fails()
    {
        ImportPlan plan = Plan(Row(1, ImportRowOutcome.Update, "Tray"));

        Result result = ImportApplyPreconditions.Check(plan, Decisions(), new ApplyExpectation(0, 0));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void Check_UnconfirmedTypes_NamesEachTypeOnce()
    {
        ImportPlan plan = Plan(
            [Row(1, ImportRowOutcome.Create, "Tray"), Row(2, ImportRowOutcome.Create, " tray "), Row(3, ImportRowOutcome.Create, "Bread Board"), Row(4, ImportRowOutcome.Create, "Mug")],
            [new TypeTrackingRow("tray", "Tray", 2, TrackingMode.Quantity), new TypeTrackingRow("bread board", "Bread Board", 1, TrackingMode.Serialized), new TypeTrackingRow("mug", "Mug", 1, TrackingMode.Quantity)]);
        ImportDecisions decisions = Decisions(types: new Dictionary<string, TrackingMode> { ["mug"] = TrackingMode.Quantity });

        Result result = ImportApplyPreconditions.Check(plan, decisions, new ApplyExpectation(4, 0));

        Assert.True(result.IsFailure);
        Assert.Contains("Bread Board, Tray", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Mug", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_UnconfirmedTypeOfDeselectedCreate_IsIgnored()
    {
        ImportPlan plan = Plan(Row(1, ImportRowOutcome.Create, "Tray"), Row(2, ImportRowOutcome.Create, "Mug"));
        ImportDecisions decisions = Decisions(
            types: new Dictionary<string, TrackingMode> { ["tray"] = TrackingMode.Quantity },
            overrides: new Dictionary<int, bool> { [2] = false });

        Result result = ImportApplyPreconditions.Check(plan, decisions, new ApplyExpectation(1, 0));

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(1, 1)]
    public void Check_CountMismatch_Fails(int expectedCreates, int expectedUpdates)
    {
        ImportPlan plan = Plan(Row(1, ImportRowOutcome.Create, "Tray"));
        ImportDecisions decisions = Decisions(types: new Dictionary<string, TrackingMode> { ["tray"] = TrackingMode.Quantity });

        Result result = ImportApplyPreconditions.Check(plan, decisions, new ApplyExpectation(expectedCreates, expectedUpdates));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public void FindStaleRows_EqualPlans_ReturnsNone()
    {
        ImportPlan plan = Plan(Row(1, ImportRowOutcome.Create, "Tray"), Row(2, ImportRowOutcome.Update, "Tray"));

        IReadOnlyList<StaleRow> stale = ImportPlanVerifier.FindStaleRows(plan, plan with { }, new HashSet<int> { 1, 2 });

        Assert.Empty(stale);
    }

    [Fact]
    public void FindStaleRows_OutcomeDiffsMessagesChanged_ReturnsOnlySelectedChangedRows()
    {
        ImportPlanRow update = Row(2, ImportRowOutcome.Update, "Tray") with { VariantDiffs = [new FieldDiff("RetailPrice", "1.00", "2.00")] };
        ImportPlan previewed = Plan(Row(1, ImportRowOutcome.Create, "Tray"), update, Row(3, ImportRowOutcome.Create, "Tray"), Row(4, ImportRowOutcome.Create, "Tray"));
        ImportPlan recomputed = Plan(
            Row(1, ImportRowOutcome.Update, "Tray"),
            update with { VariantDiffs = [new FieldDiff("RetailPrice", "1.00", "3.00")] },
            Row(3, ImportRowOutcome.Create, "Tray") with { Messages = [ImportMessage.Create(ImportMessageCodes.PriceInvalid, 3, 4, "Variant Price", "bad")] },
            Row(4, ImportRowOutcome.Error, "Tray"));

        IReadOnlyList<StaleRow> stale = ImportPlanVerifier.FindStaleRows(previewed, recomputed, new HashSet<int> { 1, 2, 3 });

        Assert.Equal(3, stale.Count);
        Assert.Equal(1, stale[0].RecordNumber);
        Assert.Equal(2, stale[1].RecordNumber);
        Assert.Equal(3, stale[2].RecordNumber);
        Assert.Equal(ImportRowOutcome.Create, stale[0].PreviewedOutcome);
        Assert.Equal(ImportRowOutcome.Update, stale[0].RecomputedOutcome);
    }

    [Fact]
    public void FindStaleRows_SelectedRowMissingFromRecomputed_IsStaleWithNullOutcome()
    {
        ImportPlan previewed = Plan(Row(1, ImportRowOutcome.Create, "Tray"));
        ImportPlan recomputed = Plan();

        IReadOnlyList<StaleRow> stale = ImportPlanVerifier.FindStaleRows(previewed, recomputed, new HashSet<int> { 1 });

        StaleRow row = Assert.Single(stale);
        Assert.Equal(ImportRowOutcome.Create, row.PreviewedOutcome);
        Assert.Null(row.RecomputedOutcome);
    }

    [Fact]
    public void ExpiresAt_PositiveRetention_AddsRetentionToCreation()
    {
        Assert.Equal(s_created.AddHours(24), ImportPreviewLifetime.ExpiresAt(s_created, TimeSpan.FromHours(24)));
    }

    [Fact]
    public void ExpiresAt_NegativeRetention_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ImportPreviewLifetime.ExpiresAt(s_created, TimeSpan.FromSeconds(-1)));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void IsExpired_NowRelativeToExpiry_ExpiredAtOrAfter(int secondsFromExpiry, bool expected)
    {
        DateTimeOffset expiry = s_created.AddHours(1);

        Assert.Equal(expected, ImportPreviewLifetime.IsExpired(expiry.AddSeconds(secondsFromExpiry), expiry));
    }

    private static ImportPlan Plan(params ImportPlanRow[] rows)
    {
        return Plan(rows, []);
    }

    private static ImportPlan Plan(ImportPlanRow[] rows, TypeTrackingRow[] typeTable)
    {
        return new ImportPlan(
            rows,
            typeTable,
            new Dictionary<ImportRowOutcome, int>(),
            new Dictionary<ImportSeverity, int>(),
            0,
            0,
            0,
            []);
    }

    private static ImportPlanRow Row(int recordNumber, ImportRowOutcome outcome, string? type)
    {
        return new ImportPlanRow(
            recordNumber,
            recordNumber + 1,
            "handle-" + recordNumber,
            "SKU-" + recordNumber,
            outcome,
            type,
            null,
            null,
            null,
            null,
            ProductDisposition.NotApplicable,
            [],
            [],
            "p:handle-" + recordNumber,
            null,
            false,
            []);
    }

    private static ImportDecisions Decisions(
        Dictionary<string, TrackingMode>? types = null,
        Dictionary<int, bool>? overrides = null)
    {
        return new ImportDecisions(
            false,
            types ?? [],
            new HashSet<int>(),
            new HashSet<int>(),
            overrides ?? []);
    }
}
