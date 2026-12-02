using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStageHistoryTransitionDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StageHistories_ProductionBatchLineId",
                table: "StageHistories");

            migrationBuilder.AddColumn<Guid>(
                name: "ActorUserId",
                table: "StageHistories",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "EntryType",
                table: "StageHistories",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Transition");

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "StageHistories",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PriorStageId",
                table: "StageHistories",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "StageHistories",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StageHistories_ProductionBatchLineId_EnteredAtUtc",
                table: "StageHistories",
                columns: new[] { "ProductionBatchLineId", "EnteredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StageHistories_ProductionBatchLineId_EnteredAtUtc",
                table: "StageHistories");

            migrationBuilder.DropColumn(
                name: "ActorUserId",
                table: "StageHistories");

            migrationBuilder.DropColumn(
                name: "EntryType",
                table: "StageHistories");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "StageHistories");

            migrationBuilder.DropColumn(
                name: "PriorStageId",
                table: "StageHistories");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "StageHistories");

            migrationBuilder.CreateIndex(
                name: "IX_StageHistories_ProductionBatchLineId",
                table: "StageHistories",
                column: "ProductionBatchLineId");
        }
    }
}
