/* Idempotent schema support for HR Setup -> Department. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.departments', N'U') IS NULL
    THROW 52200, 'dbo.departments is required before Department support can be installed.', 1;
GO

IF COL_LENGTH(N'dbo.departments', N'branch_id') IS NULL
    ALTER TABLE dbo.departments ADD branch_id bigint NULL;
IF COL_LENGTH(N'dbo.departments', N'description') IS NULL
    ALTER TABLE dbo.departments ADD description nvarchar(1000) NULL;
IF COL_LENGTH(N'dbo.departments', N'effective_date') IS NULL
    ALTER TABLE dbo.departments ADD effective_date date NULL;
GO

UPDATE department
SET branch_id = COALESCE(employee_branch.branch_id, company_branch.id)
FROM dbo.departments AS department
OUTER APPLY (
    SELECT TOP (1) employee.branch_id
    FROM dbo.employees AS employee
    WHERE employee.department_id = department.id
      AND employee.branch_id IS NOT NULL
      AND employee.deleted_at IS NULL
    ORDER BY employee.is_active DESC, employee.id
) AS employee_branch
OUTER APPLY (
    SELECT TOP (1) branch.id
    FROM dbo.branches AS branch
    WHERE branch.company_id = department.company_id
      AND branch.deleted_at IS NULL
    ORDER BY branch.is_active DESC, branch.is_head_office DESC, branch.id
) AS company_branch
WHERE department.branch_id IS NULL;

UPDATE dbo.departments
SET effective_date = CONVERT(date, created_at)
WHERE effective_date IS NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = N'FK_departments_branch'
      AND parent_object_id = OBJECT_ID(N'dbo.departments'))
BEGIN
    ALTER TABLE dbo.departments WITH CHECK
    ADD CONSTRAINT FK_departments_branch
        FOREIGN KEY (branch_id) REFERENCES dbo.branches(id);
    ALTER TABLE dbo.departments CHECK CONSTRAINT FK_departments_branch;
END;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.departments')
      AND name = N'IX_departments_branch')
    CREATE INDEX IX_departments_branch ON dbo.departments(branch_id);
GO
