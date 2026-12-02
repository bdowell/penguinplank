using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEventReconciliationLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EventReconciliationLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventReconciliationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OpeningQuantity = table.Column<int>(type: "int", nullable: false),
                    ReceiptsQuantity = table.Column<int>(type: "int", nullable: false),
                    TransfersInQuantity = table.Column<int>(type: "int", nullable: false),
                    RestockedReturnsQuantity = table.Column<int>(type: "int", nullable: false),
                    SalesQuantity = table.Column<int>(type: "int", nullable: false),
                    TransfersOutQuantity = table.Column<int>(type: "int", nullable: false),
                    DonationsQuantity = table.Column<int>(type: "int", nullable: false),
                    DamageQuantity = table.Column<int>(type: "int", nullable: false),
                    CorrectionsQuantity = table.Column<int>(type: "int", nullable: false),
                    ExpectedEndingQuantity = table.Column<int>(type: "int", nullable: false),
                    CountedQuantity = table.Column<int>(type: "int", nullable: true),
                    Variance = table.Column<int>(type: "int", nullable: true),
                    VarianceResolutionReason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    VarianceResolvedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventReconciliationLines", x => x.Id);
                    table.CheckConstraint("CK_EventReconciliationLines_CountedQuantity", "[CountedQuantity] IS NULL OR [CountedQuantity] >= 0");
                    table.CheckConstraint("CK_EventReconciliationLines_ResolutionPair", "([VarianceResolutionReason] IS NULL AND [VarianceResolvedBy] IS NULL) OR ([VarianceResolutionReason] IS NOT NULL AND [VarianceResolvedBy] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_EventReconciliationLines_EventReconciliations_EventReconciliationId",
                        column: x => x.EventReconciliationId,
                        principalTable: "EventReconciliations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EventReconciliationLines_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EventReconciliationLines_VariantId",
                table: "EventReconciliationLines",
                column: "VariantId");

            migrationBuilder.CreateIndex(
                name: "UX_EventReconciliationLines_Reconciliation_Variant",
                table: "EventReconciliationLines",
                columns: new[] { "EventReconciliationId", "VariantId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EventReconciliationLines");
        }
    }
}
