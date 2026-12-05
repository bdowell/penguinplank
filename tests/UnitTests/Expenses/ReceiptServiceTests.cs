using System.Text;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Expenses;
using PenguinPlank.Domain.Common;

namespace UnitTests.Expenses;

public sealed class ReceiptServiceTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private readonly FakeReceiptStore _store = new();

    [Theory]
    [InlineData("application/pdf", "%PDF-1.7")]
    [InlineData("image/gif", "GIF89a")]
    [InlineData("image/webp", "RIFFxxxxWEBP")]
    public async Task ValidSignaturesAreAcceptedAsync(string type, string bytes)
    {
        Result result = await Service.SaveAsync(Guid.NewGuid(), Guid.NewGuid(), type, Encoding.ASCII.GetBytes(bytes), s_owner, CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Equal(type, Assert.Single(_store.Saved).ContentType);
    }

    [Theory]
    [InlineData("application/pdf", "<html>")]
    [InlineData("image/jpeg", "%PDF-1.7")]
    [InlineData("text/html", "<html>")]
    [InlineData("image/webp", "RIFFxxxxNOPE")]
    public async Task RejectsWrongSignaturesAsync(string type, string bytes)
    {
        Result result = await Service.SaveAsync(Guid.NewGuid(), Guid.NewGuid(), type, Encoding.ASCII.GetBytes(bytes), s_owner, CancellationToken.None);
        Assert.Equal(ErrorCode.UploadRejected, result.Error.Code);
        Assert.Empty(_store.Saved);
    }

    [Fact]
    public async Task RejectsOversizedContentAndStaffAsync()
    {
        Result oversized = await Service.SaveAsync(Guid.NewGuid(), Guid.NewGuid(), "application/pdf", new byte[ReceiptService.MaxBytes + 1], s_owner, CancellationToken.None);
        Result forbidden = await Service.SaveAsync(Guid.NewGuid(), Guid.NewGuid(), "application/pdf", "%PDF-1.7"u8.ToArray(), s_staff, CancellationToken.None);
        var read = await Service.ListAsync(Guid.NewGuid(), s_staff, CancellationToken.None);
        Assert.Equal(ErrorCode.UploadRejected, oversized.Error.Code);
        Assert.Equal(ErrorCode.Forbidden, forbidden.Error.Code);
        Assert.Equal(ErrorCode.Forbidden, read.Error.Code);
        Assert.Empty(_store.Saved);
    }

    private ReceiptService Service => new(_store);

    private sealed class FakeReceiptStore : IReceiptStore
    {
        public List<ReceiptContent> Saved { get; } = [];
        public Task<Result<IReadOnlyList<ReceiptRecord>>> ListAsync(Guid expenseId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success<IReadOnlyList<ReceiptRecord>>([]));
        public Task<Result<ReceiptContent>> GetAsync(Guid expenseId, Guid receiptId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<ReceiptContent>(ErrorCode.NotFound, "Missing."));
        public Task<Result> SaveAsync(Guid expenseId, Guid receiptId, ReceiptContent receipt, CancellationToken cancellationToken)
        {
            Saved.Add(receipt);
            return Task.FromResult(Result.Success());
        }
    }
}
