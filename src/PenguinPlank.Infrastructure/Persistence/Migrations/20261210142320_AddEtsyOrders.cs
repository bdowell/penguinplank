using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEtsyOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FaireOrders_OrderNumber",
                table: "FaireOrders");

            migrationBuilder.AddColumn<int>(
                name: "Source",
                table: "FaireOrders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "EtsyListingMatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingKey = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    VariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EtsyListingMatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EtsyListingMatches_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FaireOrders_Source_OrderNumber",
                table: "FaireOrders",
                columns: new[] { "Source", "OrderNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EtsyListingMatches_ListingKey",
                table: "EtsyListingMatches",
                column: "ListingKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EtsyListingMatches_VariantId",
                table: "EtsyListingMatches",
                column: "VariantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EtsyListingMatches");

            migrationBuilder.DropIndex(
                name: "IX_FaireOrders_Source_OrderNumber",
                table: "FaireOrders");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "FaireOrders");

            migrationBuilder.CreateIndex(
                name: "IX_FaireOrders_OrderNumber",
                table: "FaireOrders",
                column: "OrderNumber",
                unique: true);
        }
    }
}
