using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Expenses;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using UnitTests.Markets;

namespace UnitTests.Expenses;

public sealed class ExpenseServiceTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);
    private static readonly ExpenseDraft s_draft = new(new DateOnly(2026, 12, 1), " Supplies ", " Shop ", "", 12.34m, "usd", null);
    private readonly FakeStore _store = new();

    [Fact]
    public async Task StaffCannotReadOrCreateAsync()
    {
        ExpenseService service = CreateService();
        var read = await service.ListAsync(2026, s_staff, CancellationToken.None);
        Result write = await service.CreateAsync(s_draft, "key", s_staff, CancellationToken.None);
        Assert.Equal(ErrorCode.Forbidden, read.Error.Code);
        Assert.Equal(ErrorCode.Forbidden, write.Error.Code);
        Assert.Equal(0, _store.Reads);
        Assert.Empty(_store.Created);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(1.001)]
    public async Task InvalidPercentIsRejectedAsync(double percent)
    {
        Result result = await CreateService().CreateAsync(s_draft with { DeductiblePercent = (decimal)percent }, "key", s_owner, CancellationToken.None);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(_store.Created);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.001)]
    public async Task InvalidAmountIsRejectedAsync(double amount)
    {
        Result result = await CreateService().CreateAsync(s_draft with { Amount = (decimal)amount }, "key", s_owner, CancellationToken.None);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task CreateNormalizesValuesAndReplaysWithoutDuplicatingAsync()
    {
        ExpenseService service = CreateService();
        Assert.True((await service.CreateAsync(s_draft, "key", s_owner, CancellationToken.None)).IsSuccess);
        Assert.True((await service.CreateAsync(s_draft, "key", s_owner, CancellationToken.None)).IsSuccess);
        ExpenseDraft saved = Assert.Single(_store.Created);
        Assert.Equal("Supplies", saved.Category);
        Assert.Equal("Shop", saved.Vendor);
        Assert.Equal("USD", saved.Currency);
        Assert.Null(saved.DeductiblePercent);
        Result conflict = await service.CreateAsync(s_draft with { Amount = 20m }, "key", s_owner, CancellationToken.None);
        Assert.Equal(ErrorCode.IdempotencyConflict, conflict.Error.Code);
    }

    [Fact]
    public async Task UpdateRequiresValidVersionAsync()
    {
        ExpenseService service = CreateService();
        Result invalid = await service.UpdateAsync(Guid.NewGuid(), s_draft, "bad", s_owner, CancellationToken.None);
        Assert.Equal(ErrorCode.StaleVersion, invalid.Error.Code);
        Assert.Null(_store.Version);
        byte[] version = [0, 0, 0, 0, 0, 0, 0, 7];
        Result valid = await service.UpdateAsync(Guid.NewGuid(), s_draft, ETag.Encode(version), s_owner, CancellationToken.None);
        Assert.True(valid.IsSuccess);
        Assert.Equal(version, _store.Version);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10000)]
    public async Task InvalidYearIsRejectedAsync(int year)
    {
        var result = await CreateService().ListAsync(year, s_owner, CancellationToken.None);
        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Equal(0, _store.Reads);
    }

    private ExpenseService CreateService() => new(_store, new IdempotencyPipeline(new StockTestIdempotencyStore()));

    private sealed class FakeStore : IExpenseStore
    {
        public List<ExpenseDraft> Created { get; } = [];
        public byte[]? Version { get; private set; }
        public int Reads { get; private set; }

        public Task<IReadOnlyList<ExpenseRecord>> ListAsync(int year, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<ExpenseRecord>>([]);
        }

        public Task<Result> CreateAsync(ExpenseDraft draft, CancellationToken cancellationToken)
        {
            Created.Add(draft);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> UpdateAsync(Guid id, ExpenseDraft draft, byte[] version, CancellationToken cancellationToken)
        {
            Version = version;
            return Task.FromResult(Result.Success());
        }
    }
}
