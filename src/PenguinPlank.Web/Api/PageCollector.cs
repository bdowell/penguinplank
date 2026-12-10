using PenguinPlank.Contracts.Common;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Reads every page of a paged list, for figures that must cover all records rather than the first page. Display lists keep
/// their own paging.
/// </summary>
public static class PageCollector
{
    /// <summary>The page size requested; the API clamps larger values.</summary>
    public const int PageSize = 200;

    /// <summary>A guard against a server that keeps reporting more records than it returns.</summary>
    public const int MaximumPages = 500;

    /// <summary>Reads pages until the reported total is reached.</summary>
    /// <typeparam name="T">The item type.</typeparam>
    /// <param name="fetch">Reads one page.</param>
    /// <returns>Every item, or the first failure. A partial list is never returned.</returns>
    public static async Task<ApiResult<IReadOnlyList<T>>> CollectAsync<T>(Func<PagingOptions, Task<ApiResult<PagedResponse<T>>>> fetch)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        List<T> items = [];
        for (int page = 1; page <= MaximumPages; page++)
        {
            ApiResult<PagedResponse<T>> result = await fetch(new PagingOptions(Page: page, PageSize: PageSize)).ConfigureAwait(false);
            if (!result.IsSuccess || result.Value is null)
            {
                // ApiRequestSender never returns a success without a value, so this branch is a failure with an error.
                return ApiResult.Failure<IReadOnlyList<T>>(result.Error!);
            }

            items.AddRange(result.Value.Items);
            if (result.Value.Items.Count == 0 || items.Count >= result.Value.TotalCount)
            {
                return ApiResult.Success<IReadOnlyList<T>>(items);
            }
        }

        return ApiResult.Failure<IReadOnlyList<T>>(new ApiError(ApiErrorKind.Unexpected, null, null, "The list has more pages than can be read.", null, null));
    }
}
