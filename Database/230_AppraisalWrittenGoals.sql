/* Allow written goals in rating-only appraisals.
   EXEC sys.sp_set_session_context @key=N'ApproveKpiAppraisal', @value=1; */
SET NOCOUNT ON;
IF ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'ApproveKpiAppraisal')), 0) <> 1
    THROW 56300, 'KPI/Appraisal migration approval is required.', 1;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56301, 'Unexpected KPI database target.', 1;
IF OBJECT_ID(N'dbo.TR_kpi_goal_version_scope', N'TR') IS NULL
    THROW 56302, 'Existing appraisal goal scope trigger required.', 1;

EXEC(N'
CREATE OR ALTER TRIGGER dbo.TR_kpi_goal_version_scope
ON dbo.appraisal_goal_versions AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN dbo.appraisal_goals g ON g.id = i.goal_id
        LEFT JOIN dbo.appraisal_goal_agreements a ON a.id = i.agreement_id
        LEFT JOIN dbo.appraisals r ON r.id = g.appraisal_id
        LEFT JOIN dbo.appraisal_form_sections s ON s.id = i.section_id
        LEFT JOIN dbo.appraisal_goal_versions p ON p.id = i.parent_version_id
        LEFT JOIN dbo.appraisal_goals parent ON parent.id = p.goal_id
        LEFT JOIN dbo.employees owner ON owner.id = g.owner_employee_id
        WHERE (g.kind = N''EMPLOYEE'' AND (
            a.appraisal_id IS NULL OR a.appraisal_id <> g.appraisal_id
            OR (i.section_id IS NULL AND (
                i.parent_version_id IS NOT NULL OR EXISTS (
                    SELECT 1 FROM dbo.appraisal_form_sections k
                    WHERE k.form_version_id = r.form_version_id
                      AND k.kind = N''KPI'' AND k.deleted_at IS NULL
                )
            ))
            OR (i.section_id IS NOT NULL AND (s.form_version_id <> r.form_version_id OR s.kind <> N''KPI''))
        ))
        OR (g.kind <> N''EMPLOYEE'' AND (i.agreement_id IS NOT NULL OR i.section_id IS NOT NULL))
        OR (i.parent_version_id IS NOT NULL AND (
            p.is_published = 0 OR parent.company_id <> g.company_id OR parent.cycle_id <> g.cycle_id
            OR g.kind = N''CORPORATE''
            OR (g.kind = N''SITE'' AND parent.kind <> N''CORPORATE'')
            OR (g.kind = N''EMPLOYEE'' AND (
                parent.kind = N''EMPLOYEE'' OR (parent.kind = N''SITE'' AND parent.branch_id <> owner.branch_id)
            ))
        ))
    )
        THROW 56312, ''Goal definition references a different company, cycle, agreement or template.'', 1;
END');
