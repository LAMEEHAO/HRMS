SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.requisition_vacancy_drafts', N'U') IS NULL
    THROW 55980, 'Combined requisition draft storage is missing.', 1;
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.job_requisitions')
    AND name IN ('department_id', 'position_id', 'reason_id') AND is_nullable = 1) <> 3
    THROW 55981, 'Incomplete requisitions cannot be saved as drafts.', 1;
IF EXISTS (SELECT 1 FROM dbo.requisition_vacancy_drafts d
    LEFT JOIN dbo.job_requisitions r ON r.id = d.requisition_id
    WHERE r.id IS NULL OR d.company_id <> r.company_id)
    THROW 55982, 'A vacancy draft has an invalid requisition or company.', 1;
IF EXISTS (SELECT 1 FROM dbo.requisition_vacancy_drafts d
    JOIN dbo.job_vacancies v ON v.requisition_id = d.requisition_id
    GROUP BY d.requisition_id HAVING COUNT(*) > 1)
    THROW 55983, 'A combined requisition has multiple vacancies.', 1;
PRINT 'Combined requisition schema and relationships verified.';
