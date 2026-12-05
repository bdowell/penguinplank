using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using PenguinPlank.Contracts.Expenses;

namespace IntegrationTests.Acceptance;

[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ExpenseApiTests(AcceptanceApiFactory factory)
{
    private const string Route = "/api/v1/expenses";

    [Fact]
    public async Task OwnerCanCreateReplayFilterAndEditWithConcurrencyAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        string vendor = $"vendor-{Guid.NewGuid():N}";
        string key = Guid.NewGuid().ToString();
        var draft = new ExpenseContract(new DateOnly(2026, 12, 1), "Wood", vendor, "", 10.25m, "USD", null);

        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, Route, draft, key);
        using HttpResponseMessage replay = await SendAsync(owner, HttpMethod.Post, Route, draft, key);
        using HttpResponseMessage conflict = await SendAsync(owner, HttpMethod.Post, Route, draft with { Amount = 11m }, key);
        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);

        ExpenseResponse saved = Assert.Single(await ListAsync(owner, 2026), item => item.Vendor == vendor);
        Assert.Null(saved.DeductiblePercent);
        Assert.DoesNotContain(await ListAsync(owner, 2025), item => item.Vendor == vendor);
        var edit = draft with { DeductiblePercent = 50m, Amount = 12m };
        using HttpResponseMessage updated = await SendAsync(owner, HttpMethod.Put, $"{Route}/{saved.Id}", edit, version: saved.ETag);
        using HttpResponseMessage stale = await SendAsync(owner, HttpMethod.Put, $"{Route}/{saved.Id}", draft, version: saved.ETag);
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        ExpenseResponse actual = Assert.Single(await ListAsync(owner, 2026), item => item.Vendor == vendor);
        Assert.Equal(12m, actual.Amount);
        Assert.Equal(50m, actual.DeductiblePercent);
        Assert.NotEqual(saved.ETag, actual.ETag);
    }

    [Fact]
    public async Task StaffAndRequestsWithoutCsrfAreRejectedAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");
        var draft = new ExpenseContract(new DateOnly(2026, 1, 1), "Wood", "Shop", "", 1m, "USD", null);
        using HttpResponseMessage read = await staff.GetAsync($"{Route}?year=2026");
        using HttpResponseMessage write = await SendAsync(staff, HttpMethod.Post, Route, draft, Guid.NewGuid().ToString());
        using HttpResponseMessage noCsrf = await SendAsync(owner, HttpMethod.Post, Route, draft, Guid.NewGuid().ToString(), csrf: false);
        using HttpResponseMessage noKey = await SendAsync(owner, HttpMethod.Post, Route, draft);
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
    }

    [Fact]
    public async Task ReceiptsArePrivateBoundedAndRetryableAsync()
    {
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(factory);
        using HttpClient staff = await AcceptanceApiSession.AuthenticateNewStaffAsync(
            factory, $"staff-{Guid.NewGuid():N}@example.test", "Staff!Member#2025");
        string vendor = $"receipt-{Guid.NewGuid():N}";
        var draft = new ExpenseContract(new DateOnly(2026, 1, 1), "Wood", vendor, "", 1m, "USD", null);
        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, Route, draft, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        ExpenseResponse expense = Assert.Single(await ListAsync(owner, 2026), item => item.Vendor == vendor);
        Guid receiptId = Guid.NewGuid();
        string path = $"{Route}/{expense.Id:D}/receipts/{receiptId:D}";
        byte[] pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nreceipt");
        using HttpResponseMessage uploaded = await UploadAsync(owner, path, pdf, "application/pdf");
        using HttpResponseMessage replay = await UploadAsync(owner, path, pdf, "application/pdf");
        using HttpResponseMessage conflict = await UploadAsync(owner, path, Encoding.ASCII.GetBytes("%PDF-1.7\nother"), "application/pdf");
        using HttpResponseMessage invalid = await UploadAsync(owner, $"{Route}/{expense.Id:D}/receipts/{Guid.NewGuid():D}", Encoding.ASCII.GetBytes("<html>"), "application/pdf");
        using HttpResponseMessage noCsrf = await UploadAsync(owner, $"{Route}/{expense.Id:D}/receipts/{Guid.NewGuid():D}", pdf, "application/pdf", csrf: false);
        using HttpResponseMessage staffDownload = await staff.GetAsync(path);
        using HttpResponseMessage staffUpload = await UploadAsync(staff, $"{Route}/{expense.Id:D}/receipts/{Guid.NewGuid():D}", pdf, "application/pdf");
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffDownload.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, staffUpload.StatusCode);

        using HttpResponseMessage downloaded = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
        Assert.Equal(pdf, await downloaded.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", downloaded.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("no-store", downloaded.Headers.CacheControl?.ToString());
        List<ReceiptResponse>? receipts = await owner.GetFromJsonAsync<List<ReceiptResponse>>($"{Route}/{expense.Id:D}/receipts");
        Assert.Equal(receiptId, Assert.Single(receipts!).Id);
        using HttpResponseMessage wrongExpense = await owner.GetAsync($"{Route}/{Guid.NewGuid():D}/receipts/{receiptId:D}");
        Assert.Equal(HttpStatusCode.NotFound, wrongExpense.StatusCode);
    }

    private static async Task<IReadOnlyList<ExpenseResponse>> ListAsync(HttpClient client, int year) =>
        await client.GetFromJsonAsync<List<ExpenseResponse>>($"{Route}?year={year}") ?? throw new InvalidOperationException("No expense response.");

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, HttpMethod method, string path, ExpenseContract draft, string? key = null, string? version = null, bool csrf = true)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(draft) };
        if (csrf)
        {
            request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        if (version is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        }
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, string path, byte[] content, string type, bool csrf = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = new ByteArrayContent(content) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(type);
        if (csrf)
        {
            request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        }

        return await client.SendAsync(request);
    }
}
