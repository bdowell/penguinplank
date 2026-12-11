using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PenguinPlank.Application.Catalog;
using PenguinPlank.Application.CatalogImport;
using PenguinPlank.Domain.Common;
using static IntegrationTests.Acceptance.ImportSqlHarness;

namespace IntegrationTests.Acceptance;

/// <summary>
/// Requirement 19.8: the "Cost per item" value of the committed Shopify export never appears in the stored preview
/// content, any row message, the error report, any audit entry, or any log output. The import runs through the real
/// HTTP pipeline against real SQL Server: upload, review, report, apply, and the run lookup, followed by a scan of every
/// text column of every table and of the log entries written meanwhile. Each scan has a positive control, so a scan that
/// cannot see anything fails the test.
/// </summary>
[Collection(AcceptanceApiTestGroup.Name)]
public sealed class ImportCostSentinelTests
{
    private const string Root = "/api/v1/catalog-imports";

    private readonly AcceptanceApiFactory _factory;
    private readonly ImportSqlHarness _harness;

    public ImportCostSentinelTests(AcceptanceApiFactory factory)
    {
        _factory = factory;
        _harness = new ImportSqlHarness(factory);
    }

    [Fact]
    public async Task CommittedExport_ThroughUploadReviewReportAndApply_NeverExposesTheCostValueAsync()
    {
        _factory.LogProbe.Watch(CostSentinel);
        using HttpClient owner = await AcceptanceApiSession.AuthenticateOwnerAsync(_factory);
        Guid connectionId = await _harness.SeedConnectionAsync();
        byte[] export = await File.ReadAllBytesAsync(FindFixture());
        Assert.Contains(CostSentinel, System.Text.Encoding.UTF8.GetString(export), StringComparison.Ordinal);

        // Upload and review.
        using HttpResponseMessage created = await SendAsync(owner, HttpMethod.Post, $"{Root}/previews?connectionId={connectionId}&unitOfMeasure=each&fileName=export.csv", Csv(export));
        string previewText = await created.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        JsonElement preview = JsonDocument.Parse(previewText).RootElement;
        Guid previewId = preview.GetProperty("previewId").GetGuid();
        Assert.Contains("Cost per item", preview.GetProperty("notImportedColumns").EnumerateArray().Select(column => column.GetString()));
        string rowsText = await ReadAllRowPagesAsync(owner, previewId);
        Assert.Contains("\"messages\":[{", rowsText, StringComparison.Ordinal);
        using HttpResponseMessage report = await owner.GetAsync($"{Root}/previews/{previewId}/report");
        string reportText = await report.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(reportText));
        AssertNoSentinel("preview response", previewText);
        AssertNoSentinel("row messages", rowsText);
        AssertNoSentinel("error report", reportText);

        // The stored preview content: decoded through the real store, and as raw column values.
        using (IServiceScope scope = await _harness.CreateRequestScopeAsync())
        {
            ImportContent content = (await scope.ServiceProvider.GetRequiredService<IImportPreviewStore>()
                .GetContentAsync(previewId, CancellationToken.None))!;
            Assert.DoesNotContain(content.Records.SelectMany(record => record.Values), value => value is not null && value.Contains(CostSentinel, StringComparison.Ordinal));
            Assert.DoesNotContain(content.Columns, column => column.Contains(CostSentinel, StringComparison.Ordinal));
            Assert.Contains("Cost per item", content.ToParseResult().Header.NotImportedColumns);
        }

        Assert.Empty(await FindInTextColumnsAsync(CostSentinel));

        // Apply, then the run, the audit entries, and every table.
        int creates = preview.GetProperty("selectedCreateCount").GetInt32();
        Assert.True(creates > 0);
        using HttpResponseMessage applied = await SendAsync(
            owner,
            HttpMethod.Post,
            $"{Root}/previews/{previewId}/apply",
            new StringContent($$"""{"expectedCreateRows":{{creates}},"expectedUpdateRows":0}""", System.Text.Encoding.UTF8, "application/json"));
        string appliedText = await applied.Content.ReadAsStringAsync();
        Assert.True(applied.StatusCode == HttpStatusCode.OK, $"Apply returned {(int)applied.StatusCode}: {appliedText}");
        Guid runId = JsonDocument.Parse(appliedText).RootElement.GetProperty("runId").GetGuid();
        using HttpResponseMessage run = await owner.GetAsync($"{Root}/runs/{runId}");
        string runText = await run.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        AssertNoSentinel("apply response", appliedText);
        AssertNoSentinel("run response", runText);
        Assert.Empty(await FindInTextColumnsAsync(CostSentinel));

        // The audit entries of the apply exist (so the scan above was not vacuous) and carry no cost.
        string[] auditSummaries = await ReadAuditSummariesAsync(runId);
        Assert.NotEmpty(auditSummaries);
        Assert.All(auditSummaries, summary => Assert.DoesNotContain(CostSentinel, summary, StringComparison.Ordinal));

