using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Application.Marketing.Publishing;
using PenguinPlank.Domain.Marketing.Publishing;
namespace PenguinPlank.Infrastructure.Marketing.Publishing;
/// <summary>
/// EF Core mapping for <see cref="StoredMetaConnection"/> (migration <c>AddSocialPublishing</c>). The ciphertext columns are
/// the only columns that may hold token material, and only as Data Protection output. The table has no trigger.
/// </summary>
internal sealed class MetaConnectionConfiguration : IEntityTypeConfiguration<StoredMetaConnection>
{
    public void Configure(EntityTypeBuilder<StoredMetaConnection> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("MetaConnections", table =>
        {
            table.HasCheckConstraint("CK_MetaConnections_Route", PublishingSchema.EnumCheck<MetaRoute>("Route"));
            table.HasCheckConstraint("CK_MetaConnections_FacebookState", PublishingSchema.EnumCheck<ConnectionState>("FacebookState"));
            table.HasCheckConstraint("CK_MetaConnections_InstagramState", PublishingSchema.EnumCheck<ConnectionState>("InstagramState"));
            table.HasCheckConstraint("CK_MetaConnections_InstagramAccountType", PublishingSchema.EnumCheck<MetaInstagramAccountType>("InstagramAccountType"));
            table.HasCheckConstraint("CK_MetaConnections_VisibilityStatus", PublishingSchema.EnumCheck<MetaVisibilityStatus>("VisibilityStatus"));
            table.HasCheckConstraint(
                "CK_MetaConnections_GrantedScopes",
                $"[GrantedScopes] COLLATE {PublishingSchema.OrdinalCollation} NOT LIKE '%[^A-Za-z0-9_,]%'");
            table.HasCheckConstraint("CK_MetaConnections_TokenLastFour", "[TokenLastFour] IS NULL OR LEN([TokenLastFour]) = 4");
            table.HasCheckConstraint(
                "CK_MetaConnections_CiphertextOnlyWhenCurrent",
                "[IsCurrent] = 1 OR ([UserTokenCiphertext] IS NULL AND [PageTokenCiphertext] IS NULL)");
            table.HasCheckConstraint(
                "CK_MetaConnections_CiphertextNotEmpty",
                "([UserTokenCiphertext] IS NULL OR DATALENGTH([UserTokenCiphertext]) > 0) AND ([PageTokenCiphertext] IS NULL OR DATALENGTH([PageTokenCiphertext]) > 0)");
            table.HasCheckConstraint(
                "CK_MetaConnections_NotConnectedHasNoCiphertext",
                "[FacebookState] <> 'NotConnected' OR [InstagramState] <> 'NotConnected' OR ([UserTokenCiphertext] IS NULL AND [PageTokenCiphertext] IS NULL)");
        });
        builder.Property(connection => connection.Route).HasConversion<string>().HasMaxLength(24).UseOrdinalCollation().IsRequired();
        builder.Property(connection => connection.IsCurrent).HasDefaultValue(false).ValueGeneratedNever();
        builder.Property(connection => connection.FacebookState).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired();
        builder.Property(connection => connection.InstagramState).HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired();
        builder.Property(connection => connection.GrantedScopes).HasColumnType("nvarchar(2000)").UseOrdinalCollation().IsRequired();
        builder.Property(connection => connection.TokenType).HasColumnType("nvarchar(32)");
        builder.Property(connection => connection.IssuedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(connection => connection.ExpiresAtUtc).HasColumnType("datetimeoffset");
        builder.Property(connection => connection.DataAccessExpiresAtUtc).HasColumnType("datetimeoffset");
        builder.Property(connection => connection.TokenInvalidatedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(connection => connection.TokenLastFour).HasColumnType("nchar(4)");
        builder.Property(connection => connection.UserTokenCiphertext).HasColumnType("varbinary(max)");
        builder.Property(connection => connection.PageTokenCiphertext).HasColumnType("varbinary(max)");
        builder.Property(connection => connection.PageId).HasColumnType("nvarchar(64)").UseOrdinalCollation();
        builder.Property(connection => connection.InstagramAccountId).HasColumnType("nvarchar(64)").UseOrdinalCollation();
        builder.Property(connection => connection.InstagramAccountType)
            .HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired()
            .HasDefaultValue(MetaInstagramAccountType.Unknown).ValueGeneratedNever();
        builder.Property(connection => connection.VisibilityStatus)
            .HasConversion<string>().HasMaxLength(16).UseOrdinalCollation().IsRequired()
            .HasDefaultValue(MetaVisibilityStatus.Unknown).ValueGeneratedNever();
        builder.Property(connection => connection.InstagramAccountTypeConfirmedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(connection => connection.PagePublishingAuthorizationConfirmedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(connection => connection.PageTwoFactorConfirmedAtUtc).HasColumnType("datetimeoffset");
        builder.Property(connection => connection.ConnectStateHash).HasColumnType("binary(32)");
        builder.Property(connection => connection.ConnectStateExpiresAtUtc).HasColumnType("datetimeoffset");
        builder.HasIndex(connection => connection.IsCurrent).IsUnique().HasDatabaseName("UX_MetaConnections_Current").HasFilter("[IsCurrent] = 1");
    }
}
