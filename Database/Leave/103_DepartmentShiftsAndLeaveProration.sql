-- =====================================================================
-- 103_DepartmentShiftsAndLeaveProration.sql
--   1. Department shifts: a weekly work pattern (working day / rest day,
--      public-holiday handling, and how many salary days are deducted for a
--      rest day / holiday that falls inside unpaid leave) assigned to
--      departments. A department has at most one shift.
--   2. LeaveTypes gain ProrationBasis / ProrationFixedDays so each leave type
--      decides whether unpaid leave is prorated by working, fixed or calendar days.
--   3. e-Leave module row "Department Shifts" (slug department-shifts).
-- Idempotent: safe to run more than once. Never deletes data.
-- Run manually after the e-Leave scripts (005 / 091 / 092), like the other leave/payroll scripts.
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.DepartmentShifts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DepartmentShifts
    (
        Id                    BIGINT         IDENTITY(1,1) NOT NULL PRIMARY KEY,
        CompanyId             BIGINT         NOT NULL,
        Name                  NVARCHAR(100)  NOT NULL,
        Description           NVARCHAR(500)  NULL,
        ObservePublicHolidays BIT            NOT NULL CONSTRAINT DF_DepartmentShifts_Observe DEFAULT (1),
        RestDayDeductionDays  DECIMAL(4,2)   NOT NULL CONSTRAINT DF_DepartmentShifts_RestDed DEFAULT (0),
        HolidayDeductionDays  DECIMAL(4,2)   NOT NULL CONSTRAINT DF_DepartmentShifts_HolDed DEFAULT (0),
        IsActive              BIT            NOT NULL CONSTRAINT DF_DepartmentShifts_Active DEFAULT (1),
        CreatedAt             DATETIME2      NOT NULL CONSTRAINT DF_DepartmentShifts_Created DEFAULT (SYSUTCDATETIME()),
        UpdatedAt             DATETIME2      NULL,
        CONSTRAINT FK_DepartmentShifts_Company FOREIGN KEY (CompanyId) REFERENCES dbo.companies (id),
        CONSTRAINT CK_DepartmentShifts_RestDed CHECK (RestDayDeductionDays BETWEEN 0 AND 1),
        CONSTRAINT CK_DepartmentShifts_HolDed CHECK (HolidayDeductionDays BETWEEN 0 AND 1)
    );
    CREATE INDEX IX_DepartmentShifts_Company_Name ON dbo.DepartmentShifts (CompanyId, Name);
END;
GO

