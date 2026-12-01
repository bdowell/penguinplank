using PenguinPlank.Contracts.Catalog;
using PenguinPlank.Web.Api;
using PenguinPlank.Web.Catalog;

namespace PenguinPlank.UnitTests.Web;

public sealed class CatalogCreateSessionTests
{
    private static readonly CreateProductContract s_request = new() { Name = "Plank" };

    private sealed class SequentialKeys : IIdempotencyKeyGenerator
    {
        private int _next;

        public string NewKey() => $"key-{++_next}";
    }

    private sealed class RecordingSender
    {
        private readonly Queue<ApiResult<CreatedResource>> _results;

        public RecordingSender(params ApiResult<CreatedResource>[] results)
        {
            _results = new Queue<ApiResult<CreatedResource>>(results);
        }

        public List<string> Keys { get; } = [];

        public Task<ApiResult<CreatedResource>> SendAsync(CreateProductContract request, string key, CancellationToken cancellationToken)
        {
            Keys.Add(key);
            return Task.FromResult(_results.Dequeue());
        }
    }

    private static ApiResult<CreatedResource> Fail(ApiErrorKind kind) =>
        ApiResult.Failure<CreatedResource>(new ApiError(kind, null, null, "title", null, null));

    private static ApiResult<CreatedResource> Created(Guid id) =>
        ApiResult.Success(new CreatedResource { Id = id });

    private static CatalogCreateSession<CreateProductContract> NewSession() => new(new SequentialKeys());

    [Fact]
    public async Task SubmitAsync_Success_ReportsCreatedIdAndDropsKeyAsync()
    {
        CatalogCreateSession<CreateProductContract> session = NewSession();
        Guid id = Guid.NewGuid();
        var sender = new RecordingSender(Created(id));

        bool saved = await session.SubmitAsync(s_request, sender.SendAsync);

        Assert.True(saved);
        Assert.Equal(CatalogCreateStatus.Created, session.Status);
        Assert.Equal(id, session.CreatedId);
        Assert.Null(session.PendingIdempotencyKey);
        Assert.False(session.CanSubmit);
    }

    [Theory]
    [InlineData(ApiErrorKind.Connectivity)]
    [InlineData(ApiErrorKind.Server)]
    public async Task SubmitAsync_UncertainFailureThenSameRequest_ReusesKeyAsync(ApiErrorKind kind)
    {
        CatalogCreateSession<CreateProductContract> session = NewSession();
        var sender = new RecordingSender(Fail(kind), Created(Guid.NewGuid()));

        await session.SubmitAsync(s_request, sender.SendAsync);

        Assert.Equal(CatalogCreateStatus.Unsaved, session.Status);
        Assert.Equal("key-1", session.PendingIdempotencyKey);
        Assert.Same(s_request, session.LastRequest);

        await session.SubmitAsync(s_request with { Name = "Plank" }, sender.SendAsync);

        Assert.Equal(["key-1", "key-1"], sender.Keys);
    }

    [Fact]
    public async Task SubmitAsync_ConnectivityLossThenChangedRequest_UsesNewKeyAsync()
    {
        CatalogCreateSession<CreateProductContract> session = NewSession();
        var sender = new RecordingSender(Fail(ApiErrorKind.Connectivity), Created(Guid.NewGuid()));

        await session.SubmitAsync(s_request, sender.SendAsync);
        await session.SubmitAsync(s_request with { Name = "Board" }, sender.SendAsync);

        Assert.Equal(["key-1", "key-2"], sender.Keys);
    }

    [Fact]
    public async Task SubmitAsync_ValidationFailureThenSameRequest_UsesNewKeyAndKeepsValuesAsync()
    {
        CatalogCreateSession<CreateProductContract> session = NewSession();
        var sender = new RecordingSender(Fail(ApiErrorKind.Validation), Created(Guid.NewGuid()));

        await session.SubmitAsync(s_request, sender.SendAsync);

        Assert.Equal(CatalogCreateStatus.Rejected, session.Status);
        Assert.Null(session.PendingIdempotencyKey);
        Assert.Same(s_request, session.LastRequest);

        await session.SubmitAsync(s_request, sender.SendAsync);

        Assert.Equal(["key-1", "key-2"], sender.Keys);
    }

    [Fact]
    public async Task SubmitAsync_Cancelled_KeepsKeyForResubmitAsync()
    {
        CatalogCreateSession<CreateProductContract> session = NewSession();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => session.SubmitAsync(s_request, (_, _, _) => throw new OperationCanceledException()));

        Assert.Equal(CatalogCreateStatus.Unsaved, session.Status);
        Assert.Equal("key-1", session.PendingIdempotencyKey);
    }
}
