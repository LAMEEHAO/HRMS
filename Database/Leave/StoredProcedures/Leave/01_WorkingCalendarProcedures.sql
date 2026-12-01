/*Default Working Days*/

CREATE OR ALTER PROCEDURE dbo.usp_EnsureDefaultWorkingSchedule
    @CompanyId BIGINT
AS
BEGIN
    SET NOCOUNT ON;

    IF @CompanyId IS NULL OR @CompanyId <= 0
        THROW 50001, 'A valid CompanyId is required.', 1;

    ;WITH WeekDays AS
    (
        SELECT DayOfWeek, IsWorkingDay, WorkingHours
        FROM (VALUES
            (0, CAST(0 AS BIT), CAST(0.00 AS DECIMAL(5,2))), -- Sunday
            (1, CAST(1 AS BIT), CAST(8.00 AS DECIMAL(5,2))), -- Monday
            (2, CAST(1 AS BIT), CAST(8.00 AS DECIMAL(5,2))), -- Tuesday
            (3, CAST(1 AS BIT), CAST(8.00 AS DECIMAL(5,2))), -- Wednesday
            (4, CAST(1 AS BIT), CAST(8.00 AS DECIMAL(5,2))), -- Thursday
            (5, CAST(1 AS BIT), CAST(8.00 AS DECIMAL(5,2))), -- Friday
            (6, CAST(0 AS BIT), CAST(0.00 AS DECIMAL(5,2)))  -- Saturday
        ) AS D(DayOfWeek, IsWorkingDay, WorkingHours)
    )
    INSERT INTO dbo.CompanyWorkingDays
    (
        CompanyId,
        BranchId,
        DayOfWeek,
        IsWorkingDay,
        WorkingHours
    )
    SELECT
        @CompanyId,
        NULL,
        D.DayOfWeek,
        D.IsWorkingDay,
        D.WorkingHours
    FROM WeekDays D
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM dbo.CompanyWorkingDays C
        WHERE C.CompanyId = @CompanyId
          AND C.BranchId IS NULL
          AND C.DayOfWeek = D.DayOfWeek
    );
END;
GO

/*Company or Branch specific holidays*/

CREATE OR ALTER PROCEDURE dbo.usp_GetPublicHolidayDates
    @CompanyId BIGINT,
    @BranchId BIGINT = NULL,
    @CompanyState NVARCHAR(100),
    @StartDate DATE,
    @EndDate DATE
AS
BEGIN
    SET NOCOUNT ON;

    IF @CompanyId IS NULL OR @CompanyId <= 0
        THROW 50002, 'A valid CompanyId is required.', 1;

    IF @StartDate IS NULL OR @EndDate IS NULL OR @EndDate < @StartDate
        THROW 50003, 'The holiday date range is invalid.', 1;

    ;WITH Years AS
    (
        SELECT YEAR(@StartDate) AS HolidayYear

        UNION ALL

        SELECT HolidayYear + 1
        FROM Years
        WHERE HolidayYear < YEAR(@EndDate)
    ),
    HolidayDates AS
    (
        -- Non-recurring holidays
        SELECT CAST(P.Date AS DATE) AS HolidayDate
        FROM dbo.PublicHolidays P
        WHERE P.CompanyId = @CompanyId
          AND (P.BranchId IS NULL OR P.BranchId = @BranchId)
          AND
          (
              P.ApplicableState = N'ALL'
              OR P.ApplicableState = @CompanyState
          )
          AND P.IsRecurringYearly = 0
          AND P.Date >= @StartDate
          AND P.Date < DATEADD(DAY, 1, @EndDate)

        UNION ALL

        -- Recurring holidays
        SELECT DATEFROMPARTS
        (
            Y.HolidayYear,
            MONTH(P.Date),
            DAY(P.Date)
        )
        FROM dbo.PublicHolidays P
        CROSS JOIN Years Y
        WHERE P.CompanyId = @CompanyId
          AND (P.BranchId IS NULL OR P.BranchId = @BranchId)
          AND
          (
              P.ApplicableState = N'ALL'
              OR P.ApplicableState = @CompanyState
          )
          AND P.IsRecurringYearly = 1
          AND DAY(P.Date) <= DAY
          (
              EOMONTH
              (
                  DATEFROMPARTS(Y.HolidayYear, MONTH(P.Date), 1)
              )
          )
    )
    SELECT DISTINCT HolidayDate
    FROM HolidayDates
    WHERE HolidayDate BETWEEN @StartDate AND @EndDate
    ORDER BY HolidayDate
    OPTION (MAXRECURSION 0);
END;
GO

