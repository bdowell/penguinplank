using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Application.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>EF Core mapping for <see cref="StoredPublishAuditEntry"/> (migration <c>AddSocialPublishing</c>). Append-only.</summary>
internal sealed class PublishAuditEntryConfiguration : IEntityTypeConfiguration<StoredPublishAuditEntry>
{
    public void Configure(EntityTypeBuilder<StoredPublishAuditEntry> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("PublishAuditEntries", table =>
        {
            table.HasTrigger(PublishingTriggers.AuditAppendOnly);
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_PublishAuditEntries_ActorType", PublishingSchema.EnumCheck<PublishAuditActorType>("ActorType"));
            table.HasCheckConstraint("CK_PublishAuditEntries_OwnerHasActor", "[ActorType] <> 'Owner' OR [ActorId] IS NOT NULL");
            table.HasCheckConstraint("CK_PublishAuditEntries_EventTypeNotBlank", "LEN(LTRIM(RTRIM([EventType]))) > 0");
        });
        builder.Property(entry => entry.OccurredAtUtc).HasColumnType("datetimeoffset");
        builder.Property(entry => entry.ActorType).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired();
        builder.Property(entry => entry.EventType).HasColumnType("nvarchar(64)").IsRequired();
        builder.Property(entry => entry.DetailRedacted).HasColumnType("nvarchar(2000)").IsRequired();
        builder.Property(entry => entry.OwnerAuthorizationRef).HasColumnType("nvarchar(200)");
        builder.HasOne<StoredPublishApproval>().WithMany().HasForeignKey(entry => entry.ApprovalId);
        builder.HasOne<StoredPublishJob>().WithMany().HasForeignKey(entry => entry.JobId);
        builder.HasIndex(entry => new { entry.ApprovalId, entry.OccurredAtUtc }).HasDatabaseName("IX_PublishAuditEntries_ApprovalId_OccurredAtUtc");
        builder.HasIndex(entry => new { entry.JobId, entry.OccurredAtUtc }).HasDatabaseName("IX_PublishAuditEntries_JobId_OccurredAtUtc");
    }
}
