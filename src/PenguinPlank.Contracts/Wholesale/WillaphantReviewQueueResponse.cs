namespace PenguinPlank.Contracts.Wholesale;

/// <summary>Response containing orders and emails awaiting manual review.</summary>
/// <param name="ReviewItems">Orders with unmatched SKUs awaiting resolution.</param>
/// <param name="UnparseableItems">Emails that could not be parsed.</param>
public sealed record WillaphantReviewQueueResponse(
    IReadOnlyList<WillaphantReviewItemResponse> ReviewItems,
    IReadOnlyList<UnparseableEmailResponse> UnparseableItems);

/// <summary>A single order in the review queue.</summary>
/// <param name="Id">The review item entity ID.</param>
/// <param name="OrderNumber">The Willaphant order number.</param>
/// <param name="OrderDate">The order date, or null if not provided.</param>
/// <param name="ShipDate">The ship-by date, or null if not provided.</param>
/// <param name="RetailerName">The retailer name, or null if not provided.</param>
/// <param name="LineItems">The parsed line items.</param>
/// <param name="FailureReason">Why the order requires manual review.</param>
/// <param name="ReceivedAtUtc">When the email was received.</param>
public sealed record WillaphantReviewItemResponse(
    Guid Id,
    string OrderNumber,
    DateOnly? OrderDate,
    DateOnly? ShipDate,
    string? RetailerName,
    IReadOnlyList<WillaphantReviewLineItemResponse> LineItems,
    string FailureReason,
    DateTimeOffset ReceivedAtUtc);

/// <summary>A line item in a review queue order.</summary>
/// <param name="Position">The 1-indexed position of the line.</param>
/// <param name="Sku">The Willaphant SKU, or null if not provided.</param>
/// <param name="Description">The product description.</param>
/// <param name="Quantity">The order quantity.</param>
/// <param name="UnitPrice">The unit price.</param>
/// <param name="MatchedVariantId">The matched catalog variant ID, or null if unmatched.</param>
/// <param name="MatchStatus">The match status message (e.g., "SKU not found").</param>
public sealed record WillaphantReviewLineItemResponse(
    int Position,
    string? Sku,
    string Description,
    int Quantity,
    decimal UnitPrice,
    Guid? MatchedVariantId,
    string? MatchStatus);

/// <summary>An unparseable email reference.</summary>
/// <param name="Id">The reference entity ID.</param>
/// <param name="MailboxUidValidity">The mailbox UIDVALIDITY.</param>
/// <param name="MessageUid">The message UID.</param>
/// <param name="SubjectLine">The email subject line.</param>
/// <param name="FailureReason">Why the email could not be parsed.</param>
/// <param name="ReceivedAtUtc">When the email was received.</param>
public sealed record UnparseableEmailResponse(
    Guid Id,
    long MailboxUidValidity,
    uint MessageUid,
    string SubjectLine,
    string FailureReason,
    DateTimeOffset ReceivedAtUtc);
