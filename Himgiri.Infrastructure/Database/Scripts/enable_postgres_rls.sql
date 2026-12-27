-- ============================================================================
-- Migration M5 (Manual Cutover Script): Enable PostgreSQL Row-Level Security
-- ============================================================================
-- IMPORTANT: DO NOT RUN against Supabase/PgBouncer transaction pooling (port 6543)
-- unless EVERY database read is wrapped in an explicit transaction, because
-- TenantConnectionInterceptor uses set_config(..., true) on TransactionStarted.
-- Use session pooling (port 5432) or transaction-scoped reads first!
--
-- Also ensure the application connects as a NON-SUPERUSER role without BYPASSRLS,
-- otherwise PostgreSQL will bypass these policies.
-- ============================================================================

DO $$
DECLARE
    tbl TEXT;
    strict_tables TEXT[] := ARRAY[
        'Orders',
        'OrderItems',
        'OrderStatusHistories',
        'Items',
        'ItemGrades',
        'Grades',
        'ItemCategories',
        'SchoolKits',
        'SchoolKitItems',
        'StockLogs',
        'PriceAuditLogs',
        'Suppliers',
        'PurchaseOrders',
        'PurchaseOrderItems',
        'VendorSettings',
        'EmailConfigurations',
        'OrganizationBrandings',
        'OrganizationPaymentConfigs',
        'OrganizationWhatsAppConfigs'
    ];
BEGIN
    FOREACH tbl IN ARRAY strict_tables LOOP
        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY;', tbl);
        EXECUTE format('ALTER TABLE %I FORCE ROW LEVEL SECURITY;', tbl);
        EXECUTE format('DROP POLICY IF EXISTS tenant_isolation_%I ON %I;', lower(tbl), tbl);
        EXECUTE format(
            'CREATE POLICY tenant_isolation_%I ON %I
                USING (
                    current_setting(''app.platform_bypass'', true) = ''true''
                    OR "OrganizationId" = NULLIF(current_setting(''app.current_org_id'', true), '''')::uuid
                )
                WITH CHECK (
                    current_setting(''app.platform_bypass'', true) = ''true''
                    OR "OrganizationId" = NULLIF(current_setting(''app.current_org_id'', true), '''')::uuid
                );',
            lower(tbl), tbl
        );
    END LOOP;
END $$;

-- Hybrid table: GstRates (OrganizationId IS NULL = shared read-only statutory slabs)
ALTER TABLE "GstRates" ENABLE ROW LEVEL SECURITY;
ALTER TABLE "GstRates" FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation_gstrates_select ON "GstRates";
DROP POLICY IF EXISTS tenant_isolation_gstrates_write ON "GstRates";

CREATE POLICY tenant_isolation_gstrates_select ON "GstRates"
    FOR SELECT
    USING (
        current_setting('app.platform_bypass', true) = 'true'
        OR "OrganizationId" IS NULL
        OR "OrganizationId" = NULLIF(current_setting('app.current_org_id', true), '')::uuid
    );

CREATE POLICY tenant_isolation_gstrates_write ON "GstRates"
    FOR ALL
    USING (
        current_setting('app.platform_bypass', true) = 'true'
        OR "OrganizationId" = NULLIF(current_setting('app.current_org_id', true), '')::uuid
    )
    WITH CHECK (
        current_setting('app.platform_bypass', true) = 'true'
        OR "OrganizationId" = NULLIF(current_setting('app.current_org_id', true), '')::uuid
    );
