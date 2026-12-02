using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Sales;

/// <summary>Validates the header fields of a sale: its date, channel, and external reference (requirement 9.1).</summary>
public static class SaleHeaderPolicy
{
    /// <summary>The longest channel name, matching the <c>Sales.Channel</c> column.</summary>
    public const int MaximumChannelLength = 64;

    /// <summary>The longest external reference, matching the <c>Sales.ExternalReference</c> column.</summary>
    public const int MaximumExternalReferenceLength = 200;

    /// <summary>Checks the header fields.</summary>
    /// <param name="saleDate">The sale date. The default value counts as missing.</param>
    /// <param name="channel">The channel name. Required.</param>
    /// <param name="externalReference">The optional external reference.</param>
    /// <returns>Success, or a <see cref="ErrorCode.Validation"/> failure.</returns>
    public static Result Validate(DateTimeOffset saleDate, string? channel, string? externalReference)
    {
        if (saleDate == default)
        {
            return Result.Failure(ErrorCode.Validation, "A sale date is required.");
        }

        if (string.IsNullOrWhiteSpace(channel))
        {
            return Result.Failure(ErrorCode.Validation, "A sales channel is required.");
        }

        if (channel.Trim().Length > MaximumChannelLength)
        {
            return Result.Failure(ErrorCode.Validation, $"The channel must be at most {MaximumChannelLength} characters.");
        }

        return externalReference is not null && externalReference.Trim().Length > MaximumExternalReferenceLength
            ? Result.Failure(
                ErrorCode.Validation,
                $"The external reference must be at most {MaximumExternalReferenceLength} characters.")
            : Result.Success();
    }
}
