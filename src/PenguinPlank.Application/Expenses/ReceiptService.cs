using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.Application.Expenses;

/// <summary>Receipt metadata; binary content is fetched separately.</summary>
public sealed record ReceiptRecord(Guid Id, string ContentType);

/// <summary>Receipt bytes and their validated media type.</summary>
public sealed record ReceiptContent(string ContentType, byte[] Content);

public interface IReceiptStore
{
    Task<Result<IReadOnlyList<ReceiptRecord>>> ListAsync(Guid expenseId, CancellationToken cancellationToken);
    Task<Result<ReceiptContent>> GetAsync(Guid expenseId, Guid receiptId, CancellationToken cancellationToken);
    Task<Result> SaveAsync(Guid expenseId, Guid receiptId, ReceiptContent receipt, CancellationToken cancellationToken);
}

/// <summary>Validates owner-only receipts. The receipt ID makes uploads safely retryable.</summary>
public sealed class ReceiptService(IReceiptStore store)
{
    public const int MaxBytes = 5_000_000;

    public Task<Result<IReadOnlyList<ReceiptRecord>>> ListAsync(Guid expenseId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return actor.Role != Role.Owner
            ? Task.FromResult(Result.Failure<IReadOnlyList<ReceiptRecord>>(ErrorCode.Forbidden, "Only the owner can view receipts."))
            : store.ListAsync(expenseId, cancellationToken);
    }

    public Task<Result<ReceiptContent>> GetAsync(Guid expenseId, Guid receiptId, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return actor.Role != Role.Owner
            ? Task.FromResult(Result.Failure<ReceiptContent>(ErrorCode.Forbidden, "Only the owner can view receipts."))
            : store.GetAsync(expenseId, receiptId, cancellationToken);
    }

    public Task<Result> SaveAsync(Guid expenseId, Guid receiptId, string contentType, byte[] content, ActorContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(content);
        if (actor.Role != Role.Owner)
        {
            return Task.FromResult(Result.Failure(ErrorCode.Forbidden, "Only the owner can attach receipts."));
        }

        if (expenseId == Guid.Empty || receiptId == Guid.Empty || content.Length is 0 or > MaxBytes
            || !HasValidSignature(contentType, content))
        {
            return Task.FromResult(Result.Failure(ErrorCode.UploadRejected, "Choose a PDF, JPEG, PNG, GIF or WebP receipt no larger than 5 MB."));
        }

        return store.SaveAsync(expenseId, receiptId, new ReceiptContent(contentType, content), cancellationToken);
    }

    private static bool HasValidSignature(string? type, ReadOnlySpan<byte> content) => type switch
    {
        "application/pdf" => content.StartsWith("%PDF-"u8),
        "image/jpeg" => content.StartsWith((ReadOnlySpan<byte>)[0xff, 0xd8, 0xff]),
        "image/png" => content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
        "image/gif" => content.StartsWith("GIF87a"u8) || content.StartsWith("GIF89a"u8),
        "image/webp" => content.Length >= 12 && content.StartsWith("RIFF"u8) && content[8..].StartsWith("WEBP"u8),
        _ => false,
    };
}
