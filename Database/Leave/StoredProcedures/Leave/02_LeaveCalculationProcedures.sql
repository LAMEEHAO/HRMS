/*Count Working Days*/
CREATE OR ALTER PROCEDURE dbo.usp_CountWorkingDays
    @CompanyId BIGINT,
    @StartDate DATE,
    @EndDate DATE,
    @BranchId BIGINT = NULL
AS
BEGIN
    SET NOCOUNT ON;

    IF @CompanyId IS NULL OR @CompanyId <= 0
        THROW 50101, 'A valid CompanyId is required.', 1;

    IF @StartDate IS NULL OR @EndDate IS NULL OR @EndDate < @StartDate
        THROW 50102, 'The working-day date range is invalid.', 1;

    EXEC dbo.usp_EnsureDefaultWorkingSchedule
        @CompanyId = @CompanyId;

    DECLARE @CompanyState NVARCHAR(100);

    SELECT @CompanyState = C.State
    FROM dbo.Companies C
    WHERE C.Id = @CompanyId;

    CREATE TABLE #Holidays
    (
        HolidayDate DATE NOT NULL PRIMARY KEY
    );

    INSERT INTO #Holidays (HolidayDate)
    EXEC dbo.usp_GetPublicHolidayDates
        @CompanyId = @CompanyId,
        @BranchId = @BranchId,
        @CompanyState = @CompanyState,
        @StartDate = @StartDate,
        @EndDate = @EndDate;

    ;WITH WeekDays AS
    (
        SELECT DayOfWeek
        FROM (VALUES (0),(1),(2),(3),(4),(5),(6)) D(DayOfWeek)
    ),
    Schedule AS
    (
        SELECT
            W.DayOfWeek,
            IsWorkingDay =
                COALESCE(B.IsWorkingDay, C.IsWorkingDay, 0)
        FROM WeekDays W
        LEFT JOIN dbo.CompanyWorkingDays B
            ON B.CompanyId = @CompanyId
           AND B.BranchId = @BranchId
           AND B.DayOfWeek = W.DayOfWeek
        LEFT JOIN dbo.CompanyWorkingDays C
            ON C.CompanyId = @CompanyId
           AND C.BranchId IS NULL
           AND C.DayOfWeek = W.DayOfWeek
    ),
    Dates AS
    (
        SELECT @StartDate AS WorkDate

        UNION ALL

        SELECT DATEADD(DAY, 1, WorkDate)
        FROM Dates
        WHERE WorkDate < @EndDate
    )
    SELECT
        COUNT(*) AS WorkingDays
    FROM Dates D
    INNER JOIN Schedule S
        ON S.DayOfWeek = ((DATEDIFF(DAY, CONVERT(DATE, '19000107'), D.WorkDate) % 7 + 7) % 7)
    LEFT JOIN #Holidays H
        ON H.HolidayDate = D.WorkDate
    WHERE S.IsWorkingDay = 1
      AND H.HolidayDate IS NULL
    OPTION (MAXRECURSION 0);
END;
GO

/*Count Leave Days*/
CREATE OR ALTER PROCEDURE dbo.usp_CalculateLeaveDays
    @CompanyId BIGINT,
    @StartDate DATE,
    @EndDate DATE,
    @IsHalfDay BIT = 0,
    @EmployeeId BIGINT = NULL,
    @BranchId BIGINT = NULL
