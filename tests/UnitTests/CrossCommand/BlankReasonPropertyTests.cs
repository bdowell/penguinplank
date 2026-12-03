using CsCheck;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Application.Production;
using PenguinPlank.Application.Sales;
using PenguinPlank.Domain.Common;
using PenguinPlank.Domain.Production;
using PenguinPlank.Domain.Sales;
using UnitTests.Production;
using UnitTests.Sales;
namespace UnitTests.CrossCommand;
/// <summary>
/// Property 7 (requirements 2.5, 4.9, 5.8): a blank reason, whether null, empty or any run of whitespace, is never
/// accepted where a reason is required, and the command changes nothing. The commands are the stock adjustment, the
/// Wait_Until override, the stage correction, a scrapped batch disposition, a scrapped return, and the variance
/// resolution. Each runs through its policy or use case with hand-written boundaries.
/// </summary>
public class BlankReasonPropertyTests
{
    private const int Iterations = 1000;
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly Gen<string> s_genWhitespace = Gen.String[Gen.Char[" \t\r\n\u00A0\u2003"], 0, 12];
    private static readonly Gen<string?> s_genBlank = Gen.OneOf(s_genWhitespace.Select(text => (string?)text), Gen.Const((string?)null));

    [Fact]
    public async Task AdjustAsync_AnyBlankReason_IsRejectedWithValidationAndWritesNothingAsync()
    {
        await Gen.Select(s_genBlank, Gen.Int[1, 1000]).SampleAsync(
            async sample =>
            {
                (string? reason, int quantity) = sample;
                var harness = new PenguinPlank.UnitTests.Inventory.StockCommandUseCaseTests.Harness();
                Result<Guid> result = await harness.UseCase.AdjustAsync(
                    new AdjustStockRequest { LocationId = Guid.NewGuid(), VariantId = Guid.NewGuid(), SignedQuantity = quantity, Reason = reason! },
                    "key",
                    s_owner,
                    CancellationToken.None);
                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Equal(0, harness.Service.CallCount);
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateTransitionAllowed_AnyBlankOverrideReasonDuringAWait_IsRejectedWithValidation()
    {
        Gen.Select(s_genBlank, Gen.Int[1, 500]).Sample(
            sample =>
            {
                (string? reason, int remainingMinutes) = sample;
                var now = new DateTimeOffset(2026, 6, 1, 9, 0, 0, TimeSpan.Zero);
                Result result = WaitUntilPolicy.ValidateTransitionAllowed(now, now.AddMinutes(remainingMinutes), ownerOverride: true, reason);
                return result.IsFailure && result.Error.Code == ErrorCode.Validation;
            },
            iter: Iterations);
    }

    [Fact]
    public async Task TransitionAsync_AnyBlankOverrideReasonDuringAWait_IsRejectedAndTheLineStaysPutAsync()
    {
        await Gen.Select(s_genWhitespace, Gen.Int[1, 20]).SampleAsync(
            async sample =>
            {
                (string reason, int remainingHours) = sample;
                var harness = new BatchLineProgressUseCaseTests.Harness();
                harness.PutLineInWait(TimeSpan.FromHours(remainingHours));
                Result<LineProgressResult> result = await harness.UseCase.TransitionAsync(
                    harness.TransitionTo(harness.Sand, overrideReason: reason),
                    s_owner,
                    CancellationToken.None);
                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Empty(harness.Store.Changes);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task CorrectAsync_AnyBlankReason_IsRejectedAndNoCorrectionIsAppendedAsync()
    {
        await s_genBlank.SampleAsync(
            async reason =>
            {
                var harness = new BatchLineProgressUseCaseTests.Harness();
                Result<LineProgressResult> result = await harness.UseCase.CorrectAsync(
                    harness.Correction(harness.Sand, reason),
                    s_owner,
                    CancellationToken.None);
                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Empty(harness.Store.Changes);
            },
            iter: Iterations);
    }

    [Fact]
    public void Validate_AnyBlankScrapReasonOnAScrappedLine_IsRejectedWithValidation()
    {
        Gen.Select(s_genBlank, Gen.Int[1, 20], Gen.Int[0, 20]).Sample(
            sample =>
            {
                (string? reason, int scrap, int accepted) = sample;
                var lineId = Guid.NewGuid();
                var stageId = Guid.NewGuid();
                var snapshot = new WorkflowSnapshot(Guid.NewGuid(), "Boards", [new WorkflowSnapshotStage(stageId, "Sand", 0, 0)]);
                Result result = BatchCompletionPolicy.Validate(
                    [new CompletableLine(lineId, accepted + scrap)],
                    [new LineDisposition(lineId, accepted, 0, scrap, null, reason)],
                    snapshot);
                return result.IsFailure && result.Error.Code == ErrorCode.Validation;
            },
            iter: Iterations);
    }

    [Fact]
    public void ValidateSelection_AnyBlankReasonOnAScrappedReturn_IsRejectedWithValidation()
    {
        s_genBlank.Sample(
            reason =>
            {
                Result result = ReturnRequestPolicy.ValidateSelection(ReturnDisposition.Scrap, null, reason);
                return result.IsFailure && result.Error.Code == ErrorCode.Validation;
            },
            iter: Iterations);
    }

    [Fact]
    public async Task RecordAsync_AnyBlankReasonOnAScrappedReturn_IsRejectedAndWritesNothingAsync()
    {
        await Gen.Select(s_genBlank, Gen.Int[1, 5]).SampleAsync(
            async sample =>
            {
                (string? reason, int quantity) = sample;
                var harness = new RecordReturnUseCaseTests.Harness();
                Result<Guid> result = await harness.RecordAsync(
                    "key",
                    new RecordReturnRequest
                    {
                        SaleId = Guid.NewGuid(),
                        SaleLineId = Guid.NewGuid(),
                        Quantity = quantity,
                        RefundAmount = 0m,
                        Disposition = "Scrap",
                        Reason = reason,
                    });
                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Empty(harness.Store.Saved);
                Assert.Empty(harness.Stock.Returns);
            },
            iter: Iterations);
    }

    [Fact]
    public async Task ResolveAsync_AnyBlankReason_IsRejectedBeforeAnyReadOrCorrectionAsync()
    {
        await s_genBlank.SampleAsync(
            async reason =>
            {
                var variantId = Guid.NewGuid();
                var harness = new EventReconciliationUseCaseTests.Harness();
                harness.Store.Facts = EventReconciliationUseCaseTests.Facts(
                    EventReconciliationUseCaseTests.Variant(variantId, transfersIn: 3, counted: 1));
                Result<Guid> result = await harness.ResolveAsync("key", variantId, reason, s_owner);
                Assert.Equal(ErrorCode.Validation, result.Error.Code);
                Assert.Equal(0, harness.Store.Reads);
                Assert.Empty(harness.Stock.Corrections);
                Assert.Empty(harness.Store.Resolutions);
            },
            iter: Iterations);
    }
}
