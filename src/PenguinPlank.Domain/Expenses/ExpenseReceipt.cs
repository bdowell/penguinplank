using PenguinPlank.Domain.Common;

namespace PenguinPlank.Domain.Expenses;

/// <summary>Private receipt content attached to one business expense.</summary>
public sealed class ExpenseReceipt : Entity
{
    public Guid ExpenseId { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public byte[] Content { get; set; } = [];
}