        // Positive controls: the table scan finds a value that is stored, and the log probe sees a logged value.
        Assert.Contains("dbo.AuditEntries.PermittedChangeSummary", await FindInTextColumnsAsync(runId.ToString()));
        const string control = "LOG-PROBE-CONTROL-4417";
        _factory.LogProbe.Watch(control);
        _factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("ImportCostSentinelTests")
            .Log(LogLevel.Information, new EventId(1), control, null, (state, _) => "Control entry " + state);
        Assert.Single(_factory.LogProbe.LeaksOf(control));
        Assert.Empty(_factory.LogProbe.LeaksOf(CostSentinel));
    }

    [Fact]
    public async Task FailedApply_FailureMessageAndFailureAuditDoNotContainTheCostValueAsync()
    {
        _factory.LogProbe.Watch(CostSentinel);
        string token = NewToken();
        Guid connectionId = await _harness.SeedConnectionAsync();
        ImportPreviewSummary preview = await _harness.CreatePreviewAsync(
            connectionId,
            BuildCsv(new CsvProduct($"tray-{token}", $"Tray {token}", "<p>d</p>", "Tray", [new CsvVariant(string.Empty, $"TRAY-{token}", 9m)])));

        Result<ImportRunRecord> failed = await _harness.ApplyAsync(
            preview,
            overrides: provider => [new InterceptingCatalogWriter(provider.GetRequiredService<ICatalogWriter>())
            {
                BeforeCreateVariantAsync = (_, _) => Task.FromResult<Result<Guid>?>(Result.Failure<Guid>(ErrorCode.Validation, "Simulated row failure.")),
            }]);

        Assert.True(failed.IsFailure);
        Assert.Equal(ErrorCode.ImportApplyRejected, failed.Error.Code);
        AssertNoSentinel("failure message", failed.Error.Message);
        Assert.All(failed.Error.GetRows(), row => AssertNoSentinel("failure row", $"{row.Handle} {row.Sku} {row.Code}"));
        string[] summaries = await ReadFailureAuditSummariesAsync(preview.Preview.PreviewId);
        Assert.Single(summaries);
        AssertNoSentinel("failure audit", summaries[0]);
        Assert.Empty(await FindInTextColumnsAsync(CostSentinel));
        Assert.Empty(_factory.LogProbe.LeaksOf(CostSentinel));
    }

    private static void AssertNoSentinel(string where, string text)
    {
        Assert.False(text.Contains(CostSentinel, StringComparison.Ordinal), $"The cost value appears in the {where}.");
    }

    private static ByteArrayContent Csv(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return content;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string route, HttpContent content)
    {
        using var request = new HttpRequestMessage(method, route) { Content = content };
        request.Headers.Add("X-CSRF-TOKEN", await AcceptanceApiSession.FetchCsrfTokenAsync(client));
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    private static async Task<string> ReadAllRowPagesAsync(HttpClient owner, Guid previewId)
    {
        var all = new System.Text.StringBuilder();
        for (int page = 1; page <= 20; page++)
        {
            using HttpResponseMessage response = await owner.GetAsync($"{Root}/previews/{previewId}/rows?page={page}&pageSize=100");
            string text = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            all.Append(text);
            int count = JsonDocument.Parse(text).RootElement.GetProperty("items").GetArrayLength();
            if (count < 100)
            {
                break;
            }
        }

        return all.ToString();
    }

    private async Task<string[]> ReadAuditSummariesAsync(Guid runId)
    {
        await using SqlConnection connection = new(_factory.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(
            "SELECT PermittedChangeSummary FROM AuditEntries WHERE PermittedChangeSummary LIKE '%' + @run + '%'", connection);
        command.Parameters.AddWithValue("@run", runId.ToString());
        return await ReadStringsAsync(command);
    }

    private async Task<string[]> ReadFailureAuditSummariesAsync(Guid previewId)
    {
        await using SqlConnection connection = new(_factory.ConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = new(
            "SELECT PermittedChangeSummary FROM AuditEntries WHERE Action = 'ImportRunFailed' AND EntityId = @id", connection);
        command.Parameters.AddWithValue("@id", previewId);
        return await ReadStringsAsync(command);
    }

    private static async Task<string[]> ReadStringsAsync(SqlCommand command)
    {
        var values = new List<string>();
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return [.. values];
    }

    // Looks for the needle in every character and binary column of every table, so the scan covers the preview content,
    // the import run, the audit entries, the idempotency records, and the catalog itself.
    private async Task<IReadOnlyList<string>> FindInTextColumnsAsync(string needle)
    {
        await using SqlConnection connection = new(_factory.ConnectionString);
        await connection.OpenAsync();
        var columns = new List<(string Schema, string Table, string Column, string Type)>();
        await using (SqlCommand list = new(
            "SELECT c.TABLE_SCHEMA, c.TABLE_NAME, c.COLUMN_NAME, c.DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS c "
            + "JOIN INFORMATION_SCHEMA.TABLES t ON t.TABLE_SCHEMA = c.TABLE_SCHEMA AND t.TABLE_NAME = c.TABLE_NAME AND t.TABLE_TYPE = 'BASE TABLE' "
            + "WHERE c.DATA_TYPE IN ('nvarchar','varchar','nchar','char','ntext','text','varbinary')",
            connection))
        await using (SqlDataReader reader = await list.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3)));
            }
        }

        var found = new List<string>();
        foreach ((string schema, string table, string column, string type) in columns)
        {
            string target = $"[{schema}].[{table}]";
            string predicate = type == "varbinary"
                ? $"CHARINDEX(CAST(CAST(@needle AS varchar(max)) AS varbinary(max)), [{column}]) > 0 OR CHARINDEX(CAST(@needle AS varbinary(max)), [{column}]) > 0"
                : $"CAST([{column}] AS nvarchar(max)) LIKE '%' + @needle + '%'";
            await using SqlCommand scan = new($"SELECT TOP 1 1 FROM {target} WHERE {predicate}", connection);
            scan.Parameters.AddWithValue("@needle", needle);
            if (await scan.ExecuteScalarAsync() is not null)
            {
                found.Add($"{schema}.{table}.{column}");
            }
        }

        return found;
    }

    private static string FindFixture()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "tests", "Fixtures", "CatalogImport", "shopify-products-synthetic.csv");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("The synthetic Shopify export fixture was not found.");
    }
}
