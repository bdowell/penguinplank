using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProductionBatchLineSublotAndCompletionToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ParentBatchLineId",
                table: "ProductionBatchLines",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WaitUntilUtc",
                table: "ProductionBatchLines",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "IdempotencyCompletionToken",
                table: "ProductionBatches",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionBatchLines_CurrentStageId_ProductionBatchId",
                table: "ProductionBatchLines",
                columns: new[] { "CurrentStageId", "ProductionBatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionBatchLines_ParentBatchLineId",
                table: "ProductionBatchLines",
                column: "ParentBatchLineId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionBatchLines_ProductionBatchLines_ParentBatchLineId",
                table: "ProductionBatchLines",
                column: "ParentBatchLineId",
                principalTable: "ProductionBatchLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProductionBatchLines_ProductionBatchLines_ParentBatchLineId",
                table: "ProductionBatchLines");

            migrationBuilder.DropIndex(
                name: "IX_ProductionBatchLines_CurrentStageId_ProductionBatchId",
                table: "ProductionBatchLines");

            migrationBuilder.DropIndex(
                name: "IX_ProductionBatchLines_ParentBatchLineId",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "ParentBatchLineId",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "WaitUntilUtc",
                table: "ProductionBatchLines");

            migrationBuilder.DropColumn(
                name: "IdempotencyCompletionToken",
                table: "ProductionBatches");
        }
    }
}
