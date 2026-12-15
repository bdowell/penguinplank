using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Domain.Marketing;
using PenguinPlank.Infrastructure.Persistence;
namespace IntegrationTests.Marketing.Publishing;
/// <summary>
/// Raw SQL access to one isolated test database plus builders for rows of the social publishing tables. Raw SQL is used on
/// purpose: the trigger and constraint tests must prove what the database itself accepts, whichever client writes.
/// </summary>
internal sealed class PublishingDb
{
    public static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private readonly string _connectionString;
    public PublishingDb(string connectionString)
    {
        _connectionString = connectionString;
    }
    public string ConnectionString => _connectionString;
    public static string Hash(char digit = 'a') => new(digit, 64);
    public static Guid NewId() => Guid.NewGuid();
    public PenguinPlankDbContext CreateContext() => new(new DbContextOptionsBuilder<PenguinPlankDbContext>().UseSqlServer(_connectionString).Options);
    public async Task<SqlConnection> OpenAsync()
    {
        SqlConnection connection = new(_connectionString);
        await connection.OpenAsync();
        return connection;
    }
    public async Task<int> ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using SqlConnection connection = await OpenAsync();
        return await ExecuteAsync(connection, null, sql, parameters);
    }
    public static async Task<int> ExecuteAsync(SqlConnection connection, SqlTransaction? transaction, string sql, params SqlParameter[] parameters)
    {
        await using SqlCommand command = new(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteNonQueryAsync();
    }
    public static async Task<T> ExecuteScalarAsync<T>(SqlConnection connection, string sql)
    {
        await using SqlCommand command = new(sql, connection);
        object? value = await command.ExecuteScalarAsync();
        return (T)Convert.ChangeType(value!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }
    public async Task<T> ScalarAsync<T>(string sql, params SqlParameter[] parameters)
    {
        await using SqlConnection connection = await OpenAsync();
        await using SqlCommand command = new(sql, connection);
        command.Parameters.AddRange(parameters);
        object? value = await command.ExecuteScalarAsync();
        return (T)Convert.ChangeType(value!, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }
    public async Task<List<string>> StringsAsync(string sql, params SqlParameter[] parameters)
    {
        await using SqlConnection connection = await OpenAsync();
        await using SqlCommand command = new(sql, connection);
        command.Parameters.AddRange(parameters);
        List<string> result = [];
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            result.Add(reader.GetString(0));
        }
        return result;
    }
    /// <summary>Runs a statement that must fail and returns the exception after checking that it carries the expected error number.</summary>
    public async Task<SqlException> ExpectErrorAsync(int errorNumber, string sql, params SqlParameter[] parameters)
    {
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(sql, parameters));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == errorNumber);
        return exception;
    }
    public async Task<SqlException> ExpectErrorAsync(int errorNumber, Func<SqlConnection, Task> action)
    {
        await using SqlConnection connection = await OpenAsync();
        SqlException exception = await Assert.ThrowsAsync<SqlException>(() => action(connection));
        Assert.Contains(exception.Errors.Cast<SqlError>(), error => error.Number == errorNumber);
        return exception;
    }
    public async Task InsertAsync(string table, IReadOnlyDictionary<string, object?> values)
    {
        await using SqlConnection connection = await OpenAsync();
        await InsertAsync(connection, null, table, values);
    }
    /// <summary>Inserts several rows with one multi-row <c>INSERT ... VALUES</c> statement. Every row must have the same columns.</summary>
    public async Task InsertManyAsync(string table, IReadOnlyList<Dictionary<string, object?>> rows)
    {
        string[] columns = [.. rows[0].Keys];
        List<SqlParameter> parameters = [];
        List<string> tuples = [];
        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            List<string> expressions = [];
            for (int columnIndex = 0; columnIndex < columns.Length; columnIndex++)
            {
                expressions.Add(ValueSql($"@r{rowIndex}c{columnIndex}", rows[rowIndex][columns[columnIndex]], parameters));
            }
            tuples.Add($"({string.Join(", ", expressions)})");
        }
        await ExecuteAsync($"INSERT INTO [{table}] ({string.Join(", ", columns.Select(column => $"[{column}]"))}) VALUES {string.Join(", ", tuples)}", [.. parameters]);
    }

    /// <summary>Returns <c>NULL</c> for a null value (so no typed parameter is needed) or adds a parameter and returns its name.</summary>
    private static string ValueSql(string name, object? value, List<SqlParameter> parameters)
    {
        if (value is null)
        {
            return "NULL";
        }
        parameters.Add(Parameter(name, value));
        return name;
    }
    public async Task UpdateAsync(string table, Guid id, params object?[] columnValuePairs)
    {
        List<string> sets = [];
        List<SqlParameter> parameters = [new SqlParameter("@id", id)];
        for (int index = 0; index < columnValuePairs.Length; index += 2)
        {
            sets.Add($"[{columnValuePairs[index]}] = {ValueSql($"@v{index}", columnValuePairs[index + 1], parameters)}");
        }
        await ExecuteAsync($"UPDATE [{table}] SET {string.Join(", ", sets)} WHERE Id = @id", [.. parameters]);
    }
    public static SqlParameter Parameter(string name, object? value)
    {
        SqlParameter parameter = new(name, value ?? DBNull.Value);
        if (value is DateTime)
        {
            parameter.SqlDbType = System.Data.SqlDbType.DateTime2;
            parameter.Scale = 7;
        }
        else if (value is null)
        {
            parameter.SqlDbType = System.Data.SqlDbType.NVarChar;
        }
        return parameter;
    }
    public async Task<Guid> InsertDraftAsync()
    {
        SocialDraft draft = new()
        {
            Id = NewId(),
            SourceType = SocialSourceType.Batch,
            SourceId = NewId(),
            VariantId = NewId(),
            Template = SocialTemplate.BehindTheScenes,
            SourceLabel = "Cherry cutting board",
            FacebookCaption = "Facebook caption",
            InstagramCaption = "Instagram caption",
            FactsSnapshot = "{}",
        };
        await using PenguinPlankDbContext context = CreateContext();
        context.SocialDrafts.Add(draft);
        await context.SaveChangesAsync();
        return draft.Id;
    }
    public static Dictionary<string, object?> ImageRow(Guid? id = null) => new()
    {
        ["Id"] = id ?? NewId(),
        ["StorageKey"] = $"key-{NewId():N}",
        ["MimeType"] = "image/jpeg",
        ["SizeBytes"] = 123456L,
        ["Width"] = 1080,
        ["Height"] = 1080,
        ["Sha256"] = Hash('a'),
        ["SourcePhotoId"] = NewId(),
        ["PurgedAtUtc"] = null,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    public static Dictionary<string, object?> ApprovalRow(Guid draftId, Guid imageId, Guid? id = null, string platform = "Facebook") => new()
    {
        ["Id"] = id ?? NewId(),
        ["DraftId"] = draftId,
        ["Platform"] = platform,
        ["State"] = "Pending",
        ["Caption"] = "Hello from the market",
        ["PreparedImageId"] = imageId,
        ["PreparedImageSha256"] = Hash('a'),
        ["PlannedAtUtc"] = Now.AddDays(2),
        ["PlannedLocalDateTime"] = new DateTime(2026, 12, 17, 4, 0, 0, DateTimeKind.Unspecified),
        ["SchedulingZoneId"] = "America/Los_Angeles",
        ["FallbackOccurrence"] = null,
        ["PostIntent"] = "Announcement",
        ["ImageRemediationKind"] = null,
        ["ImageRemediationParameters"] = string.Empty,
        ["ImageConfirmedAtUtc"] = Now,
        ["SourceType"] = "Batch",
        ["SourceId"] = NewId(),
        ["AcknowledgedWarningCodes"] = string.Empty,
        ["ContentHash"] = Hash('b'),
        ["InvalidationFingerprint"] = "{}",
        ["InvalidatedTrigger"] = null,
        ["CreatedBy"] = NewId(),
        ["ApprovedAtUtc"] = null,
        ["StateChangedAtUtc"] = Now,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    public static Dictionary<string, object?> JobRow(Guid approvalId, Guid? id = null) => new()
    {
        ["Id"] = id ?? NewId(),
        ["ApprovalId"] = approvalId,
        ["Status"] = "Scheduled",
        ["HoldReason"] = null,
        ["RemoteContainerId"] = null,
        ["RemotePostId"] = null,
        ["RemotePostUrl"] = null,
        ["ContainerReadyAtUtc"] = null,
        ["FencingToken"] = 0L,
        ["CurrentAttemptId"] = null,
        ["ClaimedAtUtc"] = null,
        ["LeaseExpiresAtUtc"] = null,
        ["NextAttemptAtUtc"] = Now,
        ["FailedAtUtc"] = null,
        ["TerminalAtUtc"] = null,
        ["LastErrorRedacted"] = null,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    public static Dictionary<string, object?> AttemptRow(Guid jobId, Guid? id = null, int attemptNumber = 1, long fencingToken = 1, string destination = "page-1") => new()
    {
        ["Id"] = id ?? NewId(),
        ["JobId"] = jobId,
        ["Destination"] = destination,
        ["AttemptNumber"] = attemptNumber,
        ["FencingToken"] = fencingToken,
        ["StartedAtUtc"] = Now,
        ["PublishCallStartedAtUtc"] = null,
        ["OutcomeRecordedAtUtc"] = null,
        ["CompletedAtUtc"] = null,
        ["Outcome"] = "Pending",
        ["RemoteContainerId"] = null,
        ["RemotePostId"] = null,
        ["DetailRedacted"] = null,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    public static Dictionary<string, object?> EvidenceRow(Guid approvalId, Guid? id = null) => new()
    {
        ["Id"] = id ?? NewId(),
        ["ApprovalId"] = approvalId,
        ["ImageSha256"] = Hash('a'),
        ["ImageWidth"] = 1080,
        ["ImageHeight"] = 1080,
        ["ImageSizeBytes"] = 123456L,
        ["ImageMimeType"] = "image/jpeg",
        ["ApprovedContentHash"] = Hash('b'),
        ["RemotePublicationId"] = null,
        ["PublishedAtUtc"] = null,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    public static Dictionary<string, object?> DeliveryLinkRow(Guid imageId, Guid approvalId) => new()
    {
        ["Id"] = NewId(),
        ["PreparedImageId"] = imageId,
        ["ApprovalId"] = approvalId,
        ["TokenHash"] = Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray(),
        ["IssuedAtUtc"] = Now,
        ["ExpiresAtUtc"] = Now.AddHours(1),
        ["RevokedAtUtc"] = null,
        ["ServeCount"] = 0,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    public static Dictionary<string, object?> AuditRow(Guid? approvalId = null, Guid? jobId = null) => new()
    {
        ["Id"] = NewId(),
        ["OccurredAtUtc"] = Now,
        ["ActorType"] = "System",
        ["ActorId"] = null,
        ["EventType"] = "ApprovalCreated",
        ["ApprovalId"] = approvalId,
        ["JobId"] = jobId,
        ["DetailRedacted"] = "detail",
        ["OwnerAuthorizationRef"] = null,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    public static Dictionary<string, object?> MetaConnectionRow(bool isCurrent = false) => new()
    {
        ["Id"] = NewId(),
        ["Route"] = "FacebookLogin",
        ["IsCurrent"] = isCurrent,
        ["FacebookState"] = "Active",
        ["InstagramState"] = "Active",
        ["GrantedScopes"] = "pages_manage_posts,instagram_content_publish",
        ["TokenType"] = null,
        ["IssuedAtUtc"] = Now,
        ["ExpiresAtUtc"] = null,
        ["DataAccessExpiresAtUtc"] = null,
        ["TokenInvalidatedAtUtc"] = null,
        ["TokenLastFour"] = "wxyz",
        ["UserTokenCiphertext"] = isCurrent ? new byte[] { 1, 2, 3 } : null,
        ["PageTokenCiphertext"] = isCurrent ? new byte[] { 4, 5, 6 } : null,
        ["PageId"] = "page-1",
        ["InstagramAccountId"] = "ig-1",
        ["InstagramAccountType"] = "Business",
        ["VisibilityStatus"] = "Public",
        ["InstagramAccountTypeConfirmedAtUtc"] = null,
        ["PagePublishingAuthorizationConfirmedAtUtc"] = null,
        ["PageTwoFactorConfirmedAtUtc"] = null,
        ["ConnectStateHash"] = null,
        ["ConnectStateExpiresAtUtc"] = null,
        ["CreatedAtUtc"] = Now,
        ["UpdatedAtUtc"] = Now,
    };
    /// <summary>Returns a copy of <paramref name="row"/> with the given column and value pairs replaced or added.</summary>
    public static Dictionary<string, object?> With(Dictionary<string, object?> row, params object?[] columnValuePairs)
    {
        Dictionary<string, object?> copy = new(row);
        for (int index = 0; index < columnValuePairs.Length; index += 2)
        {
            copy[(string)columnValuePairs[index]!] = columnValuePairs[index + 1];
        }
        return copy;
    }
    public async Task<Guid> InsertImageAsync(params object?[] overrides)
    {
        Dictionary<string, object?> row = With(ImageRow(), overrides);
        await InsertAsync("PreparedImages", row);
        return (Guid)row["Id"]!;
    }
    /// <summary>Inserts a Pending approval with a fresh draft and image. Returns the approval, draft and image ids.</summary>
    public async Task<(Guid ApprovalId, Guid DraftId, Guid ImageId)> InsertPendingApprovalAsync(string platform = "Facebook", params object?[] overrides)
    {
        Guid draftId = await InsertDraftAsync();
        Guid imageId = await InsertImageAsync();
        Dictionary<string, object?> row = With(ApprovalRow(draftId, imageId, platform: platform), overrides);
        await InsertAsync("PublishApprovals", row);
        return ((Guid)row["Id"]!, draftId, imageId);
    }
    public async Task<Guid> InsertJobAsync(Guid approvalId, params object?[] overrides)
    {
        Dictionary<string, object?> row = With(JobRow(approvalId), overrides);
        await InsertAsync("PublishJobs", row);
        return (Guid)row["Id"]!;
    }
    public async Task<Guid> InsertAttemptAsync(Guid jobId, params object?[] overrides)
    {
        Dictionary<string, object?> row = With(AttemptRow(jobId), overrides);
        await InsertAsync("PublishAttempts", row);
        return (Guid)row["Id"]!;
    }
    public async Task<Guid> InsertEvidenceAsync(Guid approvalId, params object?[] overrides)
    {
        Dictionary<string, object?> row = With(EvidenceRow(approvalId), overrides);
        await InsertAsync("PublishEvidence", row);
        return (Guid)row["Id"]!;
    }
    /// <summary>Runs the D3 sequence in one transaction: Pending approval, job, evidence, then Approved.</summary>
    public async Task<ApprovedGraph> InsertApprovedGraphAsync(string platform = "Facebook")
    {
        Guid draftId = await InsertDraftAsync();
        Guid imageId = await InsertImageAsync();
        Dictionary<string, object?> approval = ApprovalRow(draftId, imageId, platform: platform);
        Guid approvalId = (Guid)approval["Id"]!;
        Dictionary<string, object?> job = JobRow(approvalId);
        Dictionary<string, object?> evidence = EvidenceRow(approvalId);
        await using SqlConnection connection = await OpenAsync();
        await using SqlTransaction transaction = connection.BeginTransaction();
        await InsertAsync(connection, transaction, "PublishApprovals", approval);
        await InsertAsync(connection, transaction, "PublishJobs", job);
        await InsertAsync(connection, transaction, "PublishEvidence", evidence);
        await ExecuteAsync(
            connection,
            transaction,
            "UPDATE PublishApprovals SET State = 'Approved', ApprovedAtUtc = @at, StateChangedAtUtc = @at, UpdatedAtUtc = @at WHERE Id = @id",
            new SqlParameter("@at", Now),
            new SqlParameter("@id", approvalId));
        await transaction.CommitAsync();
        return new ApprovedGraph(draftId, imageId, approvalId, (Guid)job["Id"]!, (Guid)evidence["Id"]!);
    }
    public static async Task InsertAsync(SqlConnection connection, SqlTransaction? transaction, string table, IReadOnlyDictionary<string, object?> values)
    {
        string columns = string.Join(", ", values.Keys.Select(key => $"[{key}]"));
        List<SqlParameter> parameters = [];
        List<string> expressions = [];
        int position = 0;
        foreach (object? value in values.Values)
        {
            expressions.Add(ValueSql($"@p{position}", value, parameters));
            position++;
        }
        await ExecuteAsync(connection, transaction, $"INSERT INTO [{table}] ({columns}) VALUES ({string.Join(", ", expressions)})", [.. parameters]);
    }
    public async Task<object?> ColumnAsync(string table, Guid id, string column)
    {
        await using SqlConnection connection = await OpenAsync();
        await using SqlCommand command = new($"SELECT [{column}] FROM [{table}] WHERE Id = @id", connection);
        command.Parameters.AddWithValue("@id", id);
        object? value = await command.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }
    public async Task<int> CountAsync(string table, params Guid[] ids)
    {
        string list = string.Join(", ", ids.Select(id => $"'{id}'"));
        return await ScalarAsync<int>($"SELECT COUNT(*) FROM [{table}] WHERE Id IN ({list})");
    }
}
/// <summary>The ids of a fully approved publishing graph.</summary>
internal sealed record ApprovedGraph(Guid DraftId, Guid ImageId, Guid ApprovalId, Guid JobId, Guid EvidenceId);
