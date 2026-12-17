namespace PenguinPlank.Contracts.Wholesale;

/// <summary>Request to retry parsing an unparseable email.</summary>
/// <param name="UnparseableEmailId">The ID of the unparseable email reference to retry.</param>
public sealed record WillaphantRetryUnparseableRequest(Guid UnparseableEmailId);
