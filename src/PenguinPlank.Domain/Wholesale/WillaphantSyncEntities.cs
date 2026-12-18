using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Wholesale;

/// <summary>The outcome of the last Willaphant mailbox synchronization.</summary>
public sealed class WillaphantOrderSyncState : Entity
{
    /// <summary>Gets or sets when a complete synchronization last succeeded.</summary>
    public DateTimeOffset? LastSuccessfulSyncUtc { get; set; }

    /// <summary>Gets or sets when a synchronization was last attempted.</summary>
    public DateTimeOffset? LastAttemptUtc { get; set; }

    /// <summary>Gets or sets why the last attempt failed, or <see langword="null"/> when it succeeded.</summary>
    public string? LastErrorMessage { get; set; }

    /// <summary>Gets or sets when the last error occurred.</summary>
    public DateTimeOffset? LastErrorAtUtc { get; set; }

    /// <summary>Gets or sets the last UIDVALIDITY value from the IMAP mailbox for cache invalidation.</summary>
    public long? LastMailboxUidValidity { get; set; }
}

/// <summary>
/// A processed Willaphant order email message, identified by mailbox UIDVALIDITY and message UID.
/// Prevents reprocessing messages after reconnection or failure.
/// </summary>
public sealed class WillaphantProcessedMessage : Entity
{
    /// <summary>Gets or sets the UIDVALIDITY of the mailbox when this message was processed.</summary>
    public long MailboxUidValidity { get; set; }

    /// <summary>Gets or sets the UID of the message within that UIDVALIDITY.</summary>
    public uint MessageUid { get; set; }

    /// <summary>Gets or sets when the message was processed.</summary>
    public DateTimeOffset ProcessedAtUtc { get; set; }
}

/// <summary>
/// An unparseable Willaphant email that could not be processed due to missing order number or malformed HTML.
/// Allows manual retry with improved parser or corrected email format.
/// </summary>
public sealed class UnparseableEmailReference : Entity
{
    /// <summary>Gets or sets the UIDVALIDITY of the mailbox where this message exists.</summary>
    public long MailboxUidValidity { get; set; }

    /// <summary>Gets or sets the UID of the unparseable message.</summary>
    public uint MessageUid { get; set; }

    /// <summary>Gets or sets the email subject line for identification.</summary>
    public string SubjectLine { get; set; } = string.Empty;

    /// <summary>Gets or sets why the email could not be parsed.</summary>
    public string FailureReason { get; set; } = string.Empty;

    /// <summary>Gets or sets when the email was received.</summary>
    public DateTimeOffset ReceivedAtUtc { get; set; }
}

/// <summary>
/// A parsed Willaphant order awaiting manual SKU resolution before import.
/// Created when an order email is parsed successfully but contains unmatched SKUs.
/// </summary>
public sealed class WillaphantOrderReview : VersionedEntity
{
    /// <summary>Gets or sets the Willaphant order number (e.g., "19267").</summary>
    public string OrderNumber { get; set; } = string.Empty;

    /// <summary>Gets or sets the order date, or <see langword="null"/> if not provided.</summary>
    public DateOnly? OrderDate { get; set; }

    /// <summary>Gets or sets the ship-by date, or <see langword="null"/> if not provided.</summary>
    public DateOnly? ShipDate { get; set; }

    /// <summary>Gets or sets the retailer name, or <see langword="null"/> if not provided.</summary>
    public string? RetailerName { get; set; }

    /// <summary>Gets or sets the line items as JSON (array of {Sku, Description, Quantity, UnitPrice}).</summary>
    public string LineItemsJson { get; set; } = string.Empty;

    /// <summary>Gets or sets why the order requires manual review (e.g., "Line 2: SKU PP-UNKNOWN-01 not matched").</summary>
    public string FailureReason { get; set; } = string.Empty;

    /// <summary>Gets or sets when the email was received.</summary>
    public DateTimeOffset ReceivedAtUtc { get; set; }
}
