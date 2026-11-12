/* Migration 183: restore supports_approve on RECRUITMENT_VACANCIES for headcount limit override.
   Migration 165 disabled supports_approve on recruitment modules.
   Migration 169 restored it on requisitions, interviews, and offers, but omitted vacancies.
   Headcount limit override requires an approver with 'approve' right on recruitment-vacancies.
   Safe to re-run. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55460, 'Expected HRMS or HRMS_Tests database.', 1;

BEGIN TRANSACTION;

UPDATE dbo.modules
SET supports_approve = 1, updated_at = SYSUTCDATETIME()
WHERE module_code = 'RECRUITMENT_VACANCIES'
  AND supports_approve = 0;

-- Ensure Super Admin and System Developer have can_approve = 1 on recruitment-vacancies
DECLARE @m_vacancies bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_VACANCIES' AND deleted_at IS NULL);

UPDATE dbo.role_module_permissions
SET can_approve = 1
WHERE module_id = @m_vacancies
  AND role_id IN (SELECT id FROM dbo.roles WHERE role_code IN ('SUPER_ADMIN', 'SYSTEM_DEVELOPER') AND deleted_at IS NULL)
  AND can_approve = 0;

COMMIT TRANSACTION;
PRINT 'Migration 183 applied: RECRUITMENT_VACANCIES supports_approve restored.';