IF OBJECT_ID(N'dbo.DepartmentShiftDays', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DepartmentShiftDays
    (
        Id           BIGINT       IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ShiftId      BIGINT       NOT NULL,
        DayOfWeek    INT          NOT NULL,
        IsWorkingDay BIT          NOT NULL CONSTRAINT DF_DepartmentShiftDays_Working DEFAULT (0),
        WorkingHours DECIMAL(5,2) NOT NULL CONSTRAINT DF_DepartmentShiftDays_Hours DEFAULT (8.00),
        CONSTRAINT FK_DepartmentShiftDays_Shift FOREIGN KEY (ShiftId) REFERENCES dbo.DepartmentShifts (Id) ON DELETE CASCADE,
        CONSTRAINT CK_DepartmentShiftDays_Day CHECK (DayOfWeek BETWEEN 0 AND 6),
        CONSTRAINT CK_DepartmentShiftDays_Hours CHECK (WorkingHours >= 0 AND WorkingHours <= 24)
    );
    CREATE UNIQUE INDEX UX_DepartmentShiftDays_Shift_Day ON dbo.DepartmentShiftDays (ShiftId, DayOfWeek);
END;
GO

IF OBJECT_ID(N'dbo.DepartmentShiftDepartments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DepartmentShiftDepartments
    (
        Id           BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ShiftId      BIGINT NOT NULL,
        CompanyId    BIGINT NOT NULL,
        DepartmentId BIGINT NOT NULL,
        CONSTRAINT FK_DepartmentShiftDepartments_Shift FOREIGN KEY (ShiftId) REFERENCES dbo.DepartmentShifts (Id) ON DELETE CASCADE,
        CONSTRAINT FK_DepartmentShiftDepartments_Department FOREIGN KEY (DepartmentId) REFERENCES dbo.departments (id)
    );
    -- One shift per department.
    CREATE UNIQUE INDEX UX_DepartmentShiftDepartments_Company_Department
        ON dbo.DepartmentShiftDepartments (CompanyId, DepartmentId);
END;
GO

IF OBJECT_ID(N'dbo.LeaveTypes', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.LeaveTypes', N'ProrationBasis') IS NULL
    ALTER TABLE dbo.LeaveTypes
        ADD ProrationBasis NVARCHAR(30) NOT NULL
            CONSTRAINT DF_LeaveTypes_ProrationBasis DEFAULT (N'PayrollDefault');
GO

IF OBJECT_ID(N'dbo.LeaveTypes', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.LeaveTypes', N'ProrationFixedDays') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD ProrationFixedDays INT NULL;
GO

IF OBJECT_ID(N'dbo.LeaveTypes', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_LeaveTypes_ProrationBasis')
    ALTER TABLE dbo.LeaveTypes WITH CHECK
        ADD CONSTRAINT CK_LeaveTypes_ProrationBasis
        CHECK (ProrationBasis IN (N'PayrollDefault', N'WorkingDays', N'FixedDays', N'CalendarDays'));
GO

-- ---------------------------------------------------------------------
-- Shift assignment types, start/end times and per-employee assignment
--   DepartmentShifts.AssignmentType : Department | Employee | None
--   DepartmentShiftDays.StartTime/EndTime : working hours are calculated from them
--   DepartmentShiftEmployees        : shift assigned to one specific employee (one per employee)
-- ---------------------------------------------------------------------
IF COL_LENGTH(N'dbo.DepartmentShifts', N'AssignmentType') IS NULL
BEGIN
    ALTER TABLE dbo.DepartmentShifts
        ADD AssignmentType NVARCHAR(20) NOT NULL
            CONSTRAINT DF_DepartmentShifts_AssignmentType DEFAULT (N'None');

    -- Shifts created before this column were all department shifts (or unassigned).
    EXEC sp_executesql N'
        UPDATE s SET AssignmentType = N''Department''
        FROM dbo.DepartmentShifts s
        WHERE EXISTS (SELECT 1 FROM dbo.DepartmentShiftDepartments d WHERE d.ShiftId = s.Id);';
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DepartmentShifts_AssignmentType')
    ALTER TABLE dbo.DepartmentShifts WITH CHECK
        ADD CONSTRAINT CK_DepartmentShifts_AssignmentType
        CHECK (AssignmentType IN (N'Department', N'Employee', N'None'));
GO

IF COL_LENGTH(N'dbo.DepartmentShiftDays', N'StartTime') IS NULL
BEGIN
    ALTER TABLE dbo.DepartmentShiftDays ADD StartTime TIME(0) NULL, EndTime TIME(0) NULL;

    -- Existing working days only stored hours: start at 09:00 and end after that many hours.
    EXEC sp_executesql N'
        UPDATE dbo.DepartmentShiftDays
        SET StartTime = CAST(''09:00'' AS TIME(0)),
            EndTime   = DATEADD(MINUTE, CAST(ROUND(WorkingHours * 60, 0) AS INT), CAST(''09:00'' AS TIME(0)))
        WHERE IsWorkingDay = 1 AND WorkingHours > 0;';
END;
GO

IF OBJECT_ID(N'dbo.DepartmentShiftEmployees', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DepartmentShiftEmployees
    (
        Id         BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ShiftId    BIGINT NOT NULL,
        CompanyId  BIGINT NOT NULL,
        EmployeeId BIGINT NOT NULL,
        CONSTRAINT FK_DepartmentShiftEmployees_Shift FOREIGN KEY (ShiftId) REFERENCES dbo.DepartmentShifts (Id) ON DELETE CASCADE,
        CONSTRAINT FK_DepartmentShiftEmployees_Employee FOREIGN KEY (EmployeeId) REFERENCES dbo.employees (id)
    );
    -- One shift per employee.
    CREATE UNIQUE INDEX UX_DepartmentShiftEmployees_Company_Employee
        ON dbo.DepartmentShiftEmployees (CompanyId, EmployeeId);
END;
GO

-- ---------------------------------------------------------------------
-- LeaveApplications.CompanyId: the company a leave was applied for, so My Leave only lists
-- leave of the employee's current company (e.g. after a transfer between companies).
-- Existing rows are back-filled from the applicant's current employee record.
-- ---------------------------------------------------------------------
IF OBJECT_ID(N'dbo.LeaveApplications', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.LeaveApplications', N'CompanyId') IS NULL
    ALTER TABLE dbo.LeaveApplications ADD CompanyId BIGINT NULL;
GO

IF OBJECT_ID(N'dbo.LeaveApplications', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.LeaveApplications', N'CompanyId') IS NOT NULL
BEGIN
    EXEC sp_executesql N'
        UPDATE la
        SET la.CompanyId = e.company_id
        FROM dbo.LeaveApplications la
        JOIN dbo.users u ON CAST(u.id AS NVARCHAR(50)) = la.UserId
        JOIN dbo.employees e ON e.id = u.employee_id
        WHERE la.CompanyId IS NULL;';

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_LeaveApplications_CompanyId_UserId'
                   AND object_id = OBJECT_ID(N'dbo.LeaveApplications'))
        -- Legacy schemas may store UserId as nvarchar(max). INCLUDE supports that
        -- without truncating/changing existing user identifiers during deployment.
        EXEC sp_executesql N'CREATE INDEX IX_LeaveApplications_CompanyId_UserId ON dbo.LeaveApplications (CompanyId) INCLUDE (UserId);';
END;
GO

-- ---------------------------------------------------------------------
-- Navigation: e-Leave -> Department Shifts (same pattern as 051_AssetManagement.sql)
-- ---------------------------------------------------------------------
IF OBJECT_ID(N'dbo.modules', N'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'LEAVE' AND deleted_at IS NULL)
BEGIN
    DECLARE @leave bigint = (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'LEAVE' AND deleted_at IS NULL);

    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'DEPARTMENT_SHIFTS')
        INSERT dbo.modules(module_code, module_name, parent_module_id, sort_order, is_active, created_at,
                           module_type, route_slug, supports_create, supports_edit, supports_delete,
                           supports_approve, supports_export, is_sensitive, is_system, workspace_scope, data_scope)
        SELECT 'DEPARTMENT_SHIFTS', N'Shifts', @leave, COALESCE(MAX(sort_order), 0) + 1, 1,
               SYSDATETIMEOFFSET(), 'PAGE', 'department-shifts', 1, 1, 1, 0, 0, 0, 1, 'COMPANY', 'COMPANY'
        FROM dbo.modules WHERE parent_module_id = @leave;

    -- The page now covers department, employee and unassigned shifts.
    UPDATE dbo.modules SET module_name = N'Shifts'
    WHERE module_code = 'DEPARTMENT_SHIFTS' AND module_name = N'Department Shifts';

    DECLARE @mod bigint = (SELECT id FROM dbo.modules WHERE module_code = 'DEPARTMENT_SHIFTS' AND deleted_at IS NULL);

    IF @mod IS NOT NULL AND OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NOT NULL
    BEGIN
        DECLARE @scopes TABLE (company_id bigint NULL);
        INSERT @scopes VALUES (NULL);
        INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;

        -- Same audience that can already manage Leave Setup (HR Manager / Super Admin).
        INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                           can_delete, can_approve, can_export, can_view_sensitive)
        SELECT s.company_id, r.id, @mod, 1, 1, 1, 1, 0, 0, 0
        FROM @scopes s CROSS JOIN dbo.roles r
        WHERE r.deleted_at IS NULL
          AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
          AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions p
                          WHERE p.role_id = r.id AND p.module_id = @mod
                            AND (p.company_id = s.company_id OR (p.company_id IS NULL AND s.company_id IS NULL)));
    END;
END;
GO
