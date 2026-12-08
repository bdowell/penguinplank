using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBatchSourceOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceOrderChannel",
                table: "ProductionBatches",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceOrderId",
                table: "ProductionBatches",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceOrderNumber",
                table: "ProductionBatches",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionBatches_SourceOrderId",
                table: "ProductionBatches",
                column: "SourceOrderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProductionBatches_SourceOrderId",
                table: "ProductionBatches");

            migrationBuilder.DropColumn(
                name: "SourceOrderChannel",
                table: "ProductionBatches");

            migrationBuilder.DropColumn(
                name: "SourceOrderId",
                table: "ProductionBatches");

            migrationBuilder.DropColumn(
                name: "SourceOrderNumber",
                table: "ProductionBatches");
        }
    }
}
