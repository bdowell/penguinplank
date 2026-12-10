using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PenguinPlank.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShopifyOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ShopifyOrders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShopifyOrderId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OrderedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinancialStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    FulfillmentStatus = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Tags = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SourceName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    FulfillByUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PlanningShipBy = table.Column<DateOnly>(type: "date", nullable: true),
                    Location = table.Column<int>(type: "int", nullable: false),
                    HoldReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DuplicateDecision = table.Column<int>(type: "int", nullable: false),
                    Closure = table.Column<int>(type: "int", nullable: false),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastSeenAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopifyOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShopifyOrders_IntegrationConnections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "IntegrationConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShopifyOrderSyncStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LastSuccessAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastAttemptAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    LastNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopifyOrderSyncStates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShopifyOrderSyncStates_IntegrationConnections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "IntegrationConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShopifyOrderLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShopifyOrderRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShopifyLineItemId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    VariantTitle = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Sku = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ShopifyVariantId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LinkedVariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ManualVariantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CurrentQuantity = table.Column<int>(type: "int", nullable: false),
                    RemainingAtWorkshop = table.Column<int>(type: "int", nullable: false),
                    RemainingElsewhere = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShopifyOrderLines", x => x.Id);
                    table.CheckConstraint("CK_ShopifyOrderLines_Quantities", "[CurrentQuantity] >= 0 AND [RemainingAtWorkshop] >= 0 AND [RemainingElsewhere] >= 0");
                    table.ForeignKey(
                        name: "FK_ShopifyOrderLines_ProductVariants_LinkedVariantId",
                        column: x => x.LinkedVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShopifyOrderLines_ProductVariants_ManualVariantId",
                        column: x => x.ManualVariantId,
                        principalTable: "ProductVariants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ShopifyOrderLines_ShopifyOrders_ShopifyOrderRecordId",
                        column: x => x.ShopifyOrderRecordId,
                        principalTable: "ShopifyOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyOrderLines_LinkedVariantId",
                table: "ShopifyOrderLines",
                column: "LinkedVariantId");

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyOrderLines_ManualVariantId",
                table: "ShopifyOrderLines",
                column: "ManualVariantId");

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyOrderLines_ShopifyOrderRecordId_ShopifyLineItemId",
                table: "ShopifyOrderLines",
                columns: new[] { "ShopifyOrderRecordId", "ShopifyLineItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyOrders_ConnectionId_Closure",
                table: "ShopifyOrders",
                columns: new[] { "ConnectionId", "Closure" });

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyOrders_ConnectionId_ShopifyOrderId",
                table: "ShopifyOrders",
                columns: new[] { "ConnectionId", "ShopifyOrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShopifyOrderSyncStates_ConnectionId",
                table: "ShopifyOrderSyncStates",
                column: "ConnectionId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShopifyOrderLines");

            migrationBuilder.DropTable(
                name: "ShopifyOrderSyncStates");

            migrationBuilder.DropTable(
                name: "ShopifyOrders");
        }
    }
}
