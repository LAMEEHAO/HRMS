/*
    Replace the switchable Global workspace with two independent concepts:

      1. Page ownership: SYSTEM or COMPANY.
      2. Backend data scope: ORGANIZATION, COMPANY, TEAM or SELF.

    A real company is always selected. System Administration pages remain
    available in that session, while operational pages use the selected
    company. Existing cross-company role access is converted into explicit
    user_company_access rows before the legacy role flags are removed.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.roles', N'U') IS NULL
   OR OBJECT_ID(N'dbo.modules', N'U') IS NULL
   OR OBJECT_ID(N'dbo.user_company_access', N'U') IS NULL
    THROW 53700, 'Required HRMS setup tables are missing.', 1;
GO

IF COL_LENGTH(N'dbo.modules', N'workspace_scope') IS NULL
BEGIN
    ALTER TABLE dbo.modules ADD workspace_scope varchar(20) NOT NULL
        CONSTRAINT DF_modules_workspace_scope DEFAULT ('COMPANY');
END;
GO

IF COL_LENGTH(N'dbo.modules', N'data_scope') IS NULL
BEGIN
    ALTER TABLE dbo.modules ADD data_scope varchar(20) NOT NULL
        CONSTRAINT DF_modules_data_scope DEFAULT ('COMPANY');
END;
GO

/* The legacy constraint rejects SYSTEM/COMPANY, so remove it before values are
   translated. The final two-axis constraints are added after the data update. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.modules') AND name = N'CK_modules_workspace_scope')
    ALTER TABLE dbo.modules DROP CONSTRAINT CK_modules_workspace_scope;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.modules') AND name = N'CK_modules_data_scope')
    ALTER TABLE dbo.modules DROP CONSTRAINT CK_modules_data_scope;
GO

BEGIN TRANSACTION;

/* Preserve access before removing the blanket role flag. */
IF COL_LENGTH(N'dbo.roles', N'is_cross_company') IS NOT NULL
BEGIN
    INSERT INTO dbo.user_company_access
        (user_id, company_id, is_default, valid_from, valid_until)
    SELECT DISTINCT ur.user_id, c.id, 0, CAST(sysutcdatetime() AS date), NULL
    FROM dbo.user_roles ur
    JOIN dbo.roles r ON r.id = ur.role_id
    CROSS JOIN dbo.companies c
    LEFT JOIN dbo.users u ON u.id = ur.user_id
    LEFT JOIN dbo.employees e ON e.id = u.employee_id AND e.deleted_at IS NULL
    WHERE r.is_cross_company = 1
      AND r.is_active = 1
      AND r.deleted_at IS NULL
      AND ur.valid_from <= CAST(sysutcdatetime() AS date)
      AND (ur.valid_until IS NULL OR ur.valid_until >= CAST(sysutcdatetime() AS date))
      AND c.is_active = 1
      AND c.deleted_at IS NULL
      AND (e.company_id IS NULL OR e.company_id <> c.id)
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.user_company_access existing
          WHERE existing.user_id = ur.user_id AND existing.company_id = c.id
      );
END;

/* Preserve old SELF/TEAM meaning as data scope before reclassifying ownership. */
UPDATE dbo.modules
SET data_scope = CASE
        WHEN workspace_scope = 'SELF' THEN 'SELF'
        WHEN workspace_scope = 'TEAM' THEN 'TEAM'
        WHEN workspace_scope = 'GLOBAL_ONLY' THEN 'ORGANIZATION'
        WHEN workspace_scope = 'SYSTEM' THEN 'ORGANIZATION'
        WHEN workspace_scope = 'COMPANY' THEN data_scope
        ELSE 'COMPANY'
    END
;

UPDATE dbo.modules
SET workspace_scope = 'COMPANY'
;

/* System Administration is always available while a real company remains
   selected. These pages use organisation-level permission rows (company_id
   IS NULL); they do not turn the selected company into a fake Global company. */
UPDATE dbo.modules
SET workspace_scope = 'SYSTEM',
    data_scope = 'ORGANIZATION'
WHERE module_code IN
(
    'SYSTEM_SETUP', 'IT_SETUP',
    'COMPANY', 'COMPANY_ACCESS_SETUP', 'MODULE_SETUP',
    'USER_GROUP_SETUP', 'ACCESS_RIGHT_SETUP',
    'USER_ACCESS_GROUP_SETUP', 'SYSTEM_PARAMETER_SETUP'
)
;

/* HR Setup and every operational feature remains company owned. */
UPDATE dbo.modules
SET workspace_scope = 'COMPANY',
    data_scope = CASE WHEN module_type = 'GROUP' THEN 'COMPANY' ELSE data_scope END
WHERE module_code = 'HR_SETUP'
;

/* A system page must have an organisation permission row. If an installation
   only has company rows, promote the first company row without duplicating it. */
INSERT INTO dbo.role_module_permissions
    (company_id, role_id, module_id, can_view, can_create, can_edit, can_delete,
     can_approve, can_export, can_view_sensitive)
SELECT NULL, source.role_id, source.module_id,
       source.can_view, source.can_create, source.can_edit, source.can_delete,
       source.can_approve, source.can_export, source.can_view_sensitive
FROM
(
    SELECT p.*,
           ROW_NUMBER() OVER (PARTITION BY p.role_id, p.module_id ORDER BY p.company_id) AS row_number
    FROM dbo.role_module_permissions p
    JOIN dbo.modules m ON m.id = p.module_id
    WHERE m.workspace_scope = 'SYSTEM'
      AND p.company_id IS NOT NULL
) source
WHERE source.row_number = 1
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.company_id IS NULL
        AND existing.role_id = source.role_id
        AND existing.module_id = source.module_id
  );

COMMIT TRANSACTION;
GO

/* Replace the old five-value constraint after its data has been migrated. */
ALTER TABLE dbo.modules WITH CHECK ADD CONSTRAINT CK_modules_workspace_scope
    CHECK (workspace_scope IN ('SYSTEM', 'COMPANY'));
ALTER TABLE dbo.modules WITH CHECK ADD CONSTRAINT CK_modules_data_scope
    CHECK (data_scope IN ('ORGANIZATION', 'COMPANY', 'TEAM', 'SELF'));
GO

/* Drop default/check constraints attached to legacy columns, then the flags. */
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE dbo.roles DROP CONSTRAINT ' + QUOTENAME(dc.name) + N';'
FROM sys.default_constraints dc
JOIN sys.columns col
  ON col.object_id = dc.parent_object_id AND col.column_id = dc.parent_column_id
WHERE dc.parent_object_id = OBJECT_ID(N'dbo.roles')
  AND col.name IN (N'is_cross_company', N'can_access_global');
IF LEN(@sql) > 0 EXEC sp_executesql @sql;
GO

IF COL_LENGTH(N'dbo.roles', N'can_access_global') IS NOT NULL
    ALTER TABLE dbo.roles DROP COLUMN can_access_global;
IF COL_LENGTH(N'dbo.roles', N'is_cross_company') IS NOT NULL
    ALTER TABLE dbo.roles DROP COLUMN is_cross_company;
GO

PRINT 'System Administration and real-company context are ready.';
GO
