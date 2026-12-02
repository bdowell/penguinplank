using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Markets;

namespace PenguinPlank.Web.Api;

/// <summary>
/// Typed client for Event endpoints: Events, packing templates and plans, allocations, event stock
/// (pack, check, return, cancel), and the packing list.
/// </summary>
/// <remarks>
/// Edits and state changes on a mutable record take the ETag last read and surface a changed record as
/// <see cref="ApiErrorKind.StaleVersion"/>. Commands take an optional idempotency key; reuse it when the
/// user retries the same pending command. Owner-only operations (create or edit an Event, allocate,
/// release) are enforced by the server.
/// </remarks>
public interface IMarketsApiClient
{
    /// <summary>Lists Events.</summary>
    /// <param name="query">The filters and paging.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of Events.</returns>
    Task<ApiResult<PagedResponse<EventResponse>>> ListEventsAsync(EventListQuery query, CancellationToken cancellationToken = default);

    /// <summary>Gets an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The Event, whose <c>ETag</c> is the token for a later edit.</returns>
    Task<ApiResult<EventResponse>> GetEventAsync(Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Creates an Event.</summary>
    /// <param name="request">The new Event.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The id of the created Event.</returns>
    Task<ApiResult<CreatedResource>> CreateEventAsync(EventContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Edits an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The new Event details.</param>
    /// <param name="eTag">The ETag of the Event last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success, or a typed failure such as <see cref="ApiErrorKind.StaleVersion"/>.</returns>
    Task<ApiResult> UpdateEventAsync(Guid eventId, EventContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Changes an Event's status.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The new status.</param>
    /// <param name="eTag">The ETag of the Event last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success, or a typed failure such as <see cref="ApiErrorKind.StaleVersion"/>.</returns>
    Task<ApiResult> ChangeEventStatusAsync(Guid eventId, ChangeEventStatusContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Cancels an Event and reports the stock still to return.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The cancellation outcome with quantities still to return.</returns>
    Task<ApiResult<CancelEventResponse>> CancelEventAsync(Guid eventId, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Lists packing templates.</summary>
    /// <param name="paging">The paging options.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page of templates.</returns>
    Task<ApiResult<PagedResponse<PackingTemplateResponse>>> ListPackingTemplatesAsync(PagingOptions? paging = null, CancellationToken cancellationToken = default);

    /// <summary>Gets a packing template.</summary>
    /// <param name="templateId">The template id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The template.</returns>
    Task<ApiResult<PackingTemplateResponse>> GetPackingTemplateAsync(Guid templateId, CancellationToken cancellationToken = default);

    /// <summary>Creates a packing template.</summary>
    /// <param name="request">The new template.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The id of the created template.</returns>
    Task<ApiResult<CreatedResource>> CreatePackingTemplateAsync(PackingTemplateContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the packing items of an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The items grouped by kind.</returns>
    Task<ApiResult<EventPackingItemsResponse>> GetPackingItemsAsync(Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Creates the packing plan of an Event from a template.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The template choice.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of items created.</returns>
    Task<ApiResult<PackingPlanCreatedResponse>> CreatePackingPlanAsync(Guid eventId, CreatePackingPlanContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the allocations and shortages of an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The allocation summary.</returns>
    Task<ApiResult<EventAllocationsResponse>> GetAllocationsAsync(Guid eventId, CancellationToken cancellationToken = default);

    /// <summary>Allocates stock to an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The allocation.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The id of the created allocation.</returns>
    Task<ApiResult<AllocationCreatedResponse>> CreateAllocationAsync(Guid eventId, CreateAllocationContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Releases an allocation.</summary>
    /// <param name="allocationId">The allocation id.</param>
    /// <param name="eTag">The ETag of the allocation last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success, or a typed failure such as <see cref="ApiErrorKind.StaleVersion"/>.</returns>
    Task<ApiResult> ReleaseAllocationAsync(Guid allocationId, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Packs stock for a packing item, moving it to the Event location.</summary>
    /// <param name="packingItemId">The packing item id.</param>
    /// <param name="request">The quantity or pieces packed.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created movement id.</returns>
    Task<ApiResult<StockTransferResponse>> PackItemAsync(Guid packingItemId, PackItemContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Checks or unchecks a packing item.</summary>
    /// <param name="packingItemId">The packing item id.</param>
    /// <param name="request">The checked state and packed quantity.</param>
    /// <param name="eTag">The ETag of the item last read.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success, or a typed failure such as <see cref="ApiErrorKind.StaleVersion"/>.</returns>
    Task<ApiResult> CheckPackingItemAsync(Guid packingItemId, CheckPackingItemContract request, string eTag, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Returns stock from an Event location.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="request">The lines to return.</param>
    /// <param name="idempotencyKey">The optional idempotency key.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The created movement id.</returns>
    Task<ApiResult<StockTransferResponse>> ReturnEventStockAsync(Guid eventId, ReturnStockContract request, string? idempotencyKey = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the packing list of an Event.</summary>
    /// <param name="eventId">The Event id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The packing list.</returns>
    Task<ApiResult<PackingListResponse>> GetPackingListAsync(Guid eventId, CancellationToken cancellationToken = default);
}
