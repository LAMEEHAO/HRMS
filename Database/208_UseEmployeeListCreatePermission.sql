/* Employee List Create governs employee entry and Excel import.
   Retain any previous named action and its grants for history. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

UPDATE action
SET is_active = 0, updated_at = SYSDATETIMEOFFSET()
FROM dbo.module_actions action
JOIN dbo.modules directory ON directory.id = action.module_id
WHERE directory.module_code = 'EMPLOYEE_LIST'
  AND action.action_code = 'employees.add'
  AND action.is_active = 1 AND action.deleted_at IS NULL;
