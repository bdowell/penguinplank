namespace PenguinPlank.Contracts.Expenses;

/// <summary>Private receipt identifier and validated content type.</summary>
public sealed record ReceiptResponse(Guid Id, string ContentType);
