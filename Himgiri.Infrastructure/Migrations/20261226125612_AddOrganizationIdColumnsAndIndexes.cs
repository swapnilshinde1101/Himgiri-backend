using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Himgiri.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationIdColumnsAndIndexes : Migration
    {
        private const string DefaultOrgIdSql = "00000000-0000-0000-0010-000000000001";

        private static readonly string[] StrictTenantTables =
        {
            "VendorSettings",
            "Suppliers",
            "StockLogs",
            "SchoolKits",
            "SchoolKitItems",
            "PurchaseOrders",
            "PurchaseOrderItems",
            "PriceAuditLogs",
            "OrderStatusHistories",
            "Orders",
            "OrderItems",
            "Items",
            "ItemGrades",
            "ItemCategories",
            "Grades",
            "EmailConfigurations"
        };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Drop single-tenant global indexes before replacing with tenant-scoped composites
            migrationBuilder.DropIndex(name: "IX_StockLogs_CreatedAt", table: "StockLogs");
            migrationBuilder.DropIndex(name: "IX_SchoolKits_GradeId_IsActive", table: "SchoolKits");
            migrationBuilder.DropIndex(name: "IX_Orders_CreatedAt", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_InvoiceNumber", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_Mobile", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_Mobile_Pincode", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_PaymentStatus", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_Status", table: "Orders");

            // 2. Add nullable OrganizationId columns first so existing rows are never stamped with Guid.Empty
            foreach (var table in StrictTenantTables)
            {
                migrationBuilder.AddColumn<Guid>(
                    name: "OrganizationId",
                    table: table,
                    type: "uuid",
                    nullable: true);
            }

            // Hybrid / nullable-tenant tables (stay nullable permanently)
            migrationBuilder.AddColumn<Guid>(
                name: "OrganizationId",
                table: "GstRates",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OrganizationId",
                table: "ApiErrorLogs",
                type: "uuid",
                nullable: true);

            // 3. Backfill all existing rows in strict tenant tables to Tenant #1 (Himgiri Goods)
            //    GstRates rows intentionally remain NULL (shared read-only statutory GST slabs).
            foreach (var table in StrictTenantTables)
            {
                migrationBuilder.Sql($"""
                    UPDATE "{table}"
                    SET "OrganizationId" = '{DefaultOrgIdSql}'::uuid
                    WHERE "OrganizationId" IS NULL;
                    """);
            }

            // Mark the built-in Delivery Fee category with its stable system code
            migrationBuilder.Sql("""
                UPDATE "ItemCategories"
                SET "SystemCode" = 'DELIVERY'
                WHERE "Id" = '00000000-0000-0000-0006-000000000005'::uuid
                  AND "SystemCode" IS NULL;
                """);

            // 4. Enforce NOT NULL now that every existing row is backfilled
            foreach (var table in StrictTenantTables)
            {
                migrationBuilder.AlterColumn<Guid>(
                    name: "OrganizationId",
                    table: table,
                    type: "uuid",
                    nullable: false,
                    oldClrType: typeof(Guid),
                    oldType: "uuid",
                    oldNullable: true);
            }

            // 5. Create tenant-scoped unique, filtered, and composite indexes
            migrationBuilder.CreateIndex(
                name: "IX_VendorSettings_OrganizationId",
                table: "VendorSettings",
                column: "OrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Suppliers_OrganizationId_IsDeleted",
                table: "Suppliers",
                columns: new[] { "OrganizationId", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_StockLogs_OrganizationId_CreatedAt",
                table: "StockLogs",
                columns: new[] { "OrganizationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_StockLogs_OrganizationId_ItemId",
                table: "StockLogs",
                columns: new[] { "OrganizationId", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchoolKits_GradeId",
                table: "SchoolKits",
                column: "GradeId");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolKits_OrganizationId_GradeId_IsActive",
                table: "SchoolKits",
                columns: new[] { "OrganizationId", "GradeId", "IsActive" },
                unique: true,
                filter: "\"IsActive\" = true AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_SchoolKitItems_OrganizationId_SchoolKitId",
                table: "SchoolKitItems",
                columns: new[] { "OrganizationId", "SchoolKitId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_OrganizationId_SupplierId",
                table: "PurchaseOrders",
                columns: new[] { "OrganizationId", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderItems_OrganizationId_PurchaseOrderId",
                table: "PurchaseOrderItems",
                columns: new[] { "OrganizationId", "PurchaseOrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_PriceAuditLogs_OrganizationId_ItemId",
                table: "PriceAuditLogs",
                columns: new[] { "OrganizationId", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderStatusHistories_OrganizationId_OrderId",
                table: "OrderStatusHistories",
                columns: new[] { "OrganizationId", "OrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrganizationId_CreatedAt",
                table: "Orders",
                columns: new[] { "OrganizationId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrganizationId_InvoiceNumber",
                table: "Orders",
                columns: new[] { "OrganizationId", "InvoiceNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrganizationId_JodoPaymentId",
                table: "Orders",
                columns: new[] { "OrganizationId", "JodoPaymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrganizationId_Mobile_Pincode",
                table: "Orders",
                columns: new[] { "OrganizationId", "Mobile", "Pincode" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrganizationId_PaymentStatus",
                table: "Orders",
                columns: new[] { "OrganizationId", "PaymentStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrganizationId_Status",
                table: "Orders",
                columns: new[] { "OrganizationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_OrganizationId_OrderId",
                table: "OrderItems",
                columns: new[] { "OrganizationId", "OrderId" });

            migrationBuilder.CreateIndex(
                name: "IX_Items_OrganizationId_CategoryId",
                table: "Items",
                columns: new[] { "OrganizationId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Items_OrganizationId_IsActive_IsDeleted",
                table: "Items",
                columns: new[] { "OrganizationId", "IsActive", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_ItemGrades_OrganizationId_GradeId",
                table: "ItemGrades",
                columns: new[] { "OrganizationId", "GradeId" });

            migrationBuilder.CreateIndex(
                name: "IX_ItemCategories_OrganizationId_DisplayOrder",
                table: "ItemCategories",
                columns: new[] { "OrganizationId", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_ItemCategories_OrganizationId_Name",
                table: "ItemCategories",
                columns: new[] { "OrganizationId", "Name" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_ItemCategories_OrganizationId_SystemCode",
                table: "ItemCategories",
                columns: new[] { "OrganizationId", "SystemCode" },
                unique: true,
                filter: "\"SystemCode\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_GstRates_OrganizationId_IsActive",
                table: "GstRates",
                columns: new[] { "OrganizationId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_Grades_OrganizationId_DisplayOrder",
                table: "Grades",
                columns: new[] { "OrganizationId", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Grades_OrganizationId_Name",
                table: "Grades",
                columns: new[] { "OrganizationId", "Name" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_EmailConfigurations_OrganizationId",
                table: "EmailConfigurations",
                column: "OrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiErrorLogs_OrganizationId_CreatedAt",
                table: "ApiErrorLogs",
                columns: new[] { "OrganizationId", "CreatedAt" });

            // 6. Add foreign keys to Organizations
            migrationBuilder.AddForeignKey(
                name: "FK_EmailConfigurations_Organizations_OrganizationId",
                table: "EmailConfigurations",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Grades_Organizations_OrganizationId",
                table: "Grades",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GstRates_Organizations_OrganizationId",
                table: "GstRates",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemCategories_Organizations_OrganizationId",
                table: "ItemCategories",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Items_Organizations_OrganizationId",
                table: "Items",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_Organizations_OrganizationId",
                table: "Orders",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SchoolKits_Organizations_OrganizationId",
                table: "SchoolKits",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_VendorSettings_Organizations_OrganizationId",
                table: "VendorSettings",
                column: "OrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_EmailConfigurations_Organizations_OrganizationId", table: "EmailConfigurations");
            migrationBuilder.DropForeignKey(name: "FK_Grades_Organizations_OrganizationId", table: "Grades");
            migrationBuilder.DropForeignKey(name: "FK_GstRates_Organizations_OrganizationId", table: "GstRates");
            migrationBuilder.DropForeignKey(name: "FK_ItemCategories_Organizations_OrganizationId", table: "ItemCategories");
            migrationBuilder.DropForeignKey(name: "FK_Items_Organizations_OrganizationId", table: "Items");
            migrationBuilder.DropForeignKey(name: "FK_Orders_Organizations_OrganizationId", table: "Orders");
            migrationBuilder.DropForeignKey(name: "FK_SchoolKits_Organizations_OrganizationId", table: "SchoolKits");
            migrationBuilder.DropForeignKey(name: "FK_VendorSettings_Organizations_OrganizationId", table: "VendorSettings");

            migrationBuilder.DropIndex(name: "IX_VendorSettings_OrganizationId", table: "VendorSettings");
            migrationBuilder.DropIndex(name: "IX_Suppliers_OrganizationId_IsDeleted", table: "Suppliers");
            migrationBuilder.DropIndex(name: "IX_StockLogs_OrganizationId_CreatedAt", table: "StockLogs");
            migrationBuilder.DropIndex(name: "IX_StockLogs_OrganizationId_ItemId", table: "StockLogs");
            migrationBuilder.DropIndex(name: "IX_SchoolKits_GradeId", table: "SchoolKits");
            migrationBuilder.DropIndex(name: "IX_SchoolKits_OrganizationId_GradeId_IsActive", table: "SchoolKits");
            migrationBuilder.DropIndex(name: "IX_SchoolKitItems_OrganizationId_SchoolKitId", table: "SchoolKitItems");
            migrationBuilder.DropIndex(name: "IX_PurchaseOrders_OrganizationId_SupplierId", table: "PurchaseOrders");
            migrationBuilder.DropIndex(name: "IX_PurchaseOrderItems_OrganizationId_PurchaseOrderId", table: "PurchaseOrderItems");
            migrationBuilder.DropIndex(name: "IX_PriceAuditLogs_OrganizationId_ItemId", table: "PriceAuditLogs");
            migrationBuilder.DropIndex(name: "IX_OrderStatusHistories_OrganizationId_OrderId", table: "OrderStatusHistories");
            migrationBuilder.DropIndex(name: "IX_Orders_OrganizationId_CreatedAt", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_OrganizationId_InvoiceNumber", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_OrganizationId_JodoPaymentId", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_OrganizationId_Mobile_Pincode", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_OrganizationId_PaymentStatus", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_Orders_OrganizationId_Status", table: "Orders");
            migrationBuilder.DropIndex(name: "IX_OrderItems_OrganizationId_OrderId", table: "OrderItems");
            migrationBuilder.DropIndex(name: "IX_Items_OrganizationId_CategoryId", table: "Items");
            migrationBuilder.DropIndex(name: "IX_Items_OrganizationId_IsActive_IsDeleted", table: "Items");
            migrationBuilder.DropIndex(name: "IX_ItemGrades_OrganizationId_GradeId", table: "ItemGrades");
            migrationBuilder.DropIndex(name: "IX_ItemCategories_OrganizationId_DisplayOrder", table: "ItemCategories");
            migrationBuilder.DropIndex(name: "IX_ItemCategories_OrganizationId_Name", table: "ItemCategories");
            migrationBuilder.DropIndex(name: "IX_ItemCategories_OrganizationId_SystemCode", table: "ItemCategories");
            migrationBuilder.DropIndex(name: "IX_GstRates_OrganizationId_IsActive", table: "GstRates");
            migrationBuilder.DropIndex(name: "IX_Grades_OrganizationId_DisplayOrder", table: "Grades");
            migrationBuilder.DropIndex(name: "IX_Grades_OrganizationId_Name", table: "Grades");
            migrationBuilder.DropIndex(name: "IX_EmailConfigurations_OrganizationId", table: "EmailConfigurations");
            migrationBuilder.DropIndex(name: "IX_ApiErrorLogs_OrganizationId_CreatedAt", table: "ApiErrorLogs");

            foreach (var table in StrictTenantTables)
            {
                migrationBuilder.DropColumn(name: "OrganizationId", table: table);
            }

            migrationBuilder.DropColumn(name: "OrganizationId", table: "GstRates");
            migrationBuilder.DropColumn(name: "OrganizationId", table: "ApiErrorLogs");

            // Restore original single-tenant indexes
            migrationBuilder.CreateIndex(name: "IX_StockLogs_CreatedAt", table: "StockLogs", column: "CreatedAt");
            migrationBuilder.CreateIndex(
                name: "IX_SchoolKits_GradeId_IsActive",
                table: "SchoolKits",
                columns: new[] { "GradeId", "IsActive" },
                unique: true,
                filter: "\"IsActive\" = true AND \"IsDeleted\" = false");
            migrationBuilder.CreateIndex(name: "IX_Orders_CreatedAt", table: "Orders", column: "CreatedAt");
            migrationBuilder.CreateIndex(name: "IX_Orders_InvoiceNumber", table: "Orders", column: "InvoiceNumber", unique: true);
            migrationBuilder.CreateIndex(name: "IX_Orders_Mobile", table: "Orders", column: "Mobile");
            migrationBuilder.CreateIndex(name: "IX_Orders_Mobile_Pincode", table: "Orders", columns: new[] { "Mobile", "Pincode" });
            migrationBuilder.CreateIndex(name: "IX_Orders_PaymentStatus", table: "Orders", column: "PaymentStatus");
            migrationBuilder.CreateIndex(name: "IX_Orders_Status", table: "Orders", column: "Status");
        }
    }
}
