using PenguinPlank.Contracts.Common;
using PenguinPlank.Web.Api;

namespace PenguinPlank.UnitTests.Web;

public sealed class PageCollectorTests
{
    [Fact]
    public async Task CollectAsync_MoreThanOnePage_ReadsEveryPageInOrderAsync()
    {
        int[] all = [.. Enumerable.Range(1, 450)];
        List<int?> pagesRead = [];

        ApiResult<IReadOnlyList<int>> result = await PageCollector.CollectAsync(paging =>
        {
            pagesRead.Add(paging.Page);
            int page = paging.Page ?? 1;
            int size = paging.PageSize ?? PageCollector.PageSize;
            return Task.FromResult(ApiResult.Success(new PagedResponse<int>
            {
                Items = [.. all.Skip((page - 1) * size).Take(size)],
                TotalCount = all.Length,
                PageNumber = page,
                PageSize = size,
            }));
        });

        Assert.Equal(all, result.Value);
        Assert.Equal([1, 2, 3], pagesRead);
    }

    [Fact]
    public async Task CollectAsync_ALaterPageFails_ReturnsTheFailureNotAPartialListAsync()
    {
        ApiResult<IReadOnlyList<int>> result = await PageCollector.CollectAsync(paging =>
            Task.FromResult(paging.Page == 2
                ? ApiResult.Failure<PagedResponse<int>>(new ApiError(ApiErrorKind.Server, 500, null, "Failed", null, null))
                : ApiResult.Success(new PagedResponse<int> { Items = [.. Enumerable.Range(1, 200)], TotalCount = 300, PageNumber = 1, PageSize = 200 })));

        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
    }
}
