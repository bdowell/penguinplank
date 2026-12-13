using PenguinPlank.Api.Errors;
using PenguinPlank.Domain.Common;

namespace UnitTests.Errors;

/// <summary>
/// Pins the public error contract: the numeric value, name, HTTP status and stable code string of
/// every pre-existing <see cref="ErrorCode"/> member, so appending members can never alter existing
/// API behavior.
/// </summary>
public class ErrorCodePinningTests
{
    private const int HighestExistingValue = 31;

    private static readonly string[] s_expectedNames =
    [
        "None", "Validation", "DuplicateSku", "DuplicatePieceCode", "ArchivedRecord",
        "InvalidDimension", "InvalidProportion", "TrackingModeLocked", "IdempotencyConflict",
        "StaleVersion", "UploadRejected", "Forbidden", "MappingConflict", "ImportFileRejected",
        "ImportPreviewNotFound", "ImportStalePreview", "ImportApplyRejected",
        "ImportAlreadyApplied", "NotFound", "InsufficientStock", "SerializedPieceUnavailable",
        "AllocationExceedsAvailability", "IllegalStateTransition", "WaitPeriodActive",
        "DispositionIncomplete", "BatchAlreadyCompleted", "EventClosed", "VarianceUnresolved",
        "ReturnExceedsSoldQuantity", "SaleAlreadyReversed", "ShopifySyncFailed",
        "OrderItemInProduction",
        "PublishingDisabled", "ConnectionNotActive", "ApprovalInvalidated", "QuotaExhausted",
        "PlatformRejected", "ReconciliationRequired",
    ];

    [Theory]
    [InlineData(ErrorCode.Validation, 1, "Validation", 400)]
    [InlineData(ErrorCode.DuplicateSku, 2, "DuplicateSku", 409)]
    [InlineData(ErrorCode.DuplicatePieceCode, 3, "DuplicatePieceCode", 409)]
    [InlineData(ErrorCode.ArchivedRecord, 4, "ArchivedRecord", 409)]
    [InlineData(ErrorCode.InvalidDimension, 5, "InvalidDimension", 400)]
    [InlineData(ErrorCode.InvalidProportion, 6, "InvalidProportion", 400)]
    [InlineData(ErrorCode.TrackingModeLocked, 7, "TrackingModeLocked", 409)]
    [InlineData(ErrorCode.IdempotencyConflict, 8, "IdempotencyConflict", 409)]
    [InlineData(ErrorCode.StaleVersion, 9, "StaleVersion", 412)]
    [InlineData(ErrorCode.UploadRejected, 10, "UploadRejected", 413)]
    [InlineData(ErrorCode.Forbidden, 11, "Forbidden", 403)]
    [InlineData(ErrorCode.MappingConflict, 12, "MappingConflict", 409)]
    [InlineData(ErrorCode.ImportFileRejected, 13, "ImportFileRejected", 400)]
    [InlineData(ErrorCode.ImportPreviewNotFound, 14, "ImportPreviewNotFound", 404)]
    [InlineData(ErrorCode.ImportStalePreview, 15, "ImportStalePreview", 409)]
    [InlineData(ErrorCode.ImportApplyRejected, 16, "ImportApplyRejected", 409)]
    [InlineData(ErrorCode.ImportAlreadyApplied, 17, "ImportAlreadyApplied", 409)]
    [InlineData(ErrorCode.NotFound, 18, "NotFound", 404)]
    [InlineData(ErrorCode.InsufficientStock, 19, "InsufficientStock", 409)]
    [InlineData(ErrorCode.SerializedPieceUnavailable, 20, "SerializedPieceUnavailable", 409)]
    [InlineData(ErrorCode.AllocationExceedsAvailability, 21, "AllocationExceedsAvailability", 409)]
    [InlineData(ErrorCode.IllegalStateTransition, 22, "IllegalStateTransition", 409)]
    [InlineData(ErrorCode.WaitPeriodActive, 23, "WaitPeriodActive", 409)]
    [InlineData(ErrorCode.DispositionIncomplete, 24, "DispositionIncomplete", 400)]
    [InlineData(ErrorCode.BatchAlreadyCompleted, 25, "BatchAlreadyCompleted", 409)]
    [InlineData(ErrorCode.EventClosed, 26, "EventClosed", 409)]
    [InlineData(ErrorCode.VarianceUnresolved, 27, "VarianceUnresolved", 409)]
    [InlineData(ErrorCode.ReturnExceedsSoldQuantity, 28, "ReturnExceedsSoldQuantity", 400)]
    [InlineData(ErrorCode.SaleAlreadyReversed, 29, "SaleAlreadyReversed", 409)]
    [InlineData(ErrorCode.ShopifySyncFailed, 30, "ShopifySyncFailed", 502)]
    [InlineData(ErrorCode.OrderItemInProduction, 31, "OrderItemInProduction", 409)]
    public void Map_ExistingErrorCode_KeepsValueNameStatusAndCodeString(
        ErrorCode errorCode,
        int expectedValue,
        string expectedName,
        int expectedStatus)
    {
        ErrorCodeHttpMapping mapping = ErrorCodeHttpMapping.Map(errorCode);

        Assert.Equal(expectedValue, (int)errorCode);
        Assert.Equal(expectedName, errorCode.ToString());
        Assert.Equal(expectedStatus, mapping.StatusCode);
        Assert.Equal(expectedName, mapping.Code);
    }

    [Fact]
    public void ErrorCode_NoneSentinel_IsZero()
    {
        Assert.Equal(0, (int)ErrorCode.None);
    }

    [Fact]
    public void ErrorCode_AllMembers_MatchTheExpectedNameSetExactly()
    {
        string[] actualNames = Enum.GetNames<ErrorCode>();

        Assert.Equal(
            s_expectedNames.OrderBy(name => name, StringComparer.Ordinal),
            actualNames.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void ErrorCode_AllMembers_AreContiguousFromZero()
    {
        int[] values = Enum.GetValues<ErrorCode>().Select(code => (int)code).Order().ToArray();

        Assert.Equal(Enumerable.Range(0, values.Length), values);
    }

    [Theory]
    [InlineData(ErrorCode.PublishingDisabled, 32)]
    [InlineData(ErrorCode.ConnectionNotActive, 33)]
    [InlineData(ErrorCode.ApprovalInvalidated, 34)]
    [InlineData(ErrorCode.QuotaExhausted, 35)]
    [InlineData(ErrorCode.PlatformRejected, 36)]
    [InlineData(ErrorCode.ReconciliationRequired, 37)]
    public void ErrorCode_PublishingMember_HasAppendedValue(ErrorCode errorCode, int expectedValue)
    {
        Assert.True(expectedValue > HighestExistingValue);
        Assert.Equal(expectedValue, (int)errorCode);
    }
}
