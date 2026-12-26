-- Rollback script for enable_postgres_rls.sql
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
        EXECUTE format('DROP POLICY IF EXISTS tenant_isolation_%I ON %I;', lower(tbl), tbl);
        EXECUTE format('ALTER TABLE %I NO FORCE ROW LEVEL SECURITY;', tbl);
        EXECUTE format('ALTER TABLE %I DISABLE ROW LEVEL SECURITY;', tbl);
    END LOOP;
END $$;

DROP POLICY IF EXISTS tenant_isolation_gstrates_select ON "GstRates";
DROP POLICY IF EXISTS tenant_isolation_gstrates_write ON "GstRates";
ALTER TABLE "GstRates" NO FORCE ROW LEVEL SECURITY;
ALTER TABLE "GstRates" DISABLE ROW LEVEL SECURITY;
