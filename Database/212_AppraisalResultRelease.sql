SET XACT_ABORT ON;
SET NOCOUNT ON;

-- The KPI workflow is installed separately on some databases.
IF OBJECT_ID('dbo.appraisal_review_versions', 'U') IS NULL RETURN;

BEGIN TRANSACTION;
IF COL_LENGTH('dbo.appraisal_review_versions', 'requires_release') IS NULL
    ALTER TABLE dbo.appraisal_review_versions ADD requires_release bit NOT NULL
        CONSTRAINT DF_appraisal_review_versions_requires_release DEFAULT (0) WITH VALUES;

IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE object_id = OBJECT_ID('dbo.CK_appraisal_review_versions_json')
             AND definition NOT LIKE '%''RELEASE''%')
    ALTER TABLE dbo.appraisal_review_versions DROP CONSTRAINT CK_appraisal_review_versions_json;

IF OBJECT_ID('dbo.CK_appraisal_review_versions_json', 'C') IS NULL
    ALTER TABLE dbo.appraisal_review_versions WITH CHECK ADD CONSTRAINT CK_appraisal_review_versions_json
        CHECK (ISJSON(payload_json) = 1 AND revision > 0 AND kind IN (N'SELF', N'MANAGER', N'FINAL', N'RELEASE', N'ACKNOWLEDGEMENT'));

INSERT dbo.reference_values (reference_type_id, value_code, value_name, sort_order, is_system, is_active, created_at)
SELECT t.id, N'RELEASED', N'Released', 210, 1, 1, SYSDATETIMEOFFSET()
FROM dbo.reference_types t
WHERE t.type_code = N'APPRAISAL_STATUS'
  AND NOT EXISTS (SELECT 1 FROM dbo.reference_values v
                  WHERE v.reference_type_id = t.id AND v.company_id IS NULL AND v.value_code = N'RELEASED');
-- Preserve the existing module ID, route and grants while moving the register beside 360°.
UPDATE review
SET module_name = N'Individual Appraisals',
    parent_module_id = COALESCE(section.id, review.parent_module_id),
    sort_order = CASE WHEN section.id IS NULL THEN review.sort_order ELSE 5 END
FROM dbo.modules review
LEFT JOIN dbo.modules section
    ON section.module_code = N'APPRAISAL_PEER_REVIEWS' AND section.is_active = 1 AND section.deleted_at IS NULL
WHERE review.module_code = N'STAFF_SCORECARD' AND review.route_slug = N'staff-scorecard' AND review.deleted_at IS NULL;

COMMIT;