AS
BEGIN
    SET NOCOUNT ON;

    IF @CompanyId IS NULL OR @CompanyId <= 0
        THROW 50103, 'A valid CompanyId is required.', 1;

    IF @StartDate IS NULL OR @EndDate IS NULL OR @EndDate < @StartDate
        THROW 50104, 'The leave date range is invalid.', 1;

    DECLARE @WorkingDays INT;

    IF @EmployeeId IS NULL
    BEGIN
        CREATE TABLE #CountResult
        (
            WorkingDays INT NOT NULL
        );

        INSERT INTO #CountResult
        EXEC dbo.usp_CountWorkingDays
            @CompanyId = @CompanyId,
            @StartDate = @StartDate,
            @EndDate = @EndDate,
            @BranchId = @BranchId;

        SELECT @WorkingDays = WorkingDays
        FROM #CountResult;
    END
    ELSE
    BEGIN
        DECLARE
            @EmployeeCompanyId BIGINT,
            @EmployeeBranchId BIGINT,
            @CompanyState NVARCHAR(100),
            @ObservePublicHolidays BIT;

        CREATE TABLE #Pattern
        (
            EmployeeId BIGINT,
            CompanyId BIGINT,
            BranchId BIGINT NULL,
            DepartmentId BIGINT NULL,
            ShiftId BIGINT NULL,
            Source NVARCHAR(30),
            DayOfWeek INT,
            IsWorkingDay BIT,
            WorkingHours DECIMAL(5,2),
            StartTime TIME(0) NULL,
            EndTime TIME(0) NULL,
            ObservePublicHolidays BIT,
            RestDayDeductionDays DECIMAL(4,2),
            HolidayDeductionDays DECIMAL(4,2)
        );

        INSERT INTO #Pattern
        EXEC dbo.usp_GetEmployeeWorkPattern
            @EmployeeId = @EmployeeId;

        SELECT TOP (1)
            @EmployeeCompanyId = CompanyId,
            @EmployeeBranchId = BranchId,
            @ObservePublicHolidays = ObservePublicHolidays
        FROM #Pattern;

        IF @EmployeeCompanyId <> @CompanyId
            THROW 50105, 'The employee does not belong to the specified company.', 1;

        SELECT @CompanyState = State
        FROM dbo.Companies
        WHERE Id = @CompanyId;

        CREATE TABLE #EmployeeHolidays
        (
            HolidayDate DATE NOT NULL PRIMARY KEY
        );

        IF @ObservePublicHolidays = 1
        BEGIN
            INSERT INTO #EmployeeHolidays (HolidayDate)
            EXEC dbo.usp_GetPublicHolidayDates
                @CompanyId = @CompanyId,
                @BranchId = @EmployeeBranchId,
                @CompanyState = @CompanyState,
                @StartDate = @StartDate,
                @EndDate = @EndDate;
        END;

        ;WITH Dates AS
        (
            SELECT @StartDate AS WorkDate

            UNION ALL

            SELECT DATEADD(DAY, 1, WorkDate)
            FROM Dates
            WHERE WorkDate < @EndDate
        )
        SELECT
            @WorkingDays = COUNT(*)
        FROM Dates D
        INNER JOIN #Pattern P
            ON P.DayOfWeek =
                ((DATEDIFF(DAY, CONVERT(DATE, '19000107'), D.WorkDate) % 7 + 7) % 7)
        LEFT JOIN #EmployeeHolidays H
            ON H.HolidayDate = D.WorkDate
        WHERE P.IsWorkingDay = 1
          AND H.HolidayDate IS NULL
        OPTION (MAXRECURSION 0);
    END;

    IF @IsHalfDay = 1
    BEGIN
        IF @WorkingDays <> 1
            THROW 50106, 'Half-day leave must fall on exactly one working day.', 1;

        SELECT CAST(0.50 AS DECIMAL(18,2)) AS LeaveDays;
    END
    ELSE
    BEGIN
        SELECT CAST(ISNULL(@WorkingDays, 0) AS DECIMAL(18,2)) AS LeaveDays;
    END;
END;
GO

/*Count Unpaid Leave Deductions*/
CREATE OR ALTER PROCEDURE dbo.usp_CalculateUnpaidLeaveDeductionDays
    @EmployeeId BIGINT,
    @LeaveFrom DATE,
    @LeaveTo DATE,
    @PeriodStart DATE,
    @PeriodEnd DATE
