using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// EF Core mapping for <see cref="StoredPublishAttempt"/> (migration <c>AddSocialPublishing</c>). <c>Destination</c> uses
/// the ordinal collation so the destination history is keyed case-sensitively, as the Domain compares it.
/// </summary>
internal sealed class PublishAttemptConfiguration : IEntityTypeConfiguration<StoredPublishAttempt>
{
    public void Configure(EntityTypeBuilder<StoredPublishAttempt> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PublishAttempts", table =>
        {
            table.HasTrigger(PublishingTriggers.AttemptGuard);
            table.HasTrigger(PublishingTriggers.AttemptNoDelete);
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_PublishAttempts_Outcome", PublishingSchema.EnumCheck<AttemptOutcome>("Outcome"));
            table.HasCheckConstraint("CK_PublishAttempts_AttemptNumber", "[AttemptNumber] >= 1");
            table.HasCheckConstraint("CK_PublishAttempts_FencingToken", "[FencingToken] > 0");
            table.HasCheckConstraint("CK_PublishAttempts_DestinationNotBlank", "LEN(LTRIM(RTRIM([Destination]))) > 0");
            table.HasCheckConstraint(
                "CK_PublishAttempts_OutcomeRecordedMatchesOutcome",
                "([Outcome] = 'Pending' AND [OutcomeRecordedAtUtc] IS NULL) OR ([Outcome] <> 'Pending' AND [OutcomeRecordedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PublishAttempts_CompletedMatchesRecorded",
                "([CompletedAtUtc] IS NULL AND [OutcomeRecordedAtUtc] IS NULL) OR ([CompletedAtUtc] IS NOT NULL AND [OutcomeRecordedAtUtc] IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_PublishAttempts_UncertainAfterSendHasCallStart",
                "[Outcome] NOT IN ('TimeoutAfterSend', 'ConnectionLostAfterSend') OR [PublishCallStartedAtUtc] IS NOT NULL");
        });
        builder.Property(attempt => attempt.Destination).HasColumnType("nvarchar(64)").UseOrdinalCollation().IsRequired();
        builder.Property(attempt => attempt.FencingToken).HasColumnType("bigint");
        builder.Property(attempt => attempt.StartedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(attempt => attempt.PublishCallStartedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(attempt => attempt.OutcomeRecordedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(attempt => attempt.CompletedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(attempt => attempt.Outcome)
            .HasConversion<string>().HasMaxLength(32).UseOrdinalCollation().IsRequired()
            .HasDefaultValue(AttemptOutcome.Pending).ValueGeneratedNever();
        builder.Property(attempt => attempt.RemoteContainerId).HasColumnType("nvarchar(128)").UseOrdinalCollation();
        builder.Property(attempt => attempt.RemotePostId).HasColumnType("nvarchar(128)").UseOrdinalCollation();
        builder.Property(attempt => attempt.DetailRedacted).HasColumnType("nvarchar(2000)");
        builder.HasOne<StoredPublishJob>().WithMany().HasForeignKey(attempt => attempt.JobId);
        builder.HasIndex(attempt => new { attempt.JobId, attempt.AttemptNumber }).IsUnique().HasDatabaseName("UX_PublishAttempts_JobId_AttemptNumber");
        builder.HasIndex(attempt => new { attempt.JobId, attempt.FencingToken }).IsUnique().HasDatabaseName("UX_PublishAttempts_JobId_FencingToken");
        builder.HasIndex(attempt => attempt.JobId)
            .HasDatabaseName("IX_PublishAttempts_Outstanding")
            .HasFilter("[PublishCallStartedAtUtc] IS NOT NULL AND [OutcomeRecordedAtUtc] IS NULL");
    }
}
