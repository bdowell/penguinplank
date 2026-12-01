using Microsoft.EntityFrameworkCore;
using PenguinPlank.Application.Abstractions;
using PenguinPlank.Domain.Auditing;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Common;
using PenguinPlank.Infrastructure.Catalog.Import;
using PenguinPlank.Infrastructure.Persistence;

namespace IntegrationTests.Persistence;

/// <summary>
/// Integration tests that a failed <see cref="Result{T}"/> rolls the transaction back and that the failure
/// audit then survives it, against real SQL Server.
/// </summary>
[Collection(SqlServerDatabaseTestGroup.Name)]
public sealed class EfTransactionRunnerTests
{
    private readonly SqlServerDatabaseFixture _fixture;

    public EfTransactionRunnerTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task RunAsync_FailedResult_RollsBackAndFailureAuditSurvivesAsync()
    {
        Guid productId = Guid.NewGuid();
        Guid previewId = Guid.NewGuid();
        var actor = new ActorContext(Guid.NewGuid(), Role.Owner);

        await using (PenguinPlankDbContext context = _fixture.CreateContext())
        {
            var runner = new EfTransactionRunner(context);
            var auditor = new EfImportFailureAuditor(context, TimeProvider.System);

            Result<int> result = await runner.RunAsync<int>(
                async token =>
                {
                    context.Products.Add(new Product
                    {
                        Id = productId,
                        Name = "Rolled back",
                        PublicationState = PublicationState.Draft,
                        ActiveFlag = true,
                    });
                    await context.SaveChangesAsync(token);
                    return Result.Failure<int>(ErrorCode.ImportApplyRejected, "Rejected.");
                },
                CancellationToken.None);

            Assert.True(result.IsFailure);
            Assert.Empty(context.ChangeTracker.Entries());

            await auditor.RecordFailedApplyAsync(
                previewId,
                "abc123",
                result.Error.Code,
                actor,
                CancellationToken.None);
        }

        await using PenguinPlankDbContext verify = _fixture.CreateContext();
        Assert.False(await verify.Products.AnyAsync(product => product.Id == productId));

        AuditEntry entry = await verify.AuditEntries.SingleAsync(audit => audit.EntityId == previewId);
        Assert.Equal(actor.UserId, entry.ActorId);
        Assert.Equal("ImportRunFailed", entry.Action);
        Assert.Contains("ImportApplyRejected", entry.PermittedChangeSummary, StringComparison.Ordinal);
    }
}
