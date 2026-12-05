using PenguinPlank.Contracts.Expenses;

namespace PenguinPlank.Web.Api;

/// <summary>Owner-only business expense client.</summary>
public interface IExpenseApiClient
{
    Task<ApiResult<IReadOnlyList<ExpenseResponse>>> ListAsync(int year);
    Task<ApiResult> CreateAsync(ExpenseContract draft, string key);
    Task<ApiResult> UpdateAsync(Guid id, ExpenseContract draft, string eTag);
    Task<ApiResult<IReadOnlyList<ReceiptResponse>>> ListReceiptsAsync(Guid expenseId);
    Task<ApiResult<ReceiptResponse>> UploadReceiptAsync(Guid expenseId, Guid receiptId, byte[] content, string contentType);
}

public sealed class ExpenseApiClient(ApiRequestSender sender) : IExpenseApiClient
{
    public Task<ApiResult<IReadOnlyList<ExpenseResponse>>> ListAsync(int year) =>
        sender.GetAsync<IReadOnlyList<ExpenseResponse>>($"api/v1/expenses?year={year}", CancellationToken.None);

    public Task<ApiResult> CreateAsync(ExpenseContract draft, string key) =>
        sender.SendAsync(HttpMethod.Post, "api/v1/expenses", draft, null, key, CancellationToken.None);

    public Task<ApiResult> UpdateAsync(Guid id, ExpenseContract draft, string eTag) =>
        sender.SendAsync(HttpMethod.Put, $"api/v1/expenses/{id:D}", draft, eTag, null, CancellationToken.None);

    public Task<ApiResult<IReadOnlyList<ReceiptResponse>>> ListReceiptsAsync(Guid expenseId) =>
        sender.GetAsync<IReadOnlyList<ReceiptResponse>>($"api/v1/expenses/{expenseId:D}/receipts", CancellationToken.None);

    public Task<ApiResult<ReceiptResponse>> UploadReceiptAsync(Guid expenseId, Guid receiptId, byte[] content, string contentType) =>
        sender.SendBytesAsync<ReceiptResponse>(HttpMethod.Put, $"api/v1/expenses/{expenseId:D}/receipts/{receiptId:D}",
            content, contentType, receiptId.ToString("D"), CancellationToken.None);
}
