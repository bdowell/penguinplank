using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Marketing.Publishing;
using UnitTests.Marketing.Publishing.Contracts;

namespace IntegrationTests.Marketing.Publishing.Stores;

/// <summary>
/// The error mapping of <see cref="EfPublishAuditLog"/> against the real constraints. These tests use the log directly, not the
/// parent-creating wrapper of the contract harness, so the foreign key violations are real.
/// </summary>
[Collection(PublishingStoreTestGroup.Name)]
public sealed class SqlPublishingAuditLogTests(PublishingStoreDatabase database)
{
    private static readonly DateTimeOffset s_now = PublishingTestData.Now;

    [Fact]
    public async Task AppendAsync_EntryNamingAnUnknownApproval_ReturnsNotFoundAndWritesNothingAsync()
    {
        var log = new EfPublishAuditLog(database.CreateFactory());
        var entry = new PublishAuditEntry(Guid.NewGuid(), s_now, PublishAuditActorType.System, null, "Test", Guid.NewGuid(), null, "detail");

        Result result = await log.AppendAsync(entry, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Equal(0, await CountAsync(entry.EntryId));
    }

    [Fact]
    public async Task AppendAsync_EntryNamingAnUnknownJob_ReturnsNotFoundAndWritesNothingAsync()
    {
        var log = new EfPublishAuditLog(database.CreateFactory());
        var entry = new PublishAuditEntry(Guid.NewGuid(), s_now, PublishAuditActorType.System, null, "Test", null, Guid.NewGuid(), "detail");

        Result result = await log.AppendAsync(entry, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.NotFound, result.Error.Code);
        Assert.Equal(0, await CountAsync(entry.EntryId));
    }

    [Fact]
    public async Task AppendAsync_CheckConstraintViolation_PropagatesInsteadOfBecomingNotFoundAsync()
    {
        var log = new EfPublishAuditLog(database.CreateFactory());

        // The domain entry validates the event type and the Owner actor, so the one CHECK its constructor cannot see is the actor
        // type of an undefined enum value, which is written as the text "7" and violates CK_PublishAuditEntries_ActorType.
        var entry = new PublishAuditEntry(Guid.NewGuid(), s_now, (PublishAuditActorType)7, null, "Test", null, null, "detail");

        DbUpdateException thrown = await Assert.ThrowsAsync<DbUpdateException>(() => log.AppendAsync(entry, CancellationToken.None));

        SqlException sql = Assert.IsType<SqlException>(thrown.InnerException);
        Assert.Contains(sql.Errors.Cast<SqlError>(), error => error.Number == 547 && error.Message.Contains("CK_PublishAuditEntries_ActorType", StringComparison.Ordinal));
        Assert.Equal(0, await CountAsync(entry.EntryId));
    }

    [Theory]
    [InlineData("CK_PublishAuditEntries_ActorType")]
    [InlineData("CK_PublishAuditEntries_OwnerHasActor")]
    [InlineData("CK_PublishAuditEntries_EventTypeNotBlank")]
    public async Task AuditTable_CheckConstraint_ExistsAsync(string constraintName)
    {
        // Domain validation makes the last two unreachable through the store, so their existence is asserted through the catalog.
        int found = await new PublishingDb(database.ConnectionString).ScalarAsync<int>(
            "SELECT COUNT(*) FROM sys.check_constraints WHERE [name] = @name AND parent_object_id = OBJECT_ID(N'PublishAuditEntries')",
            new SqlParameter("@name", constraintName));

        Assert.Equal(1, found);
    }

    private Task<int> CountAsync(Guid entryId) =>
        new PublishingDb(database.ConnectionString).ScalarAsync<int>("SELECT COUNT(*) FROM [PublishAuditEntries] WHERE [Id] = @id", new SqlParameter("@id", entryId));
}
