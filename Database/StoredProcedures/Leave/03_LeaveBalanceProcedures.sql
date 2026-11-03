/* ============================================================
   1. GET LEAVE ENTITLEMENT
   ============================================================ */
CREATE OR ALTER PROCEDURE dbo.usp_GetLeaveEntitlement
@EmployeeId BIGINT, @LeaveTypeId INT, @Year INT, @AsAtDate DATE=NULL
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @ServiceDate AS DATE, @CalculationDate AS DATE, @YearStart AS DATE, @YearEnd AS DATE, @CompletedYears AS INT, @DefaultDays AS DECIMAL (18, 2), @EntitlementDays AS DECIMAL (18, 2), @AccruedEntitlementDays AS DECIMAL (18, 2) = 0, @LeaveTypeCompanyId AS BIGINT, @EmployeeCompanyId AS BIGINT, @Category AS NVARCHAR (30), @AccrualMethod AS NVARCHAR (30), @AccrualSchedule AS NVARCHAR (30), @EntitlementBasis AS NVARCHAR (30), @IsPaid AS BIT, @AccrualDate AS DATE, @ProrationBasis AS NVARCHAR (30), @ProrationFixedDays AS INT;
    IF @Year < 1900
       OR @Year > 9999
        THROW 50010, 'Invalid leave year.', 1;
    SET @YearStart = DATEFROMPARTS(@Year, 1, 1);
    SET @YearEnd = DATEFROMPARTS(@Year, 12, 31);
    SET @CalculationDate = COALESCE (@AsAtDate, @YearStart);
    IF YEAR(@CalculationDate) <> @Year
        THROW 50014, 'Calculation date must belong to the requested leave year.', 1;
    ------------------------------------------------------------
    -- 1. Get employee and service date.
    ------------------------------------------------------------
    SELECT @EmployeeCompanyId = E.company_id,
           @ServiceDate = COALESCE (E.service_continuity_date, E.date_of_joining)
    FROM   dbo.Employees AS E
    WHERE  E.id = @EmployeeId
           AND E.deleted_at IS NULL
           AND E.is_active = 1;
    IF @ServiceDate IS NULL
        THROW 50011, 'Employee was not found, inactive, or has no valid service date.', 1;
    ------------------------------------------------------------
    -- 2. Get leave type configuration.
    ------------------------------------------------------------
    SELECT @DefaultDays = LT.DefaultDays,
           @LeaveTypeCompanyId = LT.CompanyId,
           @Category = LT.Category,
           @AccrualMethod = LT.AccrualMethod,
           @AccrualSchedule = LT.AccrualSchedule,
           @EntitlementBasis = LT.EntitlementBasis,
           @IsPaid = LT.IsPaid,
           @ProrationBasis = LT.ProrationBasis,
           @ProrationFixedDays = LT.ProrationFixedDays
    FROM   dbo.LeaveTypes AS LT
    WHERE  LT.LeaveTypeID = @LeaveTypeId
           AND LT.IsActive = 1;
    IF @DefaultDays IS NULL
        THROW 50012, 'Leave type was not found or is inactive.', 1;
    IF @LeaveTypeCompanyId IS NOT NULL
       AND @LeaveTypeCompanyId <> @EmployeeCompanyId
        THROW 50013, 'Leave type does not belong to the employee company.', 1;
    ------------------------------------------------------------
    -- 3. Determine entitlement tier at the beginning
    --    of the requested leave year.
    ------------------------------------------------------------
    SET @CompletedYears = CASE WHEN @YearStart < @ServiceDate THEN 0 ELSE DATEDIFF(YEAR, @ServiceDate, @YearStart) - CASE WHEN DATEADD(YEAR, DATEDIFF(YEAR, @ServiceDate, @YearStart), @ServiceDate) > @YearStart THEN 1 ELSE 0 END END;
    SELECT   TOP (1) @EntitlementDays = T.Days
    FROM     dbo.LeaveEntitlementTiers AS T
    WHERE    T.LeaveTypeID = @LeaveTypeId
             AND T.MinYearsOfService <= @CompletedYears
    ORDER BY T.MinYearsOfService DESC, T.Id DESC;
    SET @EntitlementDays = COALESCE (@EntitlementDays, @DefaultDays);
    ------------------------------------------------------------
    -- 4. Calculate accrued entitlement.
    --
    -- Unpaid leave and None accrual method = zero.
    ------------------------------------------------------------
    IF @IsPaid = 1
       AND @AccrualMethod <> 'None'
       AND @ServiceDate <= @CalculationDate
        BEGIN
            --------------------------------------------------------
            -- 4A. Monthly + Annual.
            -- Credit on each employment anniversary.
            --------------------------------------------------------
            IF @AccrualMethod = 'Monthly'
               AND @EntitlementBasis = 'Annual'
               AND @AccrualSchedule = 'EmploymentAnniversary'
                BEGIN
                    WITH   Numbers
                    AS     (SELECT 1 AS N
                            UNION ALL
                            SELECT N + 1
                            FROM   Numbers
                            WHERE  N < DATEDIFF(MONTH, @ServiceDate, @CalculationDate)),
                           MonthlyEvents
                    AS     (SELECT N.N,
                                   DATEADD(MONTH, N.N, @ServiceDate) AS AccrualDate
                            FROM   Numbers AS N)
                    SELECT @AccruedEntitlementDays = COALESCE (SUM(ROUND(@EntitlementDays * M.N / 12.0, 2) - ROUND(@EntitlementDays * (M.N - 1) / 12.0, 2)), 0)
                    FROM   MonthlyEvents AS M
                    WHERE  YEAR(M.AccrualDate) = @Year
                           AND M.AccrualDate <= @CalculationDate
                    OPTION (MAXRECURSION 0);
                END
            ELSE
                --------------------------------------------------------
                -- 4B. Annually + Annual.
                --------------------------------------------------------
                IF @AccrualMethod = 'Annually'
                   AND @EntitlementBasis = 'Annual'
                    BEGIN
                        SET @AccrualDate = CASE WHEN @ServiceDate > @YearStart THEN @ServiceDate ELSE @YearStart END;
                        IF @CalculationDate >= @AccrualDate
                            BEGIN
                                SET @AccruedEntitlementDays = ROUND(@EntitlementDays * (DATEDIFF(DAY, @AccrualDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 2);
                            END
                    END
                ELSE
                    --------------------------------------------------------
                    -- 4C. Upfront + Annual.
                    --------------------------------------------------------
                    IF @AccrualMethod = 'Upfront'
                       AND @EntitlementBasis = 'Annual'
                        BEGIN
                            SET @AccrualDate = CASE WHEN @ServiceDate > @YearStart THEN @ServiceDate ELSE @YearStart END;
                            IF @CalculationDate >= @AccrualDate
                                BEGIN
                                    SET @AccruedEntitlementDays = ROUND(@EntitlementDays * (DATEDIFF(DAY, @AccrualDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 2);
                                END
                        END
                    ELSE
                        --------------------------------------------------------
                        -- 4D. Upfront + OncePerEmployment.
                        --------------------------------------------------------
                        IF @AccrualMethod = 'Upfront'
                           AND @EntitlementBasis = 'OncePerEmployment'
                            BEGIN
                                IF NOT EXISTS (SELECT 1
                                               FROM   dbo.LeaveAccrualTransactions AS T
                                               WHERE  T.EmployeeID = @EmployeeId
                                                      AND T.LeaveTypeID = @LeaveTypeId
                                                      AND T.AccrualPeriodKey = 'ONCE'
                                                      AND T.AccrualDate <= @CalculationDate)
                                    BEGIN
                                        SET @AccruedEntitlementDays = @EntitlementDays;
                                    END
                            END
        END
    ------------------------------------------------------------
    -- 5. Return entitlement information.
    ------------------------------------------------------------
    SELECT @EmployeeId AS EmployeeId,
           @LeaveTypeId AS LeaveTypeId,
           @Year AS LeaveYear,
           @ServiceDate AS ServiceDate,
           @CalculationDate AS ServiceCalculationDate,
           @CompletedYears AS CompletedYearsOfService,
           @EntitlementDays AS EntitlementDays,
           @AccruedEntitlementDays AS AccruedEntitlementDays,
           @IsPaid AS IsPaid,
           @Category AS Category,
           @AccrualMethod AS AccrualMethod,
           @AccrualSchedule AS AccrualSchedule,
           @EntitlementBasis AS EntitlementBasis,
           @ProrationBasis AS ProrationBasis,
           @ProrationFixedDays AS ProrationFixedDays;
END


GO
/* ============================================================
   2. ENSURE LEAVE BALANCES
   ============================================================ */
CREATE OR ALTER PROCEDURE dbo.usp_EnsureLeaveBalances
@Year INT, @EmployeeId BIGINT=NULL, @CompanyId BIGINT=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Year < 1900
       OR @Year > 9999
        THROW 50020, 'Invalid leave year.', 1;
    IF @EmployeeId IS NULL
       AND @CompanyId IS NULL
        THROW 50022, 'Provide either an EmployeeId or CompanyId.', 1;
    DECLARE @YearStart AS DATE = DATEFROMPARTS(@Year, 1, 1);
    DECLARE @YearEnd AS DATE = DATEFROMPARTS(@Year, 12, 31);
    DECLARE @Today AS DATE = CAST (GETDATE() AS DATE);
    DECLARE @CutoffDate AS DATE = CASE WHEN @Year > YEAR(@Today) THEN DATEADD(DAY, -1, @YearStart) WHEN @Year < YEAR(@Today) THEN @YearEnd ELSE @Today END;
    IF @EmployeeId IS NOT NULL
       AND NOT EXISTS (SELECT 1
                       FROM   dbo.Employees
                       WHERE  id = @EmployeeId
                              AND is_active = 1
                              AND deleted_at IS NULL
                              AND (@CompanyId IS NULL
                                   OR company_id = @CompanyId))
        BEGIN
            THROW 50021, 'Employee was not found or is inactive.', 1;
        END
    BEGIN TRY
        BEGIN TRANSACTION;
        ------------------------------------------------------------
        -- 1. Create missing paid leave balances.
        -- Initial balance contains eligible carry-forward only.
        ------------------------------------------------------------
        INSERT INTO dbo.LeaveBalances (
            EmployeeID,
            LeaveTypeID,
            Year,
            TotalDays,
            UsedDays,
            IsManuallyAdjusted
        )
        SELECT E.id,
               LT.LeaveTypeID,
               @Year,
               CASE WHEN LT.CarryForwardAllowed = 1 THEN CASE WHEN COALESCE (PreviousBalance.TotalDays, 0) - COALESCE (PreviousBalance.UsedDays, 0) <= 0 THEN 0 WHEN COALESCE (PreviousBalance.TotalDays, 0) - COALESCE (PreviousBalance.UsedDays, 0) > LT.MaxCarryForwardDays THEN LT.MaxCarryForwardDays ELSE COALESCE (PreviousBalance.TotalDays, 0) - COALESCE (PreviousBalance.UsedDays, 0) END ELSE 0 END,
               0,
               0
        FROM   dbo.Employees AS E
               INNER JOIN
               dbo.LeaveTypes AS LT
               ON (LT.CompanyId = E.company_id
                   OR LT.CompanyId IS NULL)
                  AND LT.IsActive = 1
                  AND LT.IsPaid = 1
               LEFT OUTER JOIN
               dbo.LeaveBalances AS PreviousBalance
               ON PreviousBalance.EmployeeID = E.id
                  AND PreviousBalance.LeaveTypeID = LT.LeaveTypeID
                  AND PreviousBalance.Year = @Year - 1
        WHERE  E.is_active = 1
               AND E.deleted_at IS NULL
               AND (@EmployeeId IS NULL
                    OR E.id = @EmployeeId)
               AND (@CompanyId IS NULL
                    OR E.company_id = @CompanyId)
               AND NOT EXISTS (SELECT 1
                               FROM   dbo.LeaveBalances AS LB WITH (UPDLOCK, HOLDLOCK)
                               WHERE  LB.EmployeeID = E.id
                                      AND LB.LeaveTypeID = LT.LeaveTypeID
                                      AND LB.Year = @Year);
        DECLARE @CreatedCount AS INT = @@ROWCOUNT;
        ------------------------------------------------------------
        -- 2. Build employee/leave-type entitlement candidates.
        -- Tiers are determined using completed service years
        -- at the beginning of the leave year.
        ------------------------------------------------------------
        IF OBJECT_ID('tempdb..#Candidates') IS NOT NULL
            DROP TABLE #Candidates;
        SELECT LB.BalanceID,
               E.id AS EmployeeID,
               LT.LeaveTypeID,
               SD.ServiceDate,
               LT.DefaultDays,
               LT.AccrualMethod,
               LT.EntitlementBasis,
               LT.AccrualSchedule,
               CAST (COALESCE (Tier.Days, LT.DefaultDays) AS DECIMAL (18, 2)) AS AnnualEntitlement
        INTO   #Candidates
        FROM   dbo.LeaveBalances AS LB
               INNER JOIN
               dbo.Employees AS E
               ON E.id = LB.EmployeeID
               INNER JOIN
               dbo.LeaveTypes AS LT
               ON LT.LeaveTypeID = LB.LeaveTypeID
               OUTER APPLY (SELECT COALESCE (E.service_continuity_date, E.date_of_joining) AS ServiceDate) AS SD
               OUTER APPLY (SELECT CASE WHEN SD.ServiceDate IS NULL
                                             OR @YearStart < SD.ServiceDate THEN 0 ELSE DATEDIFF(YEAR, SD.ServiceDate, @YearStart) - CASE WHEN DATEADD(YEAR, DATEDIFF(YEAR, SD.ServiceDate, @YearStart), SD.ServiceDate) > @YearStart THEN 1 ELSE 0 END END AS CompletedYears) AS SY
               OUTER APPLY (SELECT   TOP (1) T.Days
                            FROM     dbo.LeaveEntitlementTiers AS T
                            WHERE    T.LeaveTypeID = LT.LeaveTypeID
                                     AND T.MinYearsOfService <= SY.CompletedYears
                            ORDER BY T.MinYearsOfService DESC, T.Id DESC) AS Tier
        WHERE  LB.Year = @Year
               AND E.is_active = 1
               AND E.deleted_at IS NULL
               AND LT.IsActive = 1
               AND LT.IsPaid = 1
               AND (LT.CompanyId = E.company_id
                    OR LT.CompanyId IS NULL)
               AND (@EmployeeId IS NULL
                    OR E.id = @EmployeeId)
               AND (@CompanyId IS NULL
                    OR E.company_id = @CompanyId)
               AND SD.ServiceDate IS NOT NULL;
        ------------------------------------------------------------
        -- 3. Build accrual events that are due.
        ------------------------------------------------------------
        IF OBJECT_ID('tempdb..#AccrualEvents') IS NOT NULL
            DROP TABLE #AccrualEvents;
        CREATE TABLE #AccrualEvents (
            BalanceID        INT             NOT NULL,
            EmployeeID       BIGINT          NOT NULL,
            LeaveTypeID      INT             NOT NULL,
            AccrualDate      DATE            NOT NULL,
            AccrualPeriodKey NVARCHAR (50)   NOT NULL,
            AccrualMethod    NVARCHAR (30)   NOT NULL,
            AccruedDays      DECIMAL (18, 2) NOT NULL
        ); ------------------------------------------------------------
         -- 3A. Monthly + Annual.
         -- First credit is one month after service date.
         -- Later credits follow employment anniversaries.
         -- Cumulative rounding ensures 12 credits equal
         -- the annual entitlement.
         ------------------------------------------------------------
        WITH Numbers
        AS   (SELECT 1 AS N
              UNION ALL
              SELECT N + 1
              FROM   Numbers
              WHERE  N < 12000),
             MonthlyEvents
        AS   (SELECT C.BalanceID,
                     C.EmployeeID,
                     C.LeaveTypeID,
                     C.AnnualEntitlement,
                     N.N AS AccrualNumber,
                     DATEADD(MONTH, N.N, C.ServiceDate) AS AccrualDate
              FROM   #Candidates AS C
                     INNER JOIN
                     Numbers AS N
                     ON N.N <= DATEDIFF(MONTH, C.ServiceDate, @CutoffDate)
              WHERE  C.AccrualMethod = 'Monthly'
                     AND C.EntitlementBasis = 'Annual'
                     AND C.AccrualSchedule = 'EmploymentAnniversary'
                     AND C.AnnualEntitlement > 0)
        INSERT INTO #AccrualEvents (
            BalanceID,
            EmployeeID,
            LeaveTypeID,
            AccrualDate,
            AccrualPeriodKey,
            AccrualMethod,
            AccruedDays
        )
        SELECT BalanceID,
               EmployeeID,
               LeaveTypeID,
               AccrualDate,
               'MONTH-' + CONVERT (CHAR (10), AccrualDate, 23),
               'Monthly',
               CAST (ROUND(AnnualEntitlement * AccrualNumber / 12.0, 2) - ROUND(AnnualEntitlement * (AccrualNumber - 1) / 12.0, 2) AS DECIMAL (18, 2))
        FROM   MonthlyEvents
        WHERE  YEAR(AccrualDate) = @Year
               AND AccrualDate <= @CutoffDate
        OPTION (MAXRECURSION 0);
        ------------------------------------------------------------
        -- 3B. Annually + Annual.
        ------------------------------------------------------------
        INSERT INTO #AccrualEvents (
            BalanceID,
            EmployeeID,
            LeaveTypeID,
            AccrualDate,
            AccrualPeriodKey,
            AccrualMethod,
            AccruedDays
        )
        SELECT C.BalanceID,
               C.EmployeeID,
               C.LeaveTypeID,
               CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END,
               'ANNUAL-' + CONVERT (VARCHAR (4), @Year),
               'Annually',
               CAST (ROUND(C.AnnualEntitlement * (DATEDIFF(DAY, CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 2) AS DECIMAL (18, 2))
        FROM   #Candidates AS C
        WHERE  C.AccrualMethod = 'Annually'
               AND C.EntitlementBasis = 'Annual'
               AND C.AnnualEntitlement > 0
               AND C.ServiceDate <= @CutoffDate
               AND (CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END) <= @CutoffDate;
        ------------------------------------------------------------
        -- 3C. Upfront + Annual.
        ------------------------------------------------------------
        INSERT INTO #AccrualEvents (
            BalanceID,
            EmployeeID,
            LeaveTypeID,
            AccrualDate,
            AccrualPeriodKey,
            AccrualMethod,
            AccruedDays
        )
        SELECT C.BalanceID,
               C.EmployeeID,
               C.LeaveTypeID,
               CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END,
               'UPFRONT-' + CONVERT (VARCHAR (4), @Year),
               'Upfront',
               CAST (ROUND(C.AnnualEntitlement * (DATEDIFF(DAY, CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 2) AS DECIMAL (18, 2))
        FROM   #Candidates AS C
        WHERE  C.AccrualMethod = 'Upfront'
               AND C.EntitlementBasis = 'Annual'
               AND C.AnnualEntitlement > 0
               AND C.ServiceDate <= @CutoffDate
               AND (CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END) <= @CutoffDate;
        ------------------------------------------------------------
        -- 3D. Upfront + OncePerEmployment.
        ------------------------------------------------------------
        INSERT INTO #AccrualEvents (
            BalanceID,
            EmployeeID,
            LeaveTypeID,
            AccrualDate,
            AccrualPeriodKey,
            AccrualMethod,
            AccruedDays
        )
        SELECT C.BalanceID,
               C.EmployeeID,
               C.LeaveTypeID,
               C.ServiceDate,
               'ONCE',
               'Upfront',
               C.AnnualEntitlement
        FROM   #Candidates AS C
        WHERE  C.AccrualMethod = 'Upfront'
               AND C.EntitlementBasis = 'OncePerEmployment'
               AND C.AnnualEntitlement > 0
               AND C.ServiceDate <= @CutoffDate;
        ------------------------------------------------------------
        -- 4. Insert accrual transactions not already recorded.
        ------------------------------------------------------------
        DECLARE @AppliedAccruals TABLE (
            BalanceID   INT             NOT NULL,
            AccruedDays DECIMAL (18, 2) NOT NULL);
        INSERT INTO dbo.LeaveAccrualTransactions (
            BalanceID,
            EmployeeID,
            LeaveTypeID,
            LeaveYear,
            AccrualDate,
            AccrualPeriodKey,
            AccrualMethod,
            AccruedDays
        )
        OUTPUT inserted.BalanceID, inserted.AccruedDays INTO @AppliedAccruals (BalanceID, AccruedDays)
        SELECT A.BalanceID,
               A.EmployeeID,
               A.LeaveTypeID,
               @Year,
               A.AccrualDate,
               A.AccrualPeriodKey,
               A.AccrualMethod,
               A.AccruedDays
        FROM   #AccrualEvents AS A
        WHERE  A.AccruedDays > 0
               AND NOT EXISTS (SELECT 1
                               FROM   dbo.LeaveAccrualTransactions AS T WITH (UPDLOCK, HOLDLOCK)
                               WHERE  T.BalanceID = A.BalanceID
                                      AND T.AccrualPeriodKey = A.AccrualPeriodKey)
               AND (A.AccrualPeriodKey <> 'ONCE'
                    OR NOT EXISTS (SELECT 1
                                   FROM   dbo.LeaveAccrualTransactions AS T WITH (UPDLOCK, HOLDLOCK)
                                   WHERE  T.EmployeeID = A.EmployeeID
                                          AND T.LeaveTypeID = A.LeaveTypeID
                                          AND T.AccrualPeriodKey = 'ONCE')); ------------------------------------------------------------
         -- 5. Add newly inserted credits to balances.
         ------------------------------------------------------------
        WITH AccruedTotals
        AS   (SELECT   BalanceID,
                       SUM(AccruedDays) AS TotalAccrued
              FROM     @AppliedAccruals
              GROUP BY BalanceID)
        UPDATE LB
        SET    LB.TotalDays = COALESCE (LB.TotalDays, 0) + A.TotalAccrued
        FROM   dbo.LeaveBalances AS LB
               INNER JOIN
               AccruedTotals AS A
               ON A.BalanceID = LB.BalanceID;
        DECLARE @AccrualCount AS INT = (SELECT COUNT(*)
                                        FROM   @AppliedAccruals);
        DECLARE @AccruedDays AS DECIMAL (18, 2) = (SELECT COALESCE (SUM(AccruedDays), 0)
                                                   FROM   @AppliedAccruals);
        ------------------------------------------------------------
        -- 6. Protect paid leave balances from falling below
        --    the number of days already used.
        ------------------------------------------------------------
        UPDATE LB
        SET    LB.TotalDays = COALESCE (LB.UsedDays, 0)
        FROM   dbo.LeaveBalances AS LB
               INNER JOIN
               dbo.LeaveTypes AS LT
               ON LT.LeaveTypeID = LB.LeaveTypeID
        WHERE  LB.Year = @Year
               AND LT.IsPaid = 1
               AND LB.IsManuallyAdjusted = 0
               AND LB.TotalDays < COALESCE (LB.UsedDays, 0)
               AND EXISTS (SELECT 1
                           FROM   dbo.Employees AS E
                           WHERE  E.id = LB.EmployeeID
                                  AND E.is_active = 1
                                  AND E.deleted_at IS NULL
                                  AND (@EmployeeId IS NULL
                                       OR E.id = @EmployeeId)
                                  AND (@CompanyId IS NULL
                                       OR E.company_id = @CompanyId));
        DECLARE @UpdatedCount AS INT = @@ROWCOUNT;
        ------------------------------------------------------------
        -- 7. Commit and return execution summary.
        ------------------------------------------------------------
        COMMIT TRANSACTION;
        SELECT @Year AS LeaveYear,
               @EmployeeId AS EmployeeId,
               @CompanyId AS CompanyId,
               @CreatedCount AS BalancesCreated,
               @AccrualCount AS AccrualTransactionsCreated,
               @AccruedDays AS AccruedDaysAdded,
               @UpdatedCount AS PaidBalancesProtected,
               @CutoffDate AS AccrualCutoffDate,
               'Success' AS Result;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK;
        THROW;
    END CATCH
END


GO
/* ============================================================
   3. GET LEAVE BALANCES
   ============================================================ */
CREATE OR ALTER PROCEDURE dbo.usp_GetLeaveBalances
@EmployeeId BIGINT, @Year INT
AS
BEGIN
    SET NOCOUNT ON;
    IF @Year < 1900
       OR @Year > 9999
        THROW 50030, 'Invalid leave year.', 1;
    IF NOT EXISTS (SELECT 1
                   FROM   dbo.Employees
                   WHERE  id = @EmployeeId
                          AND deleted_at IS NULL)
        THROW 50031, 'Employee was not found.', 1;
    SELECT   LB.BalanceID,
             LB.EmployeeID,
             LB.LeaveTypeID,
             LT.Name AS LeaveTypeName,
             LT.ColorCode,
             LT.IsPaid,
             LT.CarryForwardAllowed,
             LT.MaxCarryForwardDays,
             LB.Year,
             LB.TotalDays,
             COALESCE (LB.UsedDays, 0) AS UsedDays,
             LB.TotalDays - COALESCE (LB.UsedDays, 0) AS RemainingDays,
             LB.IsManuallyAdjusted,
             LB.AdjustedBy,
             LB.AdjustedAt,
             LB.AdjustmentRemark,
             LT.IsActive AS LeaveTypeIsActive,
             LT.DefaultDays,
             LT.Category,
             LT.AccrualMethod,
             LT.AccrualSchedule,
             LT.EntitlementBasis,
             LT.ProrationBasis,
             LT.ProrationFixedDays
    FROM     dbo.LeaveBalances AS LB
             LEFT OUTER JOIN
             dbo.LeaveTypes AS LT
             ON LT.LeaveTypeID = LB.LeaveTypeID
    WHERE    LB.EmployeeID = @EmployeeId
             AND LB.Year = @Year
    ORDER BY LT.Name, LB.LeaveTypeID;
END


GO
/* ============================================================
   4. ADJUST LEAVE BALANCE
   ============================================================ */
CREATE OR ALTER PROCEDURE dbo.usp_AdjustLeaveBalance
@EmployeeId BIGINT, @LeaveTypeId INT, @Year INT, @AdjustmentDays DECIMAL (18, 2), @AdjustedBy NVARCHAR (450), @AdjustmentRemark NVARCHAR (500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Year < 1900
       OR @Year > 9999
        THROW 50040, 'Invalid leave year.', 1;
    IF @AdjustmentDays = 0
        THROW 50041, 'Adjustment days cannot be zero.', 1;
    IF NULLIF (LTRIM(RTRIM(@AdjustedBy)), '') IS NULL
        THROW 50042, 'AdjustedBy is required.', 1;
    IF NULLIF (LTRIM(RTRIM(@AdjustmentRemark)), '') IS NULL
        THROW 50043, 'Adjustment remark is required.', 1;
    DECLARE @EmployeeCompanyId AS BIGINT;
    SELECT @EmployeeCompanyId = E.company_id
    FROM   dbo.Employees AS E
    WHERE  E.id = @EmployeeId
           AND E.deleted_at IS NULL;
    IF @EmployeeCompanyId IS NULL
        THROW 50044, 'Employee was not found.', 1;
    IF NOT EXISTS (SELECT 1
                   FROM   dbo.LeaveTypes AS LT
                   WHERE  LT.LeaveTypeID = @LeaveTypeId
                          AND LT.IsActive = 1
                          AND LT.IsPaid = 1
                          AND (LT.CompanyId = @EmployeeCompanyId
                               OR LT.CompanyId IS NULL))
        THROW 50045, 'Paid leave type was not found or does not belong to the employee company.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @BalanceID AS INT, @CurrentTotal AS DECIMAL (18, 2), @UsedDays AS DECIMAL (18, 2), @NewTotal AS DECIMAL (18, 2);
        SELECT @BalanceID = LB.BalanceID,
               @CurrentTotal = LB.TotalDays,
               @UsedDays = COALESCE (LB.UsedDays, 0)
        FROM   dbo.LeaveBalances AS LB WITH (UPDLOCK, HOLDLOCK)
        WHERE  LB.EmployeeID = @EmployeeId
               AND LB.LeaveTypeID = @LeaveTypeId
               AND LB.Year = @Year;
        IF @BalanceID IS NULL
            THROW 50046, 'Leave balance does not exist. Ensure the employee leave balance first.', 1;
        SET @NewTotal = @CurrentTotal + @AdjustmentDays;
        IF @NewTotal < 0
            THROW 50047, 'Adjustment would result in a negative leave balance.', 1;
        IF @NewTotal < @UsedDays
            THROW 50048, 'Adjustment cannot reduce total days below days already used.', 1;
        UPDATE dbo.LeaveBalances
        SET    TotalDays          = @NewTotal,
               IsManuallyAdjusted = 1,
               AdjustedBy         = @AdjustedBy,
               AdjustedAt         = SYSDATETIME(),
               AdjustmentRemark   = @AdjustmentRemark
        WHERE  BalanceID = @BalanceID;
        COMMIT TRANSACTION;
        SELECT LB.BalanceID,
               LB.EmployeeID,
               LB.LeaveTypeID,
               LT.Name AS LeaveTypeName,
               LB.Year,
               LB.TotalDays,
               COALESCE (LB.UsedDays, 0) AS UsedDays,
               LB.TotalDays - COALESCE (LB.UsedDays, 0) AS RemainingDays,
               LB.IsManuallyAdjusted,
               LB.AdjustedBy,
               LB.AdjustedAt,
               LB.AdjustmentRemark
        FROM   dbo.LeaveBalances AS LB
               LEFT OUTER JOIN
               dbo.LeaveTypes AS LT
               ON LT.LeaveTypeID = LB.LeaveTypeID
        WHERE  LB.BalanceID = @BalanceID;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK;
        THROW;
    END CATCH
END