/*
    HQ HRMS - remove role_module_permissions rows that no screen can show or clear.

    Access Right Setup and the live sidebar only read a permission row when its
    company_id matches its module's workspace scope:
        SYSTEM  module -> company_id IS NULL
        COMPANY module -> company_id = the active company
    Legacy seeds wrote many COMPANY-module rows with company_id NULL (and some
    SYSTEM-module rows with a company id). Those rows grant nothing, but they were
    counted on the user group cards, so a group with every box unticked still
    showed 1-3 modules. Rows on soft-deleted modules or soft-deleted groups are
    equally unreachable.

    Deleting them changes no effective access. Safe to run more than once.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @removed TABLE (reason varchar(40), id bigint);

DELETE p
OUTPUT 'COMPANY module, NULL company', deleted.id INTO @removed
FROM dbo.role_module_permissions p
JOIN dbo.modules m ON m.id = p.module_id
WHERE m.workspace_scope = 'COMPANY' AND p.company_id IS NULL;

DELETE p
OUTPUT 'SYSTEM module, company set', deleted.id INTO @removed
FROM dbo.role_module_permissions p
JOIN dbo.modules m ON m.id = p.module_id
WHERE m.workspace_scope = 'SYSTEM' AND p.company_id IS NOT NULL;

DELETE p
OUTPUT 'deleted module', deleted.id INTO @removed
FROM dbo.role_module_permissions p
JOIN dbo.modules m ON m.id = p.module_id
WHERE m.deleted_at IS NOT NULL;

DELETE p
OUTPUT 'deleted user group', deleted.id INTO @removed
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
WHERE r.deleted_at IS NOT NULL;

SELECT reason, COUNT(*) AS removed_rows FROM @removed GROUP BY reason;

COMMIT TRANSACTION;
