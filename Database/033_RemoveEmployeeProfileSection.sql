/*
    HQ HRMS - retire the Employee Management > Employee Profile section.

    Every profile section (employment, personal, contact, emergency contacts, bank,
    statutory, dependants, documents) is now shown in Employee List > View details,
    so the eight placeholder pages and their group are hidden from the sidebar.

    Safe and repeatable:
      - only sets is_active = 0, and only on rows that are currently active;
      - only touches EMP_PROFILE and the eight listed PAGE codes directly under it;
      - never deletes modules or role_module_permissions rows (Access Right Setup
        history and a later reactivation through Module Setup keep working);
      - never touches SELF_SERVICE / MY_* (My Profile) or MY_TEAM / TEAM_* pages.
    005_ModuleSetup.sql re-activates every seeded module when it is rerun, so
    this script is not version-gated and must stay after 005 in the setup list.
    Old URLs (/Dashboard/{role}/module/employment-information, ...) redirect to
    Employee List in the application.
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
   OR COL_LENGTH(N'dbo.modules', N'is_active') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'updated_at') IS NULL
    THROW 55300, 'Module metadata is incomplete. Run 005_ModuleSetup.sql first.', 1;
GO

BEGIN TRANSACTION;

DECLARE @retired TABLE (module_code varchar(100) NOT NULL PRIMARY KEY, module_type varchar(20) NOT NULL);
INSERT INTO @retired (module_code, module_type) VALUES
    ('EMP_PROFILE',            'GROUP'),
    ('EMPLOYMENT_INFORMATION', 'PAGE'),
    ('PERSONAL_INFORMATION',   'PAGE'),
    ('CONTACT_INFORMATION',    'PAGE'),
    ('EMERGENCY_CONTACTS',     'PAGE'),
    ('BANK_INFORMATION',       'PAGE'),
    ('STATUTORY_INFORMATION',  'PAGE'),
    ('DEPENDANTS',             'PAGE'),
    ('DOCUMENTS',              'PAGE');

DECLARE @group_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'EMP_PROFILE' AND module_type = 'GROUP' AND deleted_at IS NULL
);

DECLARE @changed TABLE (id bigint NOT NULL, module_code varchar(100) NOT NULL);

IF @group_id IS NOT NULL
BEGIN
    UPDATE module_row
    SET is_active = 0,
        updated_at = sysdatetimeoffset()
    OUTPUT inserted.id, inserted.module_code INTO @changed (id, module_code)
    FROM dbo.modules module_row
    JOIN @retired retired
      ON retired.module_code = module_row.module_code
     AND retired.module_type = module_row.module_type
    WHERE module_row.is_active = 1
      AND module_row.deleted_at IS NULL
      AND
      (
          (module_row.module_type = 'GROUP' AND module_row.id = @group_id)
          OR (module_row.module_type = 'PAGE' AND module_row.parent_module_id = @group_id)
      );
END;

COMMIT TRANSACTION;

DECLARE @changed_count int = (SELECT COUNT(*) FROM @changed);
SELECT module_code AS deactivated_module FROM @changed ORDER BY module_code;
PRINT CONCAT('Employee Profile section retired; modules deactivated in this run: ', @changed_count, '.');
GO
