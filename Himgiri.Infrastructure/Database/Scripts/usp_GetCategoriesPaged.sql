CREATE OR REPLACE FUNCTION usp_GetCategoriesPaged(
    p_OrganizationId UUID,
    p_SearchTerm VARCHAR,
    p_PageNumber INT,
    p_PageSize INT
)
RETURNS TABLE (
    "Id" UUID,
    "Name" VARCHAR,
    "Description" TEXT,
    "IsActive" BOOLEAN,
    "DisplayOrder" INT,
    "DefaultGstRateId" UUID,
    "HsnCode" VARCHAR,
    "GstPercent" NUMERIC,
    "CgstPercent" NUMERIC,
    "SgstPercent" NUMERIC,
    "IsTaxable" BOOLEAN,
    "CreatedAt" TIMESTAMPTZ,
    "TotalCount" INT
) AS $$
BEGIN
    IF p_OrganizationId IS NULL THEN
        RAISE EXCEPTION 'p_OrganizationId is required for usp_GetCategoriesPaged';
    END IF;

    RETURN QUERY
    WITH FilteredCats AS (
        SELECT 
            c."Id" as f_Id, 
            c."Name" as f_Name, 
            c."Description" as f_Description,
            c."IsActive" as f_IsActive,
            c."DisplayOrder" as f_DisplayOrder,
            c."DefaultGstRateId" as f_DefaultGstRateId,
            g."HsnCode" as f_HsnCode, 
            g."Rate" as f_GstPercent, 
            g."Cgst" as f_CgstPercent, 
            g."Sgst" as f_SgstPercent, 
            (g."Rate" > 0) as f_IsTaxable,
            c."CreatedAt" as f_CreatedAt,
            COUNT(*) OVER()::INT as f_TotalCount
        FROM "ItemCategories" c
        LEFT JOIN "GstRates" g ON c."DefaultGstRateId" = g."Id"
        WHERE c."OrganizationId" = p_OrganizationId
          AND c."IsDeleted" = FALSE
          AND (p_SearchTerm IS NULL OR p_SearchTerm = '' 
               OR c."Name" ILIKE '%' || p_SearchTerm || '%' 
               OR g."HsnCode" ILIKE '%' || p_SearchTerm || '%')
    )
    SELECT 
        f_Id::UUID, 
        f_Name::VARCHAR, 
        f_Description::TEXT,
        f_IsActive::BOOLEAN, 
        f_DisplayOrder::INT,
        f_DefaultGstRateId::UUID,
        f_HsnCode::VARCHAR, 
        f_GstPercent::NUMERIC, 
        f_CgstPercent::NUMERIC, 
        f_SgstPercent::NUMERIC, 
        f_IsTaxable::BOOLEAN,
        f_CreatedAt::TIMESTAMPTZ,
        f_TotalCount::INT
    FROM FilteredCats
    ORDER BY f_DisplayOrder ASC, f_Name ASC
    OFFSET (p_PageNumber - 1) * p_PageSize
    LIMIT p_PageSize;
END;
$$ LANGUAGE plpgsql;
