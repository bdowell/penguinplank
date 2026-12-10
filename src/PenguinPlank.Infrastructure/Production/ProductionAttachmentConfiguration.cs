using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Catalog;
using PenguinPlank.Domain.Production;
namespace PenguinPlank.Infrastructure.Production;

/// <summary>EF Core mapping for <see cref="ProductionAttachment"/>.</summary>
internal sealed class ProductionAttachmentConfiguration : IEntityTypeConfiguration<ProductionAttachment>
{
    public void Configure(EntityTypeBuilder<ProductionAttachment> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ProductionAttachments", table => table.HasCheckConstraint(
            "CK_ProductionAttachments_Scope",
            "([ProductId] IS NOT NULL OR [WorkflowStageId] IS NOT NULL) AND ([VariantId] IS NULL OR ([ProductId] IS NOT NULL AND [WorkflowStageId] IS NOT NULL AND [Kind] = 0))"));
        builder.Property(attachment => attachment.Title).IsRequired().HasMaxLength(AttachmentScopePolicy.MaximumTitleLength);
        builder.HasOne<Product>().WithMany().HasForeignKey(attachment => attachment.ProductId);
        builder.HasOne<ProductVariant>().WithMany().HasForeignKey(attachment => attachment.VariantId);
        builder.HasOne<ProductionWorkflow>().WithMany().HasForeignKey(attachment => attachment.ProductionWorkflowId);
        builder.HasOne<WorkflowStage>().WithMany().HasForeignKey(attachment => attachment.WorkflowStageId);
        builder.HasIndex(attachment => new { attachment.ProductId, attachment.WorkflowStageId });
        builder.HasIndex(attachment => new { attachment.ProductionWorkflowId, attachment.WorkflowStageId });
    }
}

/// <summary>EF Core mapping for the immutable <see cref="ProductionAttachmentVersion"/>.</summary>
internal sealed class ProductionAttachmentVersionConfiguration : IEntityTypeConfiguration<ProductionAttachmentVersion>
{
    public void Configure(EntityTypeBuilder<ProductionAttachmentVersion> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("ProductionAttachmentVersions", table => table.HasCheckConstraint(
            "CK_ProductionAttachmentVersions_Number", "[VersionNumber] > 0 AND [SizeBytes] > 0"));
        builder.Property(version => version.FileName).IsRequired().HasMaxLength(AttachmentScopePolicy.MaximumFileNameLength);
        builder.Property(version => version.ContentType).IsRequired().HasMaxLength(120);
        builder.Property(version => version.Checksum).IsRequired().HasMaxLength(64);
        builder.Property(version => version.StorageKey).IsRequired().HasMaxLength(64);
        builder.HasOne<ProductionAttachment>().WithMany().HasForeignKey(version => version.ProductionAttachmentId).IsRequired();
        builder.HasIndex(version => new { version.ProductionAttachmentId, version.VersionNumber }).IsUnique();
        builder.HasIndex(version => version.StorageKey).IsUnique();
    }
}

/// <summary>EF Core mapping for <see cref="BatchAttachmentAssignment"/>.</summary>
internal sealed class BatchAttachmentAssignmentConfiguration : IEntityTypeConfiguration<BatchAttachmentAssignment>
{
    public void Configure(EntityTypeBuilder<BatchAttachmentAssignment> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("BatchAttachmentAssignments");
        builder.HasOne<ProductionBatch>().WithMany().HasForeignKey(assignment => assignment.ProductionBatchId).IsRequired();
        builder.HasOne<ProductionAttachment>().WithMany().HasForeignKey(assignment => assignment.ProductionAttachmentId).IsRequired();
        builder.HasOne<ProductionAttachmentVersion>().WithMany().HasForeignKey(assignment => assignment.ProductionAttachmentVersionId).IsRequired();

        // A batch has one current version of each attachment; replaced rows keep the history.
        builder.HasIndex(assignment => new { assignment.ProductionBatchId, assignment.ProductionAttachmentId })
            .IsUnique()
            .HasFilter("[ReplacedAtUtc] IS NULL");
    }
}
