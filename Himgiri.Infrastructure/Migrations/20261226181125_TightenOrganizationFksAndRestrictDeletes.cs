using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Himgiri.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TightenOrganizationFksAndRestrictDeletes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Switch 6 historical/audit FKs from Cascade -> Restrict so hard-deletes
            // cannot silently wipe invoice lines, items, purchase orders, or audit logs.
            migrationBuilder.DropForeignKey(name: "FK_Items_ItemCategories_CategoryId", table: "Items");
            migrationBuilder.DropForeignKey(name: "FK_OrderItems_Items_ItemId", table: "OrderItems");
            migrationBuilder.DropForeignKey(name: "FK_PriceAuditLogs_Items_ItemId", table: "PriceAuditLogs");
            migrationBuilder.DropForeignKey(name: "FK_PurchaseOrderItems_Items_ItemId", table: "PurchaseOrderItems");
            migrationBuilder.DropForeignKey(name: "FK_PurchaseOrders_Suppliers_SupplierId", table: "PurchaseOrders");
            migrationBuilder.DropForeignKey(name: "FK_StockLogs_Items_ItemId", table: "StockLogs");

            migrationBuilder.AddForeignKey(
                name: "FK_Items_ItemCategories_CategoryId",
                table: "Items",
                column: "CategoryId",
                principalTable: "ItemCategories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItems_Items_ItemId",
                table: "OrderItems",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PriceAuditLogs_Items_ItemId",
                table: "PriceAuditLogs",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrderItems_Items_ItemId",
                table: "PurchaseOrderItems",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrders_Suppliers_SupplierId",
                table: "PurchaseOrders",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockLogs_Items_ItemId",
                table: "StockLogs",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Add missing OrganizationId FKs on remaining 10 tables
            migrationBuilder.AddForeignKey(
                name: "FK_ApiErrorLogs_Organizations_OrganizationId",
                table: "ApiErrorLogs",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemGrades_Organizations_OrganizationId",
                table: "ItemGrades",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItems_Organizations_OrganizationId",
                table: "OrderItems",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderStatusHistories_Organizations_OrganizationId",
                table: "OrderStatusHistories",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PriceAuditLogs_Organizations_OrganizationId",
                table: "PriceAuditLogs",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrderItems_Organizations_OrganizationId",
                table: "PurchaseOrderItems",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrders_Organizations_OrganizationId",
                table: "PurchaseOrders",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SchoolKitItems_Organizations_OrganizationId",
                table: "SchoolKitItems",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockLogs_Organizations_OrganizationId",
                table: "StockLogs",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Suppliers_Organizations_OrganizationId",
                table: "Suppliers",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_ApiErrorLogs_Organizations_OrganizationId", table: "ApiErrorLogs");
            migrationBuilder.DropForeignKey(name: "FK_ItemGrades_Organizations_OrganizationId", table: "ItemGrades");
            migrationBuilder.DropForeignKey(name: "FK_OrderItems_Organizations_OrganizationId", table: "OrderItems");
            migrationBuilder.DropForeignKey(name: "FK_OrderStatusHistories_Organizations_OrganizationId", table: "OrderStatusHistories");
            migrationBuilder.DropForeignKey(name: "FK_PriceAuditLogs_Organizations_OrganizationId", table: "PriceAuditLogs");
            migrationBuilder.DropForeignKey(name: "FK_PurchaseOrderItems_Organizations_OrganizationId", table: "PurchaseOrderItems");
            migrationBuilder.DropForeignKey(name: "FK_PurchaseOrders_Organizations_OrganizationId", table: "PurchaseOrders");
            migrationBuilder.DropForeignKey(name: "FK_SchoolKitItems_Organizations_OrganizationId", table: "SchoolKitItems");
            migrationBuilder.DropForeignKey(name: "FK_StockLogs_Organizations_OrganizationId", table: "StockLogs");
            migrationBuilder.DropForeignKey(name: "FK_Suppliers_Organizations_OrganizationId", table: "Suppliers");

            migrationBuilder.DropForeignKey(name: "FK_Items_ItemCategories_CategoryId", table: "Items");
            migrationBuilder.DropForeignKey(name: "FK_OrderItems_Items_ItemId", table: "OrderItems");
            migrationBuilder.DropForeignKey(name: "FK_PriceAuditLogs_Items_ItemId", table: "PriceAuditLogs");
            migrationBuilder.DropForeignKey(name: "FK_PurchaseOrderItems_Items_ItemId", table: "PurchaseOrderItems");
            migrationBuilder.DropForeignKey(name: "FK_PurchaseOrders_Suppliers_SupplierId", table: "PurchaseOrders");
            migrationBuilder.DropForeignKey(name: "FK_StockLogs_Items_ItemId", table: "StockLogs");

            migrationBuilder.AddForeignKey(
                name: "FK_Items_ItemCategories_CategoryId",
                table: "Items",
                column: "CategoryId",
                principalTable: "ItemCategories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItems_Items_ItemId",
                table: "OrderItems",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PriceAuditLogs_Items_ItemId",
                table: "PriceAuditLogs",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrderItems_Items_ItemId",
                table: "PurchaseOrderItems",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrders_Suppliers_SupplierId",
                table: "PurchaseOrders",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_StockLogs_Items_ItemId",
                table: "StockLogs",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