AS
BEGIN
    SET NOCOUNT ON;

    IF @EmployeeId IS NULL OR @EmployeeId <= 0
        THROW 50107, 'A valid EmployeeId is required.', 1;

    IF @LeaveFrom IS NULL
       OR @LeaveTo IS NULL
       OR @LeaveTo < @LeaveFrom
       OR @PeriodStart IS NULL
       OR @PeriodEnd IS NULL
       OR @PeriodEnd < @PeriodStart
        THROW 50108, 'The unpaid-leave or payroll-period date range is invalid.', 1;

    DECLARE
        @CompanyId BIGINT,
        @BranchId BIGINT,
        @CompanyState NVARCHAR(100),
        @ObservePublicHolidays BIT;

    CREATE TABLE #Pattern
    (
        EmployeeId BIGINT,
        CompanyId BIGINT,
        BranchId BIGINT NULL,
        DepartmentId BIGINT NULL,
        ShiftId BIGINT NULL,
        Source NVARCHAR(30),
        DayOfWeek INT,
        IsWorkingDay BIT,
        WorkingHours DECIMAL(5,2),
        StartTime TIME(0) NULL,
        EndTime TIME(0) NULL,
        ObservePublicHolidays BIT,
        RestDayDeductionDays DECIMAL(4,2),
        HolidayDeductionDays DECIMAL(4,2)
    );

    INSERT INTO #Pattern
    EXEC dbo.usp_GetEmployeeWorkPattern
        @EmployeeId = @EmployeeId;

    SELECT TOP (1)
        @CompanyId = CompanyId,
        @BranchId = BranchId,
        @ObservePublicHolidays = ObservePublicHolidays
    FROM #Pattern;

    SELECT @CompanyState = State
    FROM dbo.Companies
    WHERE Id = @CompanyId;

    CREATE TABLE #Holidays
    (
        HolidayDate DATE NOT NULL PRIMARY KEY
    );

    IF @ObservePublicHolidays = 1
    BEGIN
        INSERT INTO #Holidays (HolidayDate)
        EXEC dbo.usp_GetPublicHolidayDates
            @CompanyId = @CompanyId,
            @BranchId = @BranchId,
            @CompanyState = @CompanyState,
            @StartDate = @LeaveFrom,
            @EndDate = @LeaveTo;
    END;

    CREATE TABLE #ClassifiedDays
    (
        WorkDate DATE NOT NULL PRIMARY KEY,
        DayType CHAR(1) NOT NULL
    );

    ;WITH Dates AS
    (
        SELECT @LeaveFrom AS WorkDate

        UNION ALL

        SELECT DATEADD(DAY, 1, WorkDate)
        FROM Dates
        WHERE WorkDate < @LeaveTo
    )
    INSERT INTO #ClassifiedDays (WorkDate, DayType)
    SELECT
        D.WorkDate,
        CASE
            -- Rest day takes priority over public holiday.
            WHEN P.IsWorkingDay = 0 THEN 'R'
            WHEN H.HolidayDate IS NOT NULL THEN 'H'
            ELSE 'W'
        END
    FROM Dates D
    INNER JOIN #Pattern P
        ON P.DayOfWeek =
            ((DATEDIFF(DAY, CONVERT(DATE, '19000107'), D.WorkDate) % 7 + 7) % 7)
    LEFT JOIN #Holidays H
        ON H.HolidayDate = D.WorkDate
    OPTION (MAXRECURSION 0);

    DECLARE
        @FirstWorkingDay DATE,
        @LastWorkingDay DATE,
        @WorkingDays DECIMAL(18,2) = 0,
        @RestDayEquivalent DECIMAL(18,2) = 0,
        @HolidayEquivalent DECIMAL(18,2) = 0,
        @TotalDeductionDays DECIMAL(18,2) = 0;

    SELECT
        @FirstWorkingDay = MIN(WorkDate),
        @LastWorkingDay = MAX(WorkDate)
    FROM #ClassifiedDays
    WHERE DayType = 'W';

    -- No working day exists in the complete leave interval.
    IF @FirstWorkingDay IS NULL
    BEGIN
        SELECT
            CAST(0 AS DECIMAL(18,2)) AS WorkingDays,
            CAST(0 AS DECIMAL(18,2)) AS RestDayEquivalent,
            CAST(0 AS DECIMAL(18,2)) AS HolidayEquivalent,
            CAST(0 AS DECIMAL(18,2)) AS DeductibleLeaveDays;

        RETURN;
    END;

    SELECT
        @WorkingDays =
            COALESCE(SUM(
                CASE WHEN C.DayType = 'W' THEN 1 ELSE 0 END
            ), 0),

        @RestDayEquivalent =
            COALESCE(SUM(
                CASE
                    WHEN C.DayType = 'R'
                    THEN P.RestDayDeductionDays
                    ELSE 0
                END
            ), 0),

        @HolidayEquivalent =
            COALESCE(SUM(
                CASE
                    WHEN C.DayType = 'H'
                    THEN P.HolidayDeductionDays
                    ELSE 0
                END
            ), 0)
    FROM #ClassifiedDays C
    CROSS JOIN
    (
        SELECT TOP (1)
            RestDayDeductionDays,
            HolidayDeductionDays
        FROM #Pattern
    ) P
    WHERE C.WorkDate BETWEEN @FirstWorkingDay AND @LastWorkingDay
      AND C.WorkDate BETWEEN @PeriodStart AND @PeriodEnd;

    SET @TotalDeductionDays =
        @WorkingDays + @RestDayEquivalent + @HolidayEquivalent;

    SELECT
        @WorkingDays AS WorkingDays,
        @RestDayEquivalent AS RestDayEquivalent,
        @HolidayEquivalent AS HolidayEquivalent,
        @TotalDeductionDays AS DeductibleLeaveDays;
END;
GO