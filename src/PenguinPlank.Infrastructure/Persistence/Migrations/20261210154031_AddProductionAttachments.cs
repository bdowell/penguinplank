using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProductionAttachments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    VariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProductionWorkflowId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    WorkflowStageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ArchivedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ArchivedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionAttachments", x => x.Id);
                    table.CheckConstraint("CK_ProductionAttachments_Scope", "([ProductId] IS NOT NULL OR [WorkflowStageId] IS NOT NULL) AND ([VariantId] IS NULL OR ([ProductId] IS NOT NULL AND [WorkflowStageId] IS NOT NULL AND [Kind] = 0))");
                    table.ForeignKey(
                        name: "FK_ProductionAttachments_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductionAttachments_ProductionWorkflows_ProductionWorkflowId",
                        column: x => x.ProductionWorkflowId,
                        principalTable: "ProductionWorkflows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductionAttachments_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductionAttachments_WorkflowStages_WorkflowStageId",
                        column: x => x.WorkflowStageId,
                        principalTable: "WorkflowStages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductionAttachmentVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductionAttachmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionNumber = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Checksum = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    StorageKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    UploadedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionAttachmentVersions", x => x.Id);
                    table.CheckConstraint("CK_ProductionAttachmentVersions_Number", "[VersionNumber] > 0 AND [SizeBytes] > 0");
                    table.ForeignKey(
                        name: "FK_ProductionAttachmentVersions_ProductionAttachments_ProductionAttachmentId",
                        column: x => x.ProductionAttachmentId,
                        principalTable: "ProductionAttachments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BatchAttachmentAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductionBatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductionAttachmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductionAttachmentVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsExplicit = table.Column<bool>(type: "bit", nullable: false),
                    ReplacedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BatchAttachmentAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BatchAttachmentAssignments_ProductionAttachmentVersions_ProductionAttachmentVersionId",
                        column: x => x.ProductionAttachmentVersionId,
                        principalTable: "ProductionAttachmentVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BatchAttachmentAssignments_ProductionAttachments_ProductionAttachmentId",
                        column: x => x.ProductionAttachmentId,
                        principalTable: "ProductionAttachments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BatchAttachmentAssignments_ProductionBatches_ProductionBatchId",
                        column: x => x.ProductionBatchId,
                        principalTable: "ProductionBatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BatchAttachmentAssignments_ProductionAttachmentId",
                table: "BatchAttachmentAssignments",
                column: "ProductionAttachmentId");

            migrationBuilder.CreateIndex(
                name: "IX_BatchAttachmentAssignments_ProductionAttachmentVersionId",
                table: "BatchAttachmentAssignments",
                column: "ProductionAttachmentVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_BatchAttachmentAssignments_ProductionBatchId_ProductionAttachmentId",
                table: "BatchAttachmentAssignments",
                columns: new[] { "ProductionBatchId", "ProductionAttachmentId" },
                unique: true,
                filter: "[ReplacedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAttachments_ProductId_WorkflowStageId",
                table: "ProductionAttachments",
                columns: new[] { "ProductId", "WorkflowStageId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAttachments_ProductionWorkflowId_WorkflowStageId",
                table: "ProductionAttachments",
                columns: new[] { "ProductionWorkflowId", "WorkflowStageId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAttachments_VariantId",
                table: "ProductionAttachments",
                column: "VariantId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAttachments_WorkflowStageId",
                table: "ProductionAttachments",
                column: "WorkflowStageId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAttachmentVersions_ProductionAttachmentId_VersionNumber",
                table: "ProductionAttachmentVersions",
                columns: new[] { "ProductionAttachmentId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAttachmentVersions_StorageKey",
                table: "ProductionAttachmentVersions",
                column: "StorageKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BatchAttachmentAssignments");

            migrationBuilder.DropTable(
                name: "ProductionAttachmentVersions");

            migrationBuilder.DropTable(
                name: "ProductionAttachments");
        }
    }
}
