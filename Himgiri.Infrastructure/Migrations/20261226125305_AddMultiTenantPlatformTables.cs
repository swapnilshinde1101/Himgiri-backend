using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Himgiri.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMultiTenantPlatformTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RefreshTokens_UserId",
                table: "RefreshTokens");

            migrationBuilder.AddColumn<Guid>(
                name: "ActiveOrganizationId",
                table: "RefreshTokens",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SystemCode",
                table: "ItemCategories",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPlatformSuperAdmin",
                table: "AdminUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PermissionVersion",
                table: "AdminUsers",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "Organizations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Slug = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    CustomDomain = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    IsCustomDomainVerified = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    PlanTier = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "Standard"),
                    TrialEndsAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MaxOrdersPerMonth = table.Column<int>(type: "integer", nullable: true),
                    MaxStaffUsers = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Organizations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationBrandings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    StorefrontTitle = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    LogoUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    FaviconUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PrimaryColor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SecondaryColor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AccentColor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SupportEmail = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    SupportPhone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    FooterText = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    InvoiceFooterNote = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationBrandings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationBrandings_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationPaymentConfigs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PaymentMode = table.Column<int>(type: "integer", nullable: false),
                    Provider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "Jodo"),
                    BaseUrl = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ApiKeyEncrypted = table.Column<string>(type: "text", nullable: true),
                    WebhookSecretEncrypted = table.Column<string>(type: "text", nullable: true),
                    SubMerchantId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    IsLiveMode = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationPaymentConfigs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationPaymentConfigs_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrganizationWhatsAppConfigs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false, defaultValue: "Simulated"),
                    ApiUrl = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ApiKeyEncrypted = table.Column<string>(type: "text", nullable: true),
                    PhoneNumberId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SenderName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrganizationWhatsAppConfigs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrganizationWhatsAppConfigs_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserOrganizationRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    CustomPermissions = table.Column<string>(type: "text", nullable: true),
                    IsPrimaryAdmin = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DeletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ModifiedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DeletedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserOrganizationRoles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserOrganizationRoles_AdminUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AdminUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserOrganizationRoles_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "AdminUsers",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0001-000000000001"),
                column: "IsPlatformSuperAdmin",
                value: true);

            migrationBuilder.InsertData(
                table: "Organizations",
                columns: new[] { "Id", "CreatedAt", "CreatedBy", "CustomDomain", "DeletedAt", "DeletedBy", "IsActive", "IsCustomDomainVerified", "IsDeleted", "MaxOrdersPerMonth", "MaxStaffUsers", "ModifiedBy", "Name", "PlanTier", "Slug", "Status", "TrialEndsAt", "UpdatedAt" },
                values: new object[] { new Guid("00000000-0000-0000-0010-000000000001"), new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, null, true, false, false, null, null, null, "Himgiri Goods Pvt. Ltd", "Enterprise", "himgiri", 1, null, null });

            migrationBuilder.InsertData(
                table: "OrganizationBrandings",
                columns: new[] { "Id", "AccentColor", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "FaviconUrl", "FooterText", "InvoiceFooterNote", "IsActive", "IsDeleted", "LogoUrl", "ModifiedBy", "OrganizationId", "PrimaryColor", "SecondaryColor", "StorefrontTitle", "SupportEmail", "SupportPhone", "UpdatedAt" },
                values: new object[] { new Guid("00000000-0000-0000-0011-000000000001"), "#10B981", new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, null, "Himgiri Goods & Uniforms", "Thank you for your business!", true, false, null, null, new Guid("00000000-0000-0000-0010-000000000001"), "#0F172A", "#4F46E5", "Himgiri Goods & Uniforms", "support@himgirigoods.com", null, null });

            migrationBuilder.InsertData(
                table: "OrganizationPaymentConfigs",
                columns: new[] { "Id", "ApiKeyEncrypted", "BaseUrl", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "IsActive", "IsDeleted", "IsEnabled", "IsLiveMode", "ModifiedBy", "OrganizationId", "PaymentMode", "Provider", "SubMerchantId", "UpdatedAt", "WebhookSecretEncrypted" },
                values: new object[] { new Guid("00000000-0000-0000-0013-000000000001"), null, null, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, true, false, true, false, null, new Guid("00000000-0000-0000-0010-000000000001"), 0, "Jodo", null, null, null });

            migrationBuilder.InsertData(
                table: "OrganizationWhatsAppConfigs",
                columns: new[] { "Id", "ApiKeyEncrypted", "ApiUrl", "CreatedAt", "CreatedBy", "DeletedAt", "DeletedBy", "IsActive", "IsDeleted", "IsEnabled", "ModifiedBy", "OrganizationId", "PhoneNumberId", "Provider", "SenderName", "UpdatedAt" },
                values: new object[] { new Guid("00000000-0000-0000-0014-000000000001"), null, null, new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, true, false, false, null, new Guid("00000000-0000-0000-0010-000000000001"), null, "Simulated", null, null });

            migrationBuilder.InsertData(
                table: "UserOrganizationRoles",
                columns: new[] { "Id", "CreatedAt", "CreatedBy", "CustomPermissions", "DeletedAt", "DeletedBy", "IsActive", "IsDeleted", "IsPrimaryAdmin", "ModifiedBy", "OrganizationId", "Role", "UpdatedAt", "UserId" },
                values: new object[,]
                {
                    { new Guid("00000000-0000-0000-0012-000000000001"), new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, null, true, false, true, null, new Guid("00000000-0000-0000-0010-000000000001"), 0, null, new Guid("00000000-0000-0000-0001-000000000001") },
                    { new Guid("00000000-0000-0000-0012-000000000002"), new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, null, true, false, false, null, new Guid("00000000-0000-0000-0010-000000000001"), 0, null, new Guid("00000000-0000-0000-0001-000000000002") },
                    { new Guid("00000000-0000-0000-0012-000000000003"), new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, null, true, false, false, null, new Guid("00000000-0000-0000-0010-000000000001"), 1, null, new Guid("00000000-0000-0000-0001-000000000003") },
                    { new Guid("00000000-0000-0000-0012-000000000004"), new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, null, true, false, false, null, new Guid("00000000-0000-0000-0010-000000000001"), 2, null, new Guid("00000000-0000-0000-0001-000000000004") },
                    { new Guid("00000000-0000-0000-0012-000000000005"), new DateTime(2026, 1, 1, 0, 0, 0, 0, DateTimeKind.Utc), null, null, null, null, true, false, false, null, new Guid("00000000-0000-0000-0010-000000000001"), 2, null, new Guid("00000000-0000-0000-0001-000000000005") }
                });

            // Backfill memberships for any additional non-seeded AdminUsers created in production
            // (preserving their current Role, CustomPermissions, IsActive, and IsDeleted flags).
            migrationBuilder.Sql("""
                INSERT INTO "UserOrganizationRoles"
                    ("Id", "UserId", "OrganizationId", "Role", "CustomPermissions", "IsPrimaryAdmin", "IsActive", "IsDeleted", "CreatedAt")
                SELECT
                    gen_random_uuid(),
                    u."Id",
                    '00000000-0000-0000-0010-000000000001'::uuid,
                    u."Role",
                    u."CustomPermissions",
                    false,
                    u."IsActive",
                    u."IsDeleted",
                    NOW() AT TIME ZONE 'UTC'
                FROM "AdminUsers" u
                WHERE NOT EXISTS (
                    SELECT 1 FROM "UserOrganizationRoles" r
                    WHERE r."UserId" = u."Id"
                      AND r."OrganizationId" = '00000000-0000-0000-0010-000000000001'::uuid
                      AND r."IsDeleted" = false
                );
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_ActiveOrganizationId",
                table: "RefreshTokens",
                column: "ActiveOrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_UserId_ActiveOrganizationId",
                table: "RefreshTokens",
                columns: new[] { "UserId", "ActiveOrganizationId" });

            migrationBuilder.CreateIndex(
                name: "IX_AdminUsers_IsPlatformSuperAdmin",
                table: "AdminUsers",
                column: "IsPlatformSuperAdmin");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationBrandings_OrganizationId",
                table: "OrganizationBrandings",
                column: "OrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationPaymentConfigs_OrganizationId",
                table: "OrganizationPaymentConfigs",
                column: "OrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_CustomDomain",
                table: "Organizations",
                column: "CustomDomain",
                unique: true,
                filter: "\"CustomDomain\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_Slug",
                table: "Organizations",
                column: "Slug",
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_OrganizationWhatsAppConfigs_OrganizationId",
                table: "OrganizationWhatsAppConfigs",
                column: "OrganizationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserOrganizationRoles_OrganizationId",
                table: "UserOrganizationRoles",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_UserOrganizationRoles_UserId_OrganizationId",
                table: "UserOrganizationRoles",
                columns: new[] { "UserId", "OrganizationId" },
                unique: true,
                filter: "\"IsDeleted\" = false");

            migrationBuilder.AddForeignKey(
                name: "FK_RefreshTokens_Organizations_ActiveOrganizationId",
                table: "RefreshTokens",
                column: "ActiveOrganizationId",
                principalTable: "Organizations",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RefreshTokens_Organizations_ActiveOrganizationId",
                table: "RefreshTokens");

            migrationBuilder.DropTable(
                name: "OrganizationBrandings");

            migrationBuilder.DropTable(
                name: "OrganizationPaymentConfigs");

            migrationBuilder.DropTable(
                name: "OrganizationWhatsAppConfigs");

            migrationBuilder.DropTable(
                name: "UserOrganizationRoles");

            migrationBuilder.DropTable(
                name: "Organizations");

            migrationBuilder.DropIndex(
                name: "IX_RefreshTokens_ActiveOrganizationId",
                table: "RefreshTokens");

            migrationBuilder.DropIndex(
                name: "IX_RefreshTokens_UserId_ActiveOrganizationId",
                table: "RefreshTokens");

            migrationBuilder.DropIndex(
                name: "IX_AdminUsers_IsPlatformSuperAdmin",
                table: "AdminUsers");

            migrationBuilder.DropColumn(
                name: "ActiveOrganizationId",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "SystemCode",
                table: "ItemCategories");

            migrationBuilder.DropColumn(
                name: "IsPlatformSuperAdmin",
                table: "AdminUsers");

            migrationBuilder.DropColumn(
                name: "PermissionVersion",
                table: "AdminUsers");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_UserId",
                table: "RefreshTokens",
                column: "UserId");
        }
    }
}
