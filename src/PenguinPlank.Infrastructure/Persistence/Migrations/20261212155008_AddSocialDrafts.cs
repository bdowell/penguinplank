using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSocialDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SocialDrafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Template = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    SourceLabel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TargetDate = table.Column<DateOnly>(type: "date", nullable: true),
                    FacebookCaption = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    InstagramCaption = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FacebookStatus = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    InstagramStatus = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    FacebookPostUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    InstagramPostUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    FacebookStatusChangedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    InstagramStatusChangedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FactsSnapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SocialDrafts", x => x.Id);
                    table.CheckConstraint("CK_SocialDrafts_FacebookStatus", "[FacebookStatus] IN ('Draft', 'Scheduled', 'Published')");
                    table.CheckConstraint("CK_SocialDrafts_InstagramStatus", "[InstagramStatus] IN ('Draft', 'Scheduled', 'Published')");
                    table.CheckConstraint("CK_SocialDrafts_SourceType", "[SourceType] IN ('Event', 'Product', 'Variant', 'Batch')");
                    table.CheckConstraint("CK_SocialDrafts_Template", "[Template] IN ('MarketAnnouncement', 'ProductRestock', 'BehindTheScenes')");
                });

            migrationBuilder.CreateTable(
                name: "SocialDraftPhotos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SocialDraftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    MediaAssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StorageKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    MimeType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Checksum = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SocialDraftPhotos", x => x.Id);
                    table.CheckConstraint("CK_SocialDraftPhotos_ExactlyOneSource", "([MediaAssetId] IS NOT NULL AND [StorageKey] IS NULL) OR ([MediaAssetId] IS NULL AND [StorageKey] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_SocialDraftPhotos_MediaAssets_MediaAssetId",
                        column: x => x.MediaAssetId,
                        principalTable: "MediaAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SocialDraftPhotos_SocialDrafts_SocialDraftId",
                        column: x => x.SocialDraftId,
                        principalTable: "SocialDrafts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SocialDraftPhotos_MediaAssetId",
                table: "SocialDraftPhotos",
                column: "MediaAssetId");

            migrationBuilder.CreateIndex(
                name: "IX_SocialDraftPhotos_SocialDraftId_SortOrder",
                table: "SocialDraftPhotos",
                columns: new[] { "SocialDraftId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_SocialDrafts_SourceType_SourceId",
                table: "SocialDrafts",
                columns: new[] { "SourceType", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_SocialDrafts_TargetDate_UpdatedAtUtc",
                table: "SocialDrafts",
                columns: new[] { "TargetDate", "UpdatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SocialDraftPhotos");

            migrationBuilder.DropTable(
                name: "SocialDrafts");
        }
    }
}
