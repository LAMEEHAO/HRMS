-- Verifies 103_DepartmentShiftsAndLeaveProration.sql. Raises an error when anything is missing.
SET NOCOUNT ON;
GO
IF OBJECT_ID(N'dbo.DepartmentShifts', N'U') IS NULL THROW 56001, 'dbo.DepartmentShifts is missing.', 1;
IF OBJECT_ID(N'dbo.DepartmentShiftDays', N'U') IS NULL THROW 56002, 'dbo.DepartmentShiftDays is missing.', 1;
IF OBJECT_ID(N'dbo.DepartmentShiftDepartments', N'U') IS NULL THROW 56003, 'dbo.DepartmentShiftDepartments is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DepartmentShiftDepartments_Company_Department')
    THROW 56004, 'A department must be limited to one shift (unique index missing).', 1;
IF OBJECT_ID(N'dbo.LeaveTypes', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.LeaveTypes', N'ProrationBasis') IS NULL THROW 56005, 'LeaveTypes.ProrationBasis is missing.', 1;
IF OBJECT_ID(N'dbo.LeaveTypes', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.LeaveTypes', N'ProrationFixedDays') IS NULL THROW 56006, 'LeaveTypes.ProrationFixedDays is missing.', 1;
IF COL_LENGTH(N'dbo.DepartmentShifts', N'AssignmentType') IS NULL THROW 56009, 'DepartmentShifts.AssignmentType is missing.', 1;
IF COL_LENGTH(N'dbo.DepartmentShiftDays', N'StartTime') IS NULL OR COL_LENGTH(N'dbo.DepartmentShiftDays', N'EndTime') IS NULL
    THROW 56010, 'DepartmentShiftDays.StartTime/EndTime are missing.', 1;
IF OBJECT_ID(N'dbo.DepartmentShiftEmployees', N'U') IS NULL THROW 56011, 'dbo.DepartmentShiftEmployees is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_DepartmentShiftEmployees_Company_Employee')
    THROW 56012, 'An employee must be limited to one shift (unique index missing).', 1;
IF OBJECT_ID(N'dbo.LeaveApplications', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.LeaveApplications', N'CompanyId') IS NULL
    THROW 56008, 'LeaveApplications.CompanyId is missing.', 1;
IF EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'LEAVE' AND deleted_at IS NULL)
   AND NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'DEPARTMENT_SHIFTS')
    THROW 56007, 'Department Shifts module row is missing.', 1;
PRINT 'Department shifts and leave proration schema verified.';
GO
