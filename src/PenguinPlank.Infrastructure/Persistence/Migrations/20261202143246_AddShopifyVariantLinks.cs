using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShopifyVariantLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShopifyVariantLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShopifyVariantId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ShopifyInventoryItemId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopifyVariantLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShopifyVariantLinks_IntegrationConnections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "IntegrationConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShopifyVariantLinks_ProductVariants_VariantId",
                        column: x => x.VariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyVariantLinks_ConnectionId_ShopifyInventoryItemId",
                table: "ShopifyVariantLinks",
                columns: new[] { "ConnectionId", "ShopifyInventoryItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyVariantLinks_ConnectionId_ShopifyVariantId",
                table: "ShopifyVariantLinks",
                columns: new[] { "ConnectionId", "ShopifyVariantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyVariantLinks_ConnectionId_VariantId",
                table: "ShopifyVariantLinks",
                columns: new[] { "ConnectionId", "VariantId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyVariantLinks_VariantId",
                table: "ShopifyVariantLinks",
                column: "VariantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShopifyVariantLinks");
        }
    }
}
