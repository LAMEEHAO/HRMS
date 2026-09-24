using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IJobGradeSchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Extends the existing Job Grade master without creating replacement tables.
/// Salary ranges remain in the existing company_job_grades relationship table.
/// </summary>
public sealed class JobGradeSchemaService(HrmsDbContext db) : IJobGradeSchemaService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool _isReady;

    public async Task EnsureReadyAsync(CancellationToken cancellationToken = default)
    {
        if (_isReady) return;

        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (_isReady) return;

            await db.Database.ExecuteSqlRawAsync(
                """
                SET XACT_ABORT ON;

                IF OBJECT_ID(N'dbo.job_grades', N'U') IS NULL
                    THROW 52400, 'dbo.job_grades is required before Job Grade can be used.', 1;
                IF OBJECT_ID(N'dbo.company_job_grades', N'U') IS NULL
                    THROW 52401, 'dbo.company_job_grades is required before Job Grade can be used.', 1;

                IF COL_LENGTH(N'dbo.job_grades', N'description') IS NULL
                    ALTER TABLE dbo.job_grades ADD description nvarchar(2000) NULL;
                """,
                cancellationToken);

            await db.Database.ExecuteSqlRawAsync(
                """
                SET XACT_ABORT ON;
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

                /* Align only the untouched seven-row legacy demo hierarchy. */
                IF (SELECT COUNT(*) FROM dbo.job_grades
                    WHERE deleted_at IS NULL AND grade_code IN ('G1','G2','G3','G4','G5','G6','G7')) = 7
                   AND (SELECT COUNT(*) FROM dbo.job_grades WHERE deleted_at IS NULL) = 7
                   AND NOT EXISTS (SELECT 1 FROM dbo.job_grades
                                   WHERE deleted_at IS NULL
                                     AND grade_code IN ('E4','E3','E2','E1','M3','M2','M1','SM'))
                BEGIN
                    UPDATE dbo.job_grades
                    SET grade_code = CONCAT('MIG_', grade_code),
                        updated_at = sysdatetimeoffset()
                    WHERE deleted_at IS NULL
                      AND grade_code IN ('G1','G2','G3','G4','G5','G6','G7');

                    UPDATE dbo.job_grades
                    SET grade_code = CASE grade_code
                            WHEN 'MIG_G1' THEN 'E4' WHEN 'MIG_G2' THEN 'E3'
                            WHEN 'MIG_G3' THEN 'E2' WHEN 'MIG_G4' THEN 'E1'
                            WHEN 'MIG_G5' THEN 'M3' WHEN 'MIG_G6' THEN 'M2'
                            WHEN 'MIG_G7' THEN 'M1' END,
                        grade_name = CASE grade_code
                            WHEN 'MIG_G1' THEN 'Administrator / Junior-level staff'
                            WHEN 'MIG_G2' THEN 'Executive / Associate'
                            WHEN 'MIG_G3' THEN 'Senior Executive'
                            WHEN 'MIG_G4' THEN 'Supervisor / Senior professional'
                            WHEN 'MIG_G5' THEN 'Assistant Manager'
                            WHEN 'MIG_G6' THEN 'Manager / Senior Manager'
                            WHEN 'MIG_G7' THEN 'Head of Department / Principal' END,
                        grade_level = CASE grade_code
                            WHEN 'MIG_G1' THEN 1 WHEN 'MIG_G2' THEN 2
                            WHEN 'MIG_G3' THEN 3 WHEN 'MIG_G4' THEN 4
                            WHEN 'MIG_G5' THEN 5 WHEN 'MIG_G6' THEN 6
                            WHEN 'MIG_G7' THEN 7 END,
                        description = CASE grade_code
                            WHEN 'MIG_G1' THEN 'Entry grade for administrators and junior-level staff.'
                            WHEN 'MIG_G2' THEN 'Executive and associate-level professional roles.'
                            WHEN 'MIG_G3' THEN 'Senior executive roles with established functional experience.'
                            WHEN 'MIG_G4' THEN 'Supervisory and senior professional roles.'
                            WHEN 'MIG_G5' THEN 'Assistant manager roles supporting team leadership.'
                            WHEN 'MIG_G6' THEN 'Manager and senior manager leadership roles.'
                            WHEN 'MIG_G7' THEN 'Head of department and principal specialist roles.' END
                    WHERE grade_code LIKE 'MIG_G%';

                    INSERT dbo.job_grades
                        (id, grade_code, grade_name, grade_category_id, grade_level,
                         description, is_active, created_at)
                    VALUES
                        (NEXT VALUE FOR dbo.seq_job_grades, 'SM', 'Senior Management / Director',
                         NULL, 8, 'Senior management and director-level leadership roles.',
                         1, sysdatetimeoffset());

                    DECLARE @manager_grade_id bigint =
                        (SELECT id FROM dbo.job_grades WHERE grade_code = 'M2' AND deleted_at IS NULL);

                    UPDATE dbo.positions
                    SET job_grade_id = @manager_grade_id,
                        updated_at = sysdatetimeoffset()
                    WHERE deleted_at IS NULL
                      AND @manager_grade_id IS NOT NULL
                      AND position_title LIKE '%Manager%'
                      AND position_title NOT LIKE '%Assistant Manager%';

                    UPDATE employee
                    SET job_grade_id = position.job_grade_id,
                        updated_at = sysdatetimeoffset()
                    FROM dbo.employees AS employee
                    INNER JOIN dbo.positions AS position ON position.id = employee.position_id
                    WHERE employee.deleted_at IS NULL
                      AND position.deleted_at IS NULL
                      AND employee.job_grade_id <> position.job_grade_id;

                    UPDATE assignment
                    SET job_grade_id = position.job_grade_id,
                        updated_at = sysdatetimeoffset()
                    FROM dbo.employee_assignment_history AS assignment
                    INNER JOIN dbo.positions AS position ON position.id = assignment.position_id
                    WHERE assignment.deleted_at IS NULL
                      AND position.deleted_at IS NULL
                      AND assignment.job_grade_id <> position.job_grade_id;
                END;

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
                """,
                cancellationToken);

            _isReady = true;
        }
        finally
        {
            Gate.Release();
        }
    }
}