/*Employee Work Shift*/
CREATE OR ALTER PROCEDURE dbo.usp_GetEmployeeWorkPattern
    @EmployeeId BIGINT
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE
        @CompanyId BIGINT,
        @BranchId BIGINT,
        @DepartmentId BIGINT,
        @ShiftId BIGINT,
        @Source NVARCHAR(30);

    -- Get employee's actual company, branch and department.
    SELECT
        @CompanyId = E.company_id,
        @BranchId = E.branch_id,
        @DepartmentId = E.department_id
    FROM dbo.Employees E
    WHERE E.id = @EmployeeId
      AND E.deleted_at IS NULL;

    IF @CompanyId IS NULL
        THROW 50004, 'Employee was not found or has been deleted.', 1;

    -- Priority 1: Employee-specific shift.
    SELECT TOP (1)
        @ShiftId = DS.Id
    FROM dbo.DepartmentShiftEmployees DSE
    INNER JOIN dbo.DepartmentShifts DS
        ON DS.Id = DSE.ShiftId
       AND DS.CompanyId = DSE.CompanyId
    WHERE DSE.EmployeeId = @EmployeeId
      AND DSE.CompanyId = @CompanyId
      AND DS.IsActive = 1;

    IF @ShiftId IS NOT NULL
        SET @Source = N'Employee';

    -- Priority 2: Department shift.
    IF @ShiftId IS NULL AND @DepartmentId IS NOT NULL
    BEGIN
        SELECT TOP (1)
            @ShiftId = DS.Id
        FROM dbo.DepartmentShiftDepartments DSD
        INNER JOIN dbo.DepartmentShifts DS
            ON DS.Id = DSD.ShiftId
           AND DS.CompanyId = DSD.CompanyId
        WHERE DSD.DepartmentId = @DepartmentId
          AND DSD.CompanyId = @CompanyId
          AND DS.IsActive = 1;

        IF @ShiftId IS NOT NULL
            SET @Source = N'Department';
    END;

    -- Priority 3: Company working schedule.
    IF @ShiftId IS NULL
    BEGIN
        EXEC dbo.usp_EnsureDefaultWorkingSchedule
            @CompanyId = @CompanyId;

        SET @Source = N'Company';

        ;WITH WeekDays AS
        (
            SELECT DayOfWeek
            FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) D(DayOfWeek)
        )
        SELECT
            @EmployeeId AS EmployeeId,
            @CompanyId AS CompanyId,
            @BranchId AS BranchId,
            @DepartmentId AS DepartmentId,
            CAST(NULL AS BIGINT) AS ShiftId,
            @Source AS Source,
            W.DayOfWeek,
            ISNULL(C.IsWorkingDay, 0) AS IsWorkingDay,
            ISNULL(C.WorkingHours, 0) AS WorkingHours,
            CAST(NULL AS TIME(0)) AS StartTime,
            CAST(NULL AS TIME(0)) AS EndTime,
            CAST(1 AS BIT) AS ObservePublicHolidays,
            CAST(0 AS DECIMAL(4,2)) AS RestDayDeductionDays,
            CAST(0 AS DECIMAL(4,2)) AS HolidayDeductionDays
        FROM WeekDays W
        LEFT JOIN dbo.CompanyWorkingDays C
            ON C.CompanyId = @CompanyId
           AND C.BranchId IS NULL
           AND C.DayOfWeek = W.DayOfWeek
        ORDER BY W.DayOfWeek;

        RETURN;
    END;

    -- Return the selected shift's weekly pattern.
    ;WITH WeekDays AS
    (
        SELECT DayOfWeek
        FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) D(DayOfWeek)
    )
    SELECT
        @EmployeeId AS EmployeeId,
        @CompanyId AS CompanyId,
        @BranchId AS BranchId,
        @DepartmentId AS DepartmentId,
        DS.Id AS ShiftId,
        @Source AS Source,
        W.DayOfWeek,
        ISNULL(D.IsWorkingDay, 0) AS IsWorkingDay,
        CASE
            WHEN D.Id IS NULL OR D.IsWorkingDay = 0 THEN 0
            ELSE D.WorkingHours
        END AS WorkingHours,
        D.StartTime,
        D.EndTime,
        DS.ObservePublicHolidays,
        DS.RestDayDeductionDays,
        DS.HolidayDeductionDays
    FROM dbo.DepartmentShifts DS
    CROSS JOIN WeekDays W
    LEFT JOIN dbo.DepartmentShiftDays D
        ON D.ShiftId = DS.Id
       AND D.DayOfWeek = W.DayOfWeek
    WHERE DS.Id = @ShiftId
    ORDER BY W.DayOfWeek;
END;
GO