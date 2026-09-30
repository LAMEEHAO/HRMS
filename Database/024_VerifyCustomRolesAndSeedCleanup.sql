SET NOCOUNT ON;
GO

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'CUSTOM_ROLES_AND_SEED_CLEANUP_20260930_V1'
)
    THROW 54000, 'Phase 0 setup version is missing.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.users user_row
    JOIN dbo.employees employee_row ON employee_row.id = user_row.employee_id
    WHERE LOWER(user_row.email) IN ('system.developer@hrms.local', 'super.admin@hrms.local')
      AND employee_row.employee_no IN ('HQ7', 'HQ8')
      AND employee_row.deleted_at IS NULL
)
    THROW 54001, 'A technical demo account is still linked to a placeholder employee.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.users user_row
    WHERE LOWER(user_row.email) IN ('system.developer@hrms.local', 'super.admin@hrms.local')
      AND user_row.deleted_at IS NULL
      AND user_row.employee_id IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.user_company_access company_access
          JOIN dbo.companies company_row ON company_row.id = company_access.company_id
          WHERE company_access.user_id = user_row.id
            AND company_row.deleted_at IS NULL
            AND company_row.is_active = 1
            AND (company_access.valid_from IS NULL OR company_access.valid_from <= CAST(sysutcdatetime() AS date))
            AND (company_access.valid_until IS NULL OR company_access.valid_until >= CAST(sysutcdatetime() AS date))
      )
)
    THROW 54002, 'An employee-less technical account has no active company access.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.roles role_row
    WHERE role_row.role_code IN ('BUILDING_MANAGER', 'STAFF_TECHNICIAN', 'RESIDENT')
      AND role_row.is_active = 1
      AND role_row.deleted_at IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.user_roles membership
          WHERE membership.role_id = role_row.id
            AND membership.valid_from <= CAST(sysutcdatetime() AS date)
            AND (membership.valid_until IS NULL OR membership.valid_until >= CAST(sysutcdatetime() AS date))
      )
)
    THROW 54003, 'An unused legacy non-HR role is still active.', 1;

SELECT role_row.role_code,
       role_row.role_name,
       role_row.is_active,
       COUNT(DISTINCT membership.user_id) AS active_members,
       COUNT(DISTINCT permission_row.module_id) AS configured_modules
FROM dbo.roles role_row
LEFT JOIN dbo.user_roles membership
  ON membership.role_id = role_row.id
 AND membership.valid_from <= CAST(sysutcdatetime() AS date)
 AND (membership.valid_until IS NULL OR membership.valid_until >= CAST(sysutcdatetime() AS date))
LEFT JOIN dbo.role_module_permissions permission_row
  ON permission_row.role_id = role_row.id
 AND permission_row.can_view = 1
WHERE role_row.deleted_at IS NULL
GROUP BY role_row.role_code, role_row.role_name, role_row.is_active
ORDER BY role_row.role_name;

PRINT 'Phase 0 custom-role and seed-cleanup verification passed.';
GO
