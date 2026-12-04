using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Costing;
using PenguinPlank.Application.Idempotency;
using PenguinPlank.Domain.Common;
using UnitTests.Markets;

namespace UnitTests.Costing;

public class WoodTypeServiceTests
{
    private static readonly ActorContext s_owner = new(Guid.NewGuid(), Role.Owner);
    private static readonly ActorContext s_staff = new(Guid.NewGuid(), Role.Staff);

    private readonly FakeWoodTypeStore _store = new();

    [Fact]
    public async Task ListAsync_Staff_IsForbiddenAndReadsNothingAsync()
    {
        Result<IReadOnlyList<WoodTypeRecord>> result = await CreateService().ListAsync(false, s_staff, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Equal(0, _store.ListCalls);
    }

    [Fact]
    public async Task ListAsync_Owner_ReturnsStoredWoodTypesAsync()
    {
        _store.Records.Add(new WoodTypeRecord(Guid.NewGuid(), "Maple", 10m, true, "AAAAAAAAAAE="));

        Result<IReadOnlyList<WoodTypeRecord>> result = await CreateService().ListAsync(true, s_owner, CancellationToken.None);

        Assert.Equal("Maple", Assert.Single(result.Value).Name);
        Assert.True(_store.LastIncludeArchived);
    }

    [Fact]
    public async Task CreateAsync_Staff_IsForbiddenAndWritesNothingAsync()
    {
        Result result = await CreateService().CreateAsync(new WoodTypeDraft("Maple", 10m, true), "key-1", s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(_store.Created);
    }

    [Fact]
    public async Task CreateAsync_InvalidValues_RejectsWithoutWritingAsync()
    {
        Result result = await CreateService().CreateAsync(new WoodTypeDraft("  ", 10m, true), "key-1", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(_store.Created);
    }

    [Fact]
    public async Task CreateAsync_MissingKey_RejectsWithoutWritingAsync()
    {
        Result result = await CreateService().CreateAsync(new WoodTypeDraft("Maple", 10m, true), " ", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(_store.Created);
    }

    [Fact]
    public async Task CreateAsync_ValidDraft_SavesTrimmedActiveWoodTypeAsync()
    {
        Result result = await CreateService().CreateAsync(new WoodTypeDraft("  Maple ", 10m, false), "key-1", s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        WoodTypeDraft saved = Assert.Single(_store.Created);
        Assert.Equal("Maple", saved.Name);
        Assert.True(saved.IsActive);
    }

    [Fact]
    public async Task CreateAsync_SameKeyAndPayload_ReplaysWithoutASecondWriteAsync()
    {
        WoodTypeService service = CreateService();
        var draft = new WoodTypeDraft("Maple", 10m, true);

        Result first = await service.CreateAsync(draft, "key-1", s_owner, CancellationToken.None);
        Result second = await service.CreateAsync(draft, "key-1", s_owner, CancellationToken.None);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Single(_store.Created);
    }

    [Fact]
    public async Task CreateAsync_SameKeyDifferentPayload_IsAnIdempotencyConflictAsync()
    {
        WoodTypeService service = CreateService();
        await service.CreateAsync(new WoodTypeDraft("Maple", 10m, true), "key-1", s_owner, CancellationToken.None);

        Result second = await service.CreateAsync(new WoodTypeDraft("Maple", 11m, true), "key-1", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.IdempotencyConflict, second.Error.Code);
        Assert.Single(_store.Created);
    }

    [Fact]
    public async Task CreateAsync_StoreRejectsDuplicate_ReturnsTheFailureAsync()
    {
        _store.CreateResult = Result.Failure(ErrorCode.Validation, "A wood type with this name already exists.");

        Result result = await CreateService().CreateAsync(new WoodTypeDraft("Maple", 10m, true), "key-1", s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
    }

    [Fact]
    public async Task UpdateAsync_Staff_IsForbiddenAsync()
    {
        Result result = await CreateService().UpdateAsync(
            Guid.NewGuid(), new WoodTypeDraft("Maple", 10m, true), "\"AAAAAAAAAAE=\"", s_staff, CancellationToken.None);

        Assert.Equal(ErrorCode.Forbidden, result.Error.Code);
        Assert.Empty(_store.Updated);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token")]
    public async Task UpdateAsync_MissingOrMalformedVersion_IsStaleAsync(string? eTag)
    {
        Result result = await CreateService().UpdateAsync(
            Guid.NewGuid(), new WoodTypeDraft("Maple", 10m, true), eTag, s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
        Assert.Empty(_store.Updated);
    }

    [Fact]
    public async Task UpdateAsync_InvalidPrice_RejectsBeforeTheStoreAsync()
    {
        Result result = await CreateService().UpdateAsync(
            Guid.NewGuid(), new WoodTypeDraft("Maple", -1m, true), ETag.Encode(new byte[8]), s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.Validation, result.Error.Code);
        Assert.Empty(_store.Updated);
    }

    [Fact]
    public async Task UpdateAsync_ValidDraft_PassesTrimmedValuesAndDecodedVersionAsync()
    {
        var id = Guid.NewGuid();
        byte[] version = [0, 0, 0, 0, 0, 0, 0, 7];

        Result result = await CreateService().UpdateAsync(
            id, new WoodTypeDraft(" Maple ", 11m, false), ETag.Encode(version), s_owner, CancellationToken.None);

        Assert.True(result.IsSuccess);
        (Guid savedId, WoodTypeDraft draft, byte[] expected) = Assert.Single(_store.Updated);
        Assert.Equal(id, savedId);
        Assert.Equal("Maple", draft.Name);
        Assert.False(draft.IsActive);
        Assert.Equal(version, expected);
    }

    [Fact]
    public async Task UpdateAsync_StoreReportsStaleVersion_ReturnsStaleAsync()
    {
        _store.UpdateResult = Result.Failure(ErrorCode.StaleVersion, "stale");

        Result result = await CreateService().UpdateAsync(
            Guid.NewGuid(), new WoodTypeDraft("Maple", 10m, true), ETag.Encode(new byte[8]), s_owner, CancellationToken.None);

        Assert.Equal(ErrorCode.StaleVersion, result.Error.Code);
    }

    private WoodTypeService CreateService() => new(_store, new IdempotencyPipeline(new StockTestIdempotencyStore()));

    private sealed class FakeWoodTypeStore : IWoodTypeStore
    {
        public List<WoodTypeRecord> Records { get; } = [];

        public List<WoodTypeDraft> Created { get; } = [];

        public List<(Guid Id, WoodTypeDraft Draft, byte[] Version)> Updated { get; } = [];

        public Result CreateResult { get; set; } = Result.Success();

        public Result UpdateResult { get; set; } = Result.Success();

        public int ListCalls { get; private set; }

        public bool LastIncludeArchived { get; private set; }

        public Task<IReadOnlyList<WoodTypeRecord>> ListAsync(bool includeArchived, CancellationToken cancellationToken)
        {
            ListCalls++;
            LastIncludeArchived = includeArchived;
            return Task.FromResult<IReadOnlyList<WoodTypeRecord>>([.. Records]);
        }

        public Task<Result> CreateAsync(WoodTypeDraft draft, CancellationToken cancellationToken)
        {
            if (CreateResult.IsSuccess)
            {
                Created.Add(draft);
            }

            return Task.FromResult(CreateResult);
        }

        public Task<Result> UpdateAsync(Guid id, WoodTypeDraft draft, byte[] expectedVersion, CancellationToken cancellationToken)
        {
            if (UpdateResult.IsSuccess)
            {
                Updated.Add((id, draft, expectedVersion));
            }

            return Task.FromResult(UpdateResult);
        }
    }
}
