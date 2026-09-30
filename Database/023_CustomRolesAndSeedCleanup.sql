/*
    Phase 0: make configurable user groups production-safe and remove the
    placeholder employee dependency from the two technical demo accounts.

    This migration is intentionally conservative:
      - legacy non-HR roles are deactivated only when nobody is assigned;
      - Candidate is retained for the future recruitment portal;
      - only the exact @hrms.local technical demo accounts linked to HQ7/HQ8
        are detached and their placeholder employee records soft-deleted;
      - company access is preserved before the employee link is removed.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.roles', N'U') IS NULL
   OR OBJECT_ID(N'dbo.users', N'U') IS NULL
   OR OBJECT_ID(N'dbo.employees', N'U') IS NULL
   OR OBJECT_ID(N'dbo.user_company_access', N'U') IS NULL
   OR OBJECT_ID(N'dbo.user_roles', N'U') IS NULL
    THROW 53900, 'Required Phase 0 HRMS tables are missing.', 1;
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

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'CUSTOM_ROLES_AND_SEED_CLEANUP_20260930_V1'
)
BEGIN
    BEGIN TRANSACTION;

    DECLARE @today date = CAST(sysutcdatetime() AS date);
    DECLARE @now datetimeoffset = sysdatetimeoffset();
    DECLARE @technical_demo_accounts TABLE
    (
        user_id bigint NOT NULL,
        employee_id bigint NOT NULL,
        company_id bigint NOT NULL,
        email varchar(320) NOT NULL
    );

    INSERT INTO @technical_demo_accounts (user_id, employee_id, company_id, email)
    SELECT user_row.id, employee_row.id, employee_row.company_id, user_row.email
    FROM dbo.users user_row
    JOIN dbo.employees employee_row ON employee_row.id = user_row.employee_id
    WHERE user_row.deleted_at IS NULL
      AND employee_row.deleted_at IS NULL
      AND
      (
          (LOWER(user_row.email) = 'system.developer@hrms.local'
           AND employee_row.employee_no = 'HQ7'
           AND employee_row.full_name = N'System Developer')
          OR
          (LOWER(user_row.email) = 'super.admin@hrms.local'
           AND employee_row.employee_no = 'HQ8'
           AND employee_row.full_name = N'Super Admin')
      );

    /* An account without an employee uses explicit company access. Preserve the
       former home company even on installations where script 021 was skipped. */
    INSERT INTO dbo.user_company_access
        (user_id, company_id, is_default, valid_from, valid_until)
    SELECT demo.user_id,
           demo.company_id,
           CASE WHEN EXISTS
           (
               SELECT 1 FROM dbo.user_company_access existing_default
               WHERE existing_default.user_id = demo.user_id
                 AND existing_default.is_default = 1
           ) THEN 0 ELSE 1 END,
           @today,
           NULL
    FROM @technical_demo_accounts demo
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.user_company_access existing
        WHERE existing.user_id = demo.user_id
          AND existing.company_id = demo.company_id
    );

    UPDATE user_row
    SET employee_id = NULL,
        updated_at = @now
    FROM dbo.users user_row
    JOIN @technical_demo_accounts demo ON demo.user_id = user_row.id;

    /* Keep the history for audit purposes but remove open placeholder assignments
       and placeholder people from operational employee screens. */
    UPDATE assignment_row
    SET deleted_at = COALESCE(assignment_row.deleted_at, @now),
        updated_at = @now
    FROM dbo.employee_assignment_history assignment_row
    JOIN @technical_demo_accounts demo ON demo.employee_id = assignment_row.employee_id
    WHERE assignment_row.deleted_at IS NULL;

    UPDATE employee_row
    SET is_active = 0,
        deleted_at = COALESCE(employee_row.deleted_at, @now),
        updated_at = @now
    FROM dbo.employees employee_row
    JOIN @technical_demo_accounts demo ON demo.employee_id = employee_row.id
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.users remaining_user
        WHERE remaining_user.employee_id = employee_row.id
          AND remaining_user.deleted_at IS NULL
    )
      AND NOT EXISTS
    (
        SELECT 1 FROM dbo.employees subordinate
        WHERE subordinate.superior_id = employee_row.id
          AND subordinate.deleted_at IS NULL
          AND subordinate.is_active = 1
    );

    /* These came from the non-HR seed domain. Never deactivate an in-use role.
       Candidate remains available until the recruitment portal decision is made. */
    UPDATE role_row
    SET is_active = 0,
        updated_at = @now
    FROM dbo.roles role_row
    WHERE role_row.role_code IN ('BUILDING_MANAGER', 'STAFF_TECHNICIAN', 'RESIDENT')
      AND role_row.deleted_at IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.user_roles membership
          WHERE membership.role_id = role_row.id
            AND membership.valid_from <= @today
            AND (membership.valid_until IS NULL OR membership.valid_until >= @today)
      );

    IF OBJECT_ID(N'dbo.audit_logs', N'U') IS NOT NULL
    BEGIN
        INSERT INTO dbo.audit_logs
            (user_id, company_id, action_type_id, entity_type, entity_id,
             action_description, request_id, ip_address, user_agent, metadata_json, created_at)
        SELECT NULL,
               demo.company_id,
               NULL,
               'UserAccount',
               demo.user_id,
               N'Detached a technical demo account from its placeholder employee during Phase 0 cleanup.',
               'DATABASE_SETUP_023',
               NULL,
               NULL,
               CONCAT(N'{"email":"', STRING_ESCAPE(demo.email, 'json'), N'","employeeId":', demo.employee_id, N'}'),
               @now
        FROM @technical_demo_accounts demo;
    END;

    INSERT INTO dbo.hrms_setup_versions(version_key)
    VALUES ('CUSTOM_ROLES_AND_SEED_CLEANUP_20260930_V1');

    COMMIT TRANSACTION;
END;
GO

PRINT 'Custom-role support data and conservative seed cleanup are ready.';
GO
