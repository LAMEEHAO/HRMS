/* Idempotent schema/data support for HR Setup -> Job Grade. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.job_grades', N'U') IS NULL
    THROW 52400, 'dbo.job_grades is required before Job Grade support can be installed.', 1;
IF OBJECT_ID(N'dbo.company_job_grades', N'U') IS NULL
    THROW 52401, 'dbo.company_job_grades is required before Job Grade support can be installed.', 1;
GO

IF COL_LENGTH(N'dbo.job_grades', N'description') IS NULL
    ALTER TABLE dbo.job_grades ADD description nvarchar(2000) NULL;
GO

BEGIN TRANSACTION;

DECLARE @job_grade_max bigint = ISNULL((SELECT MAX(id) FROM dbo.job_grades), 0);
DECLARE @job_grade_sequence_value bigint = (
    SELECT TRY_CONVERT(bigint, current_value)
    FROM sys.sequences
    WHERE object_id = OBJECT_ID(N'dbo.seq_job_grades'));
IF @job_grade_sequence_value IS NULL OR @job_grade_sequence_value <= @job_grade_max
BEGIN
    DECLARE @job_grade_restart_sql nvarchar(200) =
        N'ALTER SEQUENCE dbo.seq_job_grades RESTART WITH '
        + CONVERT(nvarchar(30), @job_grade_max + 1);
    EXEC sys.sp_executesql @job_grade_restart_sql;
END;

DECLARE @company_grade_max bigint = ISNULL((SELECT MAX(id) FROM dbo.company_job_grades), 0);
DECLARE @company_grade_sequence_value bigint = (
    SELECT TRY_CONVERT(bigint, current_value)
    FROM sys.sequences
    WHERE object_id = OBJECT_ID(N'dbo.seq_company_job_grades'));
IF @company_grade_sequence_value IS NULL OR @company_grade_sequence_value <= @company_grade_max
BEGIN
    DECLARE @company_grade_restart_sql nvarchar(200) =
        N'ALTER SEQUENCE dbo.seq_company_job_grades RESTART WITH '
        + CONVERT(nvarchar(30), @company_grade_max + 1);
    EXEC sys.sp_executesql @company_grade_restart_sql;
END;

/* Legacy grade codes and assignment history are never renamed by inference. */

/* Global grades are selectable by Position for every active company. */
INSERT dbo.company_job_grades
    (id, company_id, job_grade_id, min_salary, max_salary,
     is_active, created_at)
SELECT NEXT VALUE FOR dbo.seq_company_job_grades,
       company.id,
       grade.id,
       CASE grade.grade_code
           WHEN 'E4' THEN 1800 WHEN 'E3' THEN 2500
           WHEN 'E2' THEN 4000 WHEN 'E1' THEN 5500
           WHEN 'M3' THEN 7000 WHEN 'M2' THEN 10000
           WHEN 'M1' THEN 14000 WHEN 'SM' THEN 18000
           ELSE 0 END,
       CASE grade.grade_code
           WHEN 'E4' THEN 2500 WHEN 'E3' THEN 4000
           WHEN 'E2' THEN 5500 WHEN 'E1' THEN 7500
           WHEN 'M3' THEN 10000 WHEN 'M2' THEN 14000
           WHEN 'M1' THEN 20000 WHEN 'SM' THEN 30000
           ELSE 0 END,
       1,
       sysdatetimeoffset()
FROM dbo.companies AS company
CROSS JOIN dbo.job_grades AS grade
WHERE company.deleted_at IS NULL
  AND company.is_active = 1
  AND grade.deleted_at IS NULL
  AND grade.is_active = 1
  AND NOT EXISTS (
      SELECT 1
      FROM dbo.company_job_grades AS existing
      WHERE existing.company_id = company.id
        AND existing.job_grade_id = grade.id);

COMMIT TRANSACTION;
GO
