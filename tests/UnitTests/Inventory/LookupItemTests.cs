using PenguinPlank.Application.Inventory;
using PenguinPlank.Domain.Common;

namespace PenguinPlank.UnitTests.Inventory;

public sealed class LookupItemTests
{
    [Theory]
    [InlineData("ABC-1", "ABC-1")]
    [InlineData("  abc-1  ", "ABC-1")]
    [InlineData("abc-1\n", "ABC-1")]
    [InlineData("abc-1\r", "ABC-1")]
    [InlineData("abc-1\r\n", "ABC-1")]
    [InlineData("\t Abc-1 \r\n", "ABC-1")]
    public void Normalize_ScannerOrTypedInput_TrimsAndIgnoresCase(string raw, string expected)
    {
        Assert.Equal(expected, LookupCodeNormalizer.Normalize(raw));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n")]
    public void Normalize_BlankInput_ReturnsNull(string? raw)
    {
        Assert.Null(LookupCodeNormalizer.Normalize(raw));
    }

    [Fact]
    public async Task LookupAsync_BlankCode_FailsWithoutQueryingStoreAsync()
    {
        var store = new FakeStore();

        Result<LookupResult?> result = await new LookupItemUseCase(store).LookupAsync("\r\n", CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(store.Queries);
    }

    [Fact]
    public async Task LookupAsync_TooLongCode_FailsAsync()
    {
        var store = new FakeStore();

        Result<LookupResult?> result = await new LookupItemUseCase(store)
            .LookupAsync(new string('a', LookupCodeNormalizer.MaximumCodeLength + 1), CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(store.Queries);
    }

    [Fact]
    public async Task LookupAsync_ScannedCode_QueriesStoreWithNormalizedCodeAsync()
    {
        var store = new FakeStore();

        Result<LookupResult?> result = await new LookupItemUseCase(store).LookupAsync(" sku-9\r\n", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Equal(["SKU-9"], store.Queries);
    }

    private sealed class FakeStore : ILookupStore
    {
        public List<string> Queries { get; } = [];

        public Task<LookupResult?> FindAsync(string normalizedCode, CancellationToken cancellationToken)
        {
            Queries.Add(normalizedCode);
            return Task.FromResult<LookupResult?>(null);
        }
    }
}
