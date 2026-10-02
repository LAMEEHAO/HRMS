/*
    HQ HRMS - make Employee List details able to show its sensitive cards.

    Employee List (EMPLOYEE_LIST) was seeded with is_sensitive = 0. The application
    ANDs every View sensitive grant with modules.is_sensitive, so nobody (not even a
    system account) could see identity, bank, statutory, dependant IC, salary,
    education or previous-employment details in Employee List > View details.

    Safe and repeatable:
      1. modules.is_sensitive = 1 for EMPLOYEE_LIST, only when it is currently 0.
         005_ModuleSetup.sql seeds the same value, so a rerun of 005 keeps it.
      2. ONE TIME ONLY (gated by hrms_setup_versions key EMPLOYEE_LIST_SENSITIVE_V1):
         can_view_sensitive = 1 on the existing EMPLOYEE_LIST permission rows of the
         HR_MANAGER group that already have can_view = 1, in every company and in the
         global template (company_id IS NULL). After the first run an administrator
         who removes the right in Access Right Setup keeps that decision.
         The key is recorded only when the grant could actually apply: the
         EMPLOYEE_LIST module exists (not soft-deleted) and is sensitive, and the
         HR_MANAGER group exists (not soft-deleted). Otherwise nothing is recorded and
         a later run still performs the one-time grant.
      - never touches any other group or module, never inserts permission rows and
        never deletes anything.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
   OR OBJECT_ID(N'dbo.roles', N'U') IS NULL
   OR OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'is_sensitive') IS NULL
   OR COL_LENGTH(N'dbo.role_module_permissions', N'company_id') IS NULL
    THROW 55400, 'Module or permission metadata is incomplete. Run 005, 006 and 013 first.', 1;
GO

IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.hrms_setup_versions
    (
        version_key varchar(100) NOT NULL CONSTRAINT PK_hrms_setup_versions PRIMARY KEY,
        applied_at datetimeoffset NOT NULL CONSTRAINT DF_hrms_setup_versions_applied_at DEFAULT sysdatetimeoffset()
    );
END;
GO

BEGIN TRANSACTION;

DECLARE @module_changes TABLE (id bigint NOT NULL);
DECLARE @permission_changes TABLE (id bigint NOT NULL, company_id bigint NULL);

UPDATE dbo.modules
SET is_sensitive = 1,
    updated_at = sysdatetimeoffset()
OUTPUT inserted.id INTO @module_changes (id)
WHERE module_code = 'EMPLOYEE_LIST'
  AND is_sensitive = 0
  AND deleted_at IS NULL;

DECLARE @can_grant bit =
    CASE WHEN EXISTS (SELECT 1 FROM dbo.modules
                      WHERE module_code = 'EMPLOYEE_LIST' AND deleted_at IS NULL AND is_sensitive = 1)
          AND EXISTS (SELECT 1 FROM dbo.roles
                      WHERE role_code = 'HR_MANAGER' AND deleted_at IS NULL)
         THEN 1 ELSE 0 END;

IF EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'EMPLOYEE_LIST_SENSITIVE_V1')
BEGIN
    PRINT 'HR Manager View sensitive on Employee List was granted by an earlier run; keeping administrator changes.';
END
ELSE IF @can_grant = 0
BEGIN
    /* Nothing to grant yet: the version key is NOT recorded, so a later run (after the
       module or the HR_MANAGER group exists) still performs the one-time grant. */
    PRINT 'Employee List is missing or not sensitive, or the HR_MANAGER group does not exist; the one-time grant is deferred to a later run.';
END
ELSE
BEGIN
    UPDATE permission
    SET can_view_sensitive = 1
    OUTPUT inserted.id, inserted.company_id INTO @permission_changes (id, company_id)
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    JOIN dbo.roles role_row ON role_row.id = permission.role_id
    WHERE module_row.module_code = 'EMPLOYEE_LIST'
      AND module_row.deleted_at IS NULL
      AND module_row.is_sensitive = 1
      AND role_row.role_code = 'HR_MANAGER'
      AND role_row.deleted_at IS NULL
      AND permission.can_view = 1
      AND permission.can_view_sensitive = 0;

    INSERT INTO dbo.hrms_setup_versions (version_key) VALUES ('EMPLOYEE_LIST_SENSITIVE_V1');
END;

COMMIT TRANSACTION;

SELECT
    (SELECT COUNT(*) FROM @module_changes) AS modules_marked_sensitive,
    (SELECT COUNT(*) FROM @permission_changes) AS hr_manager_rows_granted_view_sensitive,
    (SELECT COUNT(*) FROM @permission_changes WHERE company_id IS NULL) AS of_which_global_template;
PRINT 'Employee List sensitive setup applied.';
GO
