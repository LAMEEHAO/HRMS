/* ============================================================
   1. GET LEAVE ENTITLEMENT
   ============================================================ */
CREATE OR ALTER PROCEDURE dbo.usp_GetLeaveEntitlement
@EmployeeId BIGINT, @LeaveTypeId INT, @Year INT, @AsAtDate DATE=NULL
AS
BEGIN
       SET NOCOUNT ON;
       DECLARE @ServiceDate AS DATE, @CalculationDate AS DATE, @YearStart AS DATE, @YearEnd AS DATE, @CompletedYears AS INT, @DefaultDays AS DECIMAL (18, 2), @EntitlementDays AS DECIMAL (18, 2), @AccruedEntitlementDays AS DECIMAL (18, 2) = 0, @LeaveTypeCompanyId AS BIGINT, @EmployeeCompanyId AS BIGINT, @Category AS NVARCHAR (30), @AccrualMethod AS NVARCHAR (30), @AccrualSchedule AS NVARCHAR (30), @EntitlementBasis AS NVARCHAR (30), @IsPaid AS BIT, @AccrualDate AS DATE, @ProrationBasis AS NVARCHAR (30), @ProrationFixedDays AS INT;
       DECLARE @JobGradeId AS BIGINT;
       DECLARE @EmploymentTypeId AS BIGINT;
       DECLARE @IsFirstYearProrationEnabled AS BIT = 1;
       DECLARE @FirstYearProrationRounding AS NVARCHAR (30) = N'Exact';
       DECLARE @ProratedEntitlementDays AS DECIMAL (18, 2);
       DECLARE @EligibleCalendarDays AS INT;
       DECLARE @TotalCalendarDays AS INT;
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
              @ServiceDate = COALESCE (E.service_continuity_date, E.date_of_joining),
              @JobGradeId = E.job_grade_id,
              @EmploymentTypeId = E.employment_type_id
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
              @ProrationFixedDays = LT.ProrationFixedDays,
              @IsFirstYearProrationEnabled = LT.ProRateFirstYear,
              @FirstYearProrationRounding = LT.ProRateRounding
       FROM   dbo.LeaveTypes AS LT
       WHERE  LT.LeaveTypeID = @LeaveTypeId
              AND LT.IsActive = 1;
       IF @DefaultDays IS NULL
              THROW 50012, 'Leave type was not found or is inactive.', 1;
       IF @LeaveTypeCompanyId IS NOT NULL
          AND @LeaveTypeCompanyId <> @EmployeeCompanyId
              THROW 50013, 'Leave type does not belong to the employee company.', 1;
       ------------------------------------------------------------
       -- 3. Determine entitlement rule at the beginning
       --    of the requested leave year.
       ------------------------------------------------------------
       SET @CompletedYears = CASE WHEN @YearStart < @ServiceDate THEN 0 ELSE DATEDIFF(YEAR, @ServiceDate, @YearStart) - CASE WHEN DATEADD(YEAR, DATEDIFF(YEAR, @ServiceDate, @YearStart), @ServiceDate) > @YearStart THEN 1 ELSE 0 END END;
       SELECT   TOP (1) @EntitlementDays = R.EntitlementDays
       FROM     dbo.LeaveEntitlementCalculationRules AS R
       WHERE    R.LeaveTypeID = @LeaveTypeId
                AND R.IsActive = 1
                AND R.MinYearsOfService <= @CompletedYears
                AND (R.MaxYearsOfService IS NULL
                     OR @CompletedYears < R.MaxYearsOfService)
                AND (R.JobGradeId IS NULL
                     OR R.JobGradeId = @JobGradeId)
                AND (R.EmploymentTypeId IS NULL
                     OR R.EmploymentTypeId = @EmploymentTypeId)
       ORDER BY R.RulePriority DESC, CASE WHEN R.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN R.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, R.MinYearsOfService DESC, R.Id DESC;
       SET @EntitlementDays = COALESCE (@EntitlementDays, @DefaultDays);
       ------------------------------------------------------------
       -- 3A. Calculate first-year annual entitlement.
       -- Calendar-day basis, including the service date.
       ------------------------------------------------------------
       SET @ProratedEntitlementDays = @EntitlementDays;
       IF @IsFirstYearProrationEnabled = 1
          AND @ServiceDate >= @YearStart
          AND @ServiceDate <= @YearEnd
              BEGIN
                     SET @EligibleCalendarDays = DATEDIFF(DAY, @ServiceDate, @YearEnd) + 1;
                     SET @TotalCalendarDays = DATEDIFF(DAY, @YearStart, @YearEnd) + 1;
                     SET @ProratedEntitlementDays = @EntitlementDays * @EligibleCalendarDays / NULLIF (@TotalCalendarDays, 0);
                     SET @ProratedEntitlementDays = CASE @FirstYearProrationRounding WHEN N'NearestHalf' THEN ROUND(@ProratedEntitlementDays * 2, 0) / 2.0 WHEN N'Up' THEN CEILING(@ProratedEntitlementDays) WHEN N'Down' THEN FLOOR(@ProratedEntitlementDays) WHEN N'Nearest' THEN ROUND(@ProratedEntitlementDays, 0) ELSE @ProratedEntitlementDays END;
              END
       ------------------------------------------------------------
       -- 4. Calculate accrued entitlement.
       --
       -- Unpaid leave and None accrual method = zero.
       ------------------------------------------------------------
       IF @AccrualMethod <> 'None'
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
                                           FROM   Numbers AS N),
                                          MonthlyRules
                                   AS     (SELECT M.N,
                                                  M.AccrualDate,
                                                  SY.CompletedYears,
                                                  DATEADD(YEAR, SY.CompletedYears, @ServiceDate) AS TierEffectiveDate,
                                                  CAST (COALESCE (R.EntitlementDays, @DefaultDays) AS DECIMAL (18, 2)) AS AnnualEntitlement
                                           FROM   MonthlyEvents AS M
                                                  CROSS APPLY (SELECT DATEDIFF(YEAR, @ServiceDate, M.AccrualDate) - CASE WHEN DATEADD(YEAR, DATEDIFF(YEAR, @ServiceDate, M.AccrualDate), @ServiceDate) > M.AccrualDate THEN 1 ELSE 0 END AS CompletedYears) AS SY
                                                  OUTER APPLY (SELECT   TOP (1) ER.EntitlementDays
                                                               FROM     dbo.LeaveEntitlementCalculationRules AS ER
                                                               WHERE    ER.LeaveTypeID = @LeaveTypeId
                                                                        AND ER.IsActive = 1
                                                                        AND ER.MinYearsOfService <= SY.CompletedYears
                                                                        AND (ER.MaxYearsOfService IS NULL
                                                                             OR SY.CompletedYears < ER.MaxYearsOfService)
                                                                        AND (ER.JobGradeId IS NULL
                                                                             OR ER.JobGradeId = @JobGradeId)
                                                                        AND (ER.EmploymentTypeId IS NULL
                                                                             OR ER.EmploymentTypeId = @EmploymentTypeId)
                                                               ORDER BY ER.RulePriority DESC, CASE WHEN ER.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN ER.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, ER.MinYearsOfService DESC, ER.Id DESC) AS R),
                                          MonthlyAmounts
                                   AS     (SELECT AccrualDate,
                                                  ROUND(AnnualEntitlement * (DATEDIFF(MONTH, TierEffectiveDate, AccrualDate) + 1) / 12.0, 2) - ROUND(AnnualEntitlement * DATEDIFF(MONTH, TierEffectiveDate, AccrualDate) / 12.0, 2) AS AccruedDays
                                           FROM   MonthlyRules)
                                   SELECT @AccruedEntitlementDays = COALESCE (SUM(AccruedDays), 0)
                                   FROM   MonthlyAmounts
                                   WHERE  YEAR(AccrualDate) = @Year
                                          AND AccrualDate <= @CalculationDate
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
                                                        SET @AccruedEntitlementDays = @ProratedEntitlementDays;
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
                                                               SET @AccruedEntitlementDays = @ProratedEntitlementDays;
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
              @ProrationFixedDays AS ProrationFixedDays,
              @IsFirstYearProrationEnabled AS IsFirstYearProrationEnabled,
              @FirstYearProrationRounding AS FirstYearProrationRounding;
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
       DECLARE @PeriodCompanyId AS BIGINT = COALESCE (@CompanyId, (SELECT company_id
                                                                   FROM   dbo.Employees
                                                                   WHERE  id = @EmployeeId));
       DECLARE @YearStart AS DATE, @YearEnd AS DATE, @PrevLabel AS INT;
       SELECT @YearStart = StartDate,
              @YearEnd = EndDate
       FROM   dbo.LeavePeriods
       WHERE  CompanyId = @PeriodCompanyId
              AND Label = @Year;
       IF @YearStart IS NULL
              BEGIN
                     -- no leave year stored: calendar year, exactly as before
                     SET @YearStart = DATEFROMPARTS(@Year, 1, 1);
                     SET @YearEnd = DATEFROMPARTS(@Year, 12, 31);
              END
       -- the leave year that ended the day before this one starts
       SELECT @PrevLabel = Label
       FROM   dbo.LeavePeriods
       WHERE  CompanyId = @PeriodCompanyId
              AND EndDate = DATEADD(DAY, -1, @YearStart);
       SET @PrevLabel = COALESCE (@PrevLabel, @Year - 1);
       DECLARE @Today AS DATE = CAST (GETDATE() AS DATE);
       DECLARE @CutoffDate AS DATE = CASE WHEN @Today < @YearStart THEN DATEADD(DAY, -1, @YearStart) WHEN @Today > @YearEnd THEN @YearEnd ELSE @Today END;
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
                     IsManuallyAdjusted,
                     CarriedForwardDays,
                     ForfeitedDays
              )
              SELECT E.id,
                     LT.LeaveTypeID,
                     @Year,
                     CASE WHEN LT.IsPaid = 1 THEN COALESCE (CF.Carry, 0) ELSE 0 END,
                     0,
                     0,
                     CASE WHEN LT.IsPaid = 1 THEN COALESCE (CF.Carry, 0) ELSE 0 END,
                     CASE WHEN LT.IsPaid = 1 THEN COALESCE (CF.Forfeit, 0) ELSE 0 END
              FROM   dbo.Employees AS E
                     INNER JOIN
                     dbo.LeaveTypes AS LT
                     ON (LT.CompanyId = E.company_id
                         OR LT.CompanyId IS NULL)
                        AND LT.IsActive = 1
                     LEFT OUTER JOIN
                     dbo.fn_CarryForwardCalc(@PrevLabel, @PeriodCompanyId) AS CF
                     ON CF.EmployeeID = E.id
                        AND CF.LeaveTypeID = LT.LeaveTypeID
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
              -- Resolve the rule using service years at the beginning
              -- of the leave year and the employee's current dimensions.
              ------------------------------------------------------------
              IF OBJECT_ID('tempdb..#Candidates') IS NOT NULL
                     DROP TABLE #Candidates;
              SELECT LB.BalanceID,
                     E.id AS EmployeeID,
                     LT.LeaveTypeID,
                     SD.ServiceDate,
                     E.job_grade_id AS JobGradeId,
                     E.employment_type_id AS EmploymentTypeId,
                     LT.DefaultDays,
                     LT.AccrualMethod,
                     LT.EntitlementBasis,
                     LT.AccrualSchedule,
                     LT.ProRateFirstYear AS IsFirstYearProrationEnabled,
                     LT.ProRateRounding AS FirstYearProrationRounding,
                     CAST (COALESCE (R.EntitlementDays, LT.DefaultDays) AS DECIMAL (18, 2)) AS AnnualEntitlement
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
                     OUTER APPLY (SELECT   TOP (1) ER.EntitlementDays
                                  FROM     dbo.LeaveEntitlementCalculationRules AS ER
                                  WHERE    ER.LeaveTypeID = LT.LeaveTypeID
                                           AND ER.IsActive = 1
                                           AND ER.MinYearsOfService <= SY.CompletedYears
                                           AND (ER.MaxYearsOfService IS NULL
                                                OR SY.CompletedYears < ER.MaxYearsOfService)
                                           AND (ER.JobGradeId IS NULL
                                                OR ER.JobGradeId = E.job_grade_id)
                                           AND (ER.EmploymentTypeId IS NULL
                                                OR ER.EmploymentTypeId = E.employment_type_id)
                                  ORDER BY ER.RulePriority DESC, CASE WHEN ER.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN ER.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, ER.MinYearsOfService DESC, ER.Id DESC) AS R
              WHERE  LB.Year = @Year
                     AND E.is_active = 1
                     AND E.deleted_at IS NULL
                     AND LT.IsActive = 1
                     AND (LT.CompanyId = E.company_id
                          OR LT.CompanyId IS NULL)
                     AND (@EmployeeId IS NULL
                          OR E.id = @EmployeeId)
                     AND (@CompanyId IS NULL
                          OR E.company_id = @CompanyId)
                     AND SD.ServiceDate IS NOT NULL;
              DECLARE @MaxServiceYears AS INT;
              SELECT @MaxServiceYears = COALESCE (MAX(DATEDIFF(YEAR, ServiceDate, @YearEnd)), 0)
              FROM   #Candidates;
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
              );
              ------------------------------------------------------------
              -- 3A. Monthly + Annual.
              -- Each monthly anniversary uses the tier effective on
              -- that exact accrual date.
              -- Cumulative rounding restarts when the tier changes.
              ------------------------------------------------------------
              DECLARE @MaxMonths AS INT = (SELECT COALESCE (MAX(DATEDIFF(MONTH, ServiceDate, @CutoffDate)), 0)
                                           FROM   #Candidates
                                           WHERE  AccrualMethod = 'Monthly'
                                                  AND EntitlementBasis = 'Annual'
                                                  AND AccrualSchedule = 'EmploymentAnniversary');
              WITH Numbers
              AS   (SELECT 1 AS N
                    UNION ALL
                    SELECT N + 1
                    FROM   Numbers
                    WHERE  N < @MaxMonths),
                   MonthlyEvents
              AS   (SELECT C.BalanceID,
                           C.EmployeeID,
                           C.LeaveTypeID,
                           N.N AS AccrualNumber,
                           DATEADD(MONTH, N.N, C.ServiceDate) AS AccrualDate
                    FROM   #Candidates AS C
                           INNER JOIN
                           Numbers AS N
                           ON N.N <= DATEDIFF(MONTH, C.ServiceDate, @CutoffDate)
                    WHERE  C.AccrualMethod = 'Monthly'
                           AND C.EntitlementBasis = 'Annual'
                           AND C.AccrualSchedule = 'EmploymentAnniversary'),
                   TierEvents
              AS   (SELECT M.BalanceID,
                           M.EmployeeID,
                           M.LeaveTypeID,
                           M.AccrualDate,
                           DATEADD(YEAR, SY.CompletedYears, C.ServiceDate) AS TierEffectiveDate,
                           CAST (COALESCE (R.EntitlementDays, C.DefaultDays) AS DECIMAL (18, 2)) AS AnnualEntitlement
                    FROM   MonthlyEvents AS M
                           INNER JOIN
                           #Candidates AS C
                           ON C.BalanceID = M.BalanceID
                           CROSS APPLY (SELECT DATEDIFF(YEAR, C.ServiceDate, M.AccrualDate) - CASE WHEN DATEADD(YEAR, DATEDIFF(YEAR, C.ServiceDate, M.AccrualDate), C.ServiceDate) > M.AccrualDate THEN 1 ELSE 0 END AS CompletedYears) AS SY
                           OUTER APPLY (SELECT   TOP (1) ER.EntitlementDays
                                        FROM     dbo.LeaveEntitlementCalculationRules AS ER
                                        WHERE    ER.LeaveTypeID = M.LeaveTypeID
                                                 AND ER.IsActive = 1
                                                 AND ER.MinYearsOfService <= SY.CompletedYears
                                                 AND (ER.MaxYearsOfService IS NULL
                                                      OR SY.CompletedYears < ER.MaxYearsOfService)
                                                 AND (ER.JobGradeId IS NULL
                                                      OR ER.JobGradeId = C.JobGradeId)
                                                 AND (ER.EmploymentTypeId IS NULL
                                                      OR ER.EmploymentTypeId = C.EmploymentTypeId)
                                        ORDER BY ER.RulePriority DESC, CASE WHEN ER.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN ER.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, ER.MinYearsOfService DESC, ER.Id DESC) AS R),
                   MonthlyAmounts
              AS   (SELECT BalanceID,
                           EmployeeID,
                           LeaveTypeID,
                           AccrualDate,
                           ROUND(AnnualEntitlement * (DATEDIFF(MONTH, TierEffectiveDate, AccrualDate) + 1) / 12.0, 2) - ROUND(AnnualEntitlement * DATEDIFF(MONTH, TierEffectiveDate, AccrualDate) / 12.0, 2) AS AccruedDays
                    FROM   TierEvents)
              INSERT INTO #AccrualEvents (
                     BalanceID,
                     EmployeeID,
                     LeaveTypeID,
                     AccrualDate,
                     AccrualPeriodKey,
                     AccrualMethod,
                     AccruedDays
              )
              SELECT BalanceID, EmployeeID, LeaveTypeID, AccrualDate,
                     'MONTH-' + CONVERT (VARCHAR (10), AccrualDate, 23), 'Monthly', AccruedDays
              FROM MonthlyAmounts
              WHERE AccrualDate BETWEEN @YearStart AND @YearEnd AND AccrualDate <= @CutoffDate AND AccruedDays > 0
              OPTION (MAXRECURSION 0);

              INSERT INTO #AccrualEvents (BalanceID, EmployeeID, LeaveTypeID, AccrualDate, AccrualPeriodKey, AccrualMethod, AccruedDays)
              SELECT C.BalanceID,
                     C.EmployeeID,
                     C.LeaveTypeID,
                     CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END,
                     'ANNUAL-' + CONVERT (VARCHAR (4), @Year),
                     'Annually',
                     CAST (CASE WHEN C.IsFirstYearProrationEnabled = 1
                                     AND C.ServiceDate >= @YearStart
                                     AND C.ServiceDate <= @YearEnd THEN CASE C.FirstYearProrationRounding WHEN N'NearestHalf' THEN ROUND((C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6))) * 2, 0) / 2.0 WHEN N'Up' THEN CEILING(C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6))) WHEN N'Down' THEN FLOOR(C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6))) WHEN N'Nearest' THEN ROUND(C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 0) ELSE C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)) END ELSE C.AnnualEntitlement END AS DECIMAL (18, 2))
              FROM   #Candidates AS C
              WHERE  C.AccrualMethod = 'Annually'
                     AND C.EntitlementBasis = 'Annual'
                     AND C.AnnualEntitlement > 0
                     AND C.ServiceDate <= @CutoffDate
                     AND (CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END) <= @CutoffDate;
              ------------------------------------------------------------
              -- 3C. Upfront + Annual.
              -- Apply first-year proration only when enabled.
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
                     CAST (CASE WHEN C.IsFirstYearProrationEnabled = 1
                                     AND C.ServiceDate >= @YearStart
                                     AND C.ServiceDate <= @YearEnd THEN CASE C.FirstYearProrationRounding WHEN N'NearestHalf' THEN ROUND((C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6))) * 2, 0) / 2.0 WHEN N'Up' THEN CEILING(C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6))) WHEN N'Down' THEN FLOOR(C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6))) WHEN N'Nearest' THEN ROUND(C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 0) ELSE C.AnnualEntitlement * (DATEDIFF(DAY, C.ServiceDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)) END ELSE C.AnnualEntitlement END AS DECIMAL (18, 2))
              FROM   #Candidates AS C
              WHERE  C.AccrualMethod = 'Upfront'
                     AND C.EntitlementBasis = 'Annual'
                     AND C.AnnualEntitlement > 0
                     AND C.ServiceDate <= @CutoffDate
                     AND (CASE WHEN C.ServiceDate > @YearStart THEN C.ServiceDate ELSE @YearStart END) <= @CutoffDate;
              ------------------------------------------------------------
              -- 3C-1. Rule adjustments for Annually + Annual.
              -- Apply entitlement differences from the exact anniversary.
              ------------------------------------------------------------
              WITH Numbers
              AS   (SELECT 1 AS N
                    UNION ALL
                    SELECT N + 1
                    FROM   Numbers
                    WHERE  N < @MaxServiceYears),
                   Milestones
              AS   (SELECT C.BalanceID,
                           C.EmployeeID,
                           C.LeaveTypeID,
                           C.ServiceDate,
                           C.DefaultDays,
                           C.JobGradeId,
                           C.EmploymentTypeId,
                           N.N AS ServiceYear,
                           DATEADD(YEAR, N.N, C.ServiceDate) AS TierChangeDate
                    FROM   #Candidates AS C
                           INNER JOIN
                           Numbers AS N
                           ON N.N <= DATEDIFF(YEAR, C.ServiceDate, @CutoffDate)
                    WHERE  C.AccrualMethod = 'Annually'
                           AND C.EntitlementBasis = 'Annual'),
                   TierDifferences
              AS   (SELECT M.*,
                           CAST (COALESCE (OldRule.EntitlementDays, M.DefaultDays) AS DECIMAL (18, 2)) AS OldEntitlement,
                           CAST (COALESCE (NewRule.EntitlementDays, M.DefaultDays) AS DECIMAL (18, 2)) AS NewEntitlement
                    FROM   Milestones AS M
                           OUTER APPLY (SELECT   TOP (1) ER.EntitlementDays
                                        FROM     dbo.LeaveEntitlementCalculationRules AS ER
                                        WHERE    ER.LeaveTypeID = M.LeaveTypeID
                                                 AND ER.IsActive = 1
                                                 AND ER.MinYearsOfService <= M.ServiceYear - 1
                                                 AND (ER.MaxYearsOfService IS NULL
                                                      OR M.ServiceYear - 1 < ER.MaxYearsOfService)
                                                 AND (ER.JobGradeId IS NULL
                                                      OR ER.JobGradeId = M.JobGradeId)
                                                 AND (ER.EmploymentTypeId IS NULL
                                                      OR ER.EmploymentTypeId = M.EmploymentTypeId)
                                        ORDER BY ER.RulePriority DESC, CASE WHEN ER.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN ER.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, ER.MinYearsOfService DESC, ER.Id DESC) AS OldRule
                           OUTER APPLY (SELECT   TOP (1) ER.EntitlementDays
                                        FROM     dbo.LeaveEntitlementCalculationRules AS ER
                                        WHERE    ER.LeaveTypeID = M.LeaveTypeID
                                                 AND ER.IsActive = 1
                                                 AND ER.MinYearsOfService <= M.ServiceYear
                                                 AND (ER.MaxYearsOfService IS NULL
                                                      OR M.ServiceYear < ER.MaxYearsOfService)
                                                 AND (ER.JobGradeId IS NULL
                                                      OR ER.JobGradeId = M.JobGradeId)
                                                 AND (ER.EmploymentTypeId IS NULL
                                                      OR ER.EmploymentTypeId = M.EmploymentTypeId)
                                        ORDER BY ER.RulePriority DESC, CASE WHEN ER.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN ER.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, ER.MinYearsOfService DESC, ER.Id DESC) AS NewRule)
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
                     TierChangeDate,
                     'TIER-ANNUAL-' + CONVERT (CHAR (10), TierChangeDate, 23),
                     'Annually',
                     CAST (ROUND((NewEntitlement - OldEntitlement) * (DATEDIFF(DAY, TierChangeDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 2) AS DECIMAL (18, 2))
              FROM   TierDifferences
              WHERE  TierChangeDate > @YearStart
                     AND TierChangeDate <= @CutoffDate
                     AND TierChangeDate <= @YearEnd
                     AND NewEntitlement <> OldEntitlement
              OPTION (MAXRECURSION 0);
              ------------------------------------------------------------
              -- 3C-2. Rule adjustments for Upfront + Annual.
              -- Apply entitlement differences from the exact anniversary.
              ------------------------------------------------------------
              WITH Numbers
              AS   (SELECT 1 AS N
                    UNION ALL
                    SELECT N + 1
                    FROM   Numbers
                    WHERE  N < @MaxServiceYears),
                   Milestones
              AS   (SELECT C.BalanceID,
                           C.EmployeeID,
                           C.LeaveTypeID,
                           C.ServiceDate,
                           C.DefaultDays,
                           C.JobGradeId,
                           C.EmploymentTypeId,
                           N.N AS ServiceYear,
                           DATEADD(YEAR, N.N, C.ServiceDate) AS TierChangeDate
                    FROM   #Candidates AS C
                           INNER JOIN
                           Numbers AS N
                           ON N.N <= DATEDIFF(YEAR, C.ServiceDate, @CutoffDate)
                    WHERE  C.AccrualMethod = 'Upfront'
                           AND C.EntitlementBasis = 'Annual'),
                   TierDifferences
              AS   (SELECT M.*,
                           CAST (COALESCE (OldRule.EntitlementDays, M.DefaultDays) AS DECIMAL (18, 2)) AS OldEntitlement,
                           CAST (COALESCE (NewRule.EntitlementDays, M.DefaultDays) AS DECIMAL (18, 2)) AS NewEntitlement
                    FROM   Milestones AS M
                           OUTER APPLY (SELECT   TOP (1) ER.EntitlementDays
                                        FROM     dbo.LeaveEntitlementCalculationRules AS ER
                                        WHERE    ER.LeaveTypeID = M.LeaveTypeID
                                                 AND ER.IsActive = 1
                                                 AND ER.MinYearsOfService <= M.ServiceYear - 1
                                                 AND (ER.MaxYearsOfService IS NULL
                                                      OR M.ServiceYear - 1 < ER.MaxYearsOfService)
                                                 AND (ER.JobGradeId IS NULL
                                                      OR ER.JobGradeId = M.JobGradeId)
                                                 AND (ER.EmploymentTypeId IS NULL
                                                      OR ER.EmploymentTypeId = M.EmploymentTypeId)
                                        ORDER BY ER.RulePriority DESC, CASE WHEN ER.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN ER.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, ER.MinYearsOfService DESC, ER.Id DESC) AS OldRule
                           OUTER APPLY (SELECT   TOP (1) ER.EntitlementDays
                                        FROM     dbo.LeaveEntitlementCalculationRules AS ER
                                        WHERE    ER.LeaveTypeID = M.LeaveTypeID
                                                 AND ER.IsActive = 1
                                                 AND ER.MinYearsOfService <= M.ServiceYear
                                                 AND (ER.MaxYearsOfService IS NULL
                                                      OR M.ServiceYear < ER.MaxYearsOfService)
                                                 AND (ER.JobGradeId IS NULL
                                                      OR ER.JobGradeId = M.JobGradeId)
                                                 AND (ER.EmploymentTypeId IS NULL
                                                      OR ER.EmploymentTypeId = M.EmploymentTypeId)
                                        ORDER BY ER.RulePriority DESC, CASE WHEN ER.JobGradeId IS NOT NULL THEN 1 ELSE 0 END DESC, CASE WHEN ER.EmploymentTypeId IS NOT NULL THEN 1 ELSE 0 END DESC, ER.MinYearsOfService DESC, ER.Id DESC) AS NewRule)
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
                     TierChangeDate,
                     'TIER-UPFRONT-' + CONVERT (CHAR (10), TierChangeDate, 23),
                     'Upfront',
                     CAST (ROUND((NewEntitlement - OldEntitlement) * (DATEDIFF(DAY, TierChangeDate, @YearEnd) + 1) / CAST (DATEDIFF(DAY, @YearStart, @YearEnd) + 1 AS DECIMAL (18, 6)), 2) AS DECIMAL (18, 2))
              FROM   TierDifferences
              WHERE  TierChangeDate > @YearStart
                     AND TierChangeDate <= @CutoffDate
                     AND TierChangeDate <= @YearEnd
                     AND NewEntitlement <> OldEntitlement
              OPTION (MAXRECURSION 0);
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
              -- 6. Protect leave balances from falling below
              --    the number of days already used.
              ------------------------------------------------------------
              UPDATE LB
              SET    LB.TotalDays = COALESCE (LB.UsedDays, 0)
              FROM   dbo.LeaveBalances AS LB
                     INNER JOIN
                     dbo.LeaveTypes AS LT
                     ON LT.LeaveTypeID = LB.LeaveTypeID
              WHERE  LB.Year = @Year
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
                LT.ProrationFixedDays,
                LB.CarriedForwardDays,
                LB.ForfeitedDays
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
                             AND (LT.CompanyId = @EmployeeCompanyId
                                  OR LT.CompanyId IS NULL))
              THROW 50045, 'Leave type was not found or does not belong to the employee company.', 1;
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


GO
CREATE OR ALTER PROCEDURE dbo.usp_RecalculateCarryForward
@Year INT, @CompanyId BIGINT, @EmployeeId BIGINT=NULL
AS
BEGIN
       SET NOCOUNT ON;
       SET XACT_ABORT ON;
       DECLARE @YearStart AS DATE, @PrevLabel AS INT;
       SELECT @YearStart = StartDate
       FROM   dbo.LeavePeriods
       WHERE  CompanyId = @CompanyId
              AND Label = @Year;
       IF @YearStart IS NULL
              SET @YearStart = DATEFROMPARTS(@Year, 1, 1);
       SELECT @PrevLabel = Label
       FROM   dbo.LeavePeriods
       WHERE  CompanyId = @CompanyId
              AND EndDate = DATEADD(DAY, -1, @YearStart);
       SET @PrevLabel = COALESCE (@PrevLabel, @Year - 1);
       WITH Calc
       AS   (SELECT LB.BalanceID,
                    LB.TotalDays AS OldTotal,
                    totals.NewTotal,
                    LB.CarriedForwardDays AS OldCarry,
                    LB.ForfeitedDays AS OldForfeit,
                    COALESCE (CF.Carry, 0) AS NewCarry,
                    COALESCE (CF.Forfeit, 0) AS NewForfeit
             FROM   dbo.LeaveBalances AS LB
                    INNER JOIN
                    dbo.Employees AS E
                    ON E.id = LB.EmployeeID
                       AND E.company_id = @CompanyId
                    INNER JOIN
                    dbo.LeaveTypes AS LT
                    ON LT.LeaveTypeID = LB.LeaveTypeID
                       AND (LT.CompanyId = @CompanyId
                            OR LT.CompanyId IS NULL)
                    LEFT OUTER JOIN
                    dbo.fn_CarryForwardCalc(@PrevLabel, @CompanyId) AS CF
                    ON CF.EmployeeID = E.id
                       AND CF.LeaveTypeID = LT.LeaveTypeID
                       AND LT.IsPaid = 1
                    OUTER APPLY (SELECT SUM(T.AccruedDays) AS Days
                                 FROM dbo.LeaveAccrualTransactions AS T
                                 WHERE T.BalanceID = LB.BalanceID) AS Accrued
                    CROSS APPLY (VALUES (
                        COALESCE(Accrued.Days, LB.TotalDays - LB.CarriedForwardDays)
                        + COALESCE(CF.Carry, 0))) AS entitlement(Days)
                    CROSS APPLY (VALUES (
                        CASE WHEN entitlement.Days < LB.UsedDays THEN LB.UsedDays
                             ELSE entitlement.Days END)) AS totals(NewTotal)
             WHERE  LB.Year = @Year
                    AND (@EmployeeId IS NULL
                         OR E.id = @EmployeeId)
                    AND LB.CarriedForwardDays IS NOT NULL
                    AND LB.IsManuallyAdjusted = 0
                    AND LT.IsPaid = 1
                    AND E.is_active = 1 AND E.deleted_at IS NULL)
       UPDATE LB
       SET    LB.TotalDays          = C.NewTotal,
              LB.CarriedForwardDays = C.NewCarry,
              LB.ForfeitedDays      = C.NewForfeit
       FROM   dbo.LeaveBalances AS LB
              INNER JOIN
              Calc AS C
              ON C.BalanceID = LB.BalanceID
       WHERE  C.NewCarry <> C.OldCarry
              OR C.NewForfeit <> COALESCE (C.OldForfeit, -1)
              OR C.NewTotal <> C.OldTotal;
       SELECT @@ROWCOUNT AS Updated;
END
