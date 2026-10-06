/*
    HQ HRMS - keep requisitions in Recruitment Management and make the final
    approval an automatically assigned Super Admin responsibility.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @tools_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_TOOLS'
      AND deleted_at IS NULL
);

IF @tools_id IS NULL
    THROW 55280, 'Recruitment Tools metadata is unavailable.', 1;

UPDATE dbo.modules
SET description = N'Manage job postings, candidate invitations and recruitment delivery status.',
    supports_approve = 0,
    updated_at = SYSDATETIMEOFFSET()
WHERE id = @tools_id;

UPDATE dbo.role_module_permissions
SET can_approve = 0
WHERE module_id = @tools_id
  AND can_approve <> 0;

;WITH active_requests AS
(
    SELECT request.id, approver.user_id
    FROM dbo.job_requisitions request
    JOIN dbo.reference_values status_value ON status_value.id = request.status_id
    OUTER APPLY
    (
        SELECT TOP (1) membership.user_id
        FROM dbo.user_roles membership
        JOIN dbo.roles role_row ON role_row.id = membership.role_id
        JOIN dbo.users user_row ON user_row.id = membership.user_id
        WHERE role_row.role_code = 'SUPER_ADMIN'
          AND role_row.is_active = 1
          AND role_row.deleted_at IS NULL
          AND user_row.is_active = 1
          AND user_row.deleted_at IS NULL
          AND membership.valid_from <= CONVERT(date, SYSDATETIMEOFFSET())
          AND (membership.valid_until IS NULL OR membership.valid_until >= CONVERT(date, SYSDATETIMEOFFSET()))
          AND membership.user_id <> ISNULL(request.created_by, -1)
          AND membership.user_id <> ISNULL(request.first_approver_id, -1)
          AND
          (
              EXISTS
              (
                  SELECT 1
                  FROM dbo.user_company_access company_access
                  WHERE company_access.user_id = membership.user_id
                    AND company_access.company_id = request.company_id
                    AND (company_access.valid_from IS NULL OR company_access.valid_from <= CONVERT(date, SYSDATETIMEOFFSET()))
                    AND (company_access.valid_until IS NULL OR company_access.valid_until >= CONVERT(date, SYSDATETIMEOFFSET()))
              )
              OR EXISTS
              (
                  SELECT 1
                  FROM dbo.employees employee
                  WHERE employee.id = user_row.employee_id
                    AND employee.company_id = request.company_id
                    AND employee.deleted_at IS NULL
              )
          )
        ORDER BY membership.is_primary DESC, membership.user_id
    ) approver
    WHERE request.deleted_at IS NULL
      AND status_value.value_code IN ('DRAFT', 'SUBMITTED')
)
UPDATE request
SET approval_levels = 2,
    second_approver_id = active_requests.user_id,
    updated_at = SYSDATETIMEOFFSET()
FROM dbo.job_requisitions request
JOIN active_requests ON active_requests.id = request.id
WHERE active_requests.user_id IS NOT NULL;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'REQUISITION_SUPER_ADMIN_APPROVAL_V1'
)
BEGIN
    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('REQUISITION_SUPER_ADMIN_APPROVAL_V1');
END;

COMMIT TRANSACTION;
PRINT 'Recruitment requisition navigation and Super Admin approval flow updated.';
