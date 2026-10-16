/*
    HQ HRMS - Verify Recruitment Form Fields Configuration Navigation and Module
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

DECLARE @module_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_FORM_FIELDS'
      AND route_slug = 'form-fields-setup'
      AND deleted_at IS NULL
);

IF @module_id IS NULL
    THROW 55293, 'RECRUITMENT_FORM_FIELDS module record is missing.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions
    WHERE module_id = @module_id
      AND can_view = 1
)
    THROW 55294, 'RECRUITMENT_FORM_FIELDS has no permissions configured.', 1;

PRINT 'Recruitment Form Fields navigation verification succeeded.';
