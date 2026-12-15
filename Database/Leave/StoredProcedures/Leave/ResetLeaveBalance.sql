CREATE OR ALTER PROCEDURE dbo.usp_RecalculateEntitlements
@Year INT, @CompanyId BIGINT
AS
BEGIN
       SET NOCOUNT ON;
       SET XACT_ABORT ON;
       IF NOT EXISTS (SELECT 1
                      FROM   dbo.LeavePeriods
                      WHERE  CompanyId = @CompanyId
                             AND Label = @Year)
              THROW 50060, 'Leave year does not exist.', 1;
       BEGIN TRY
              BEGIN TRANSACTION;
              -- 1. Only the balances Ensure itself would regenerate (active employee, active leave type).
              IF OBJECT_ID('tempdb..#Before') IS NOT NULL
                     DROP TABLE #Before;
              SELECT LB.BalanceID,
                     LB.TotalDays
              INTO   #Before
              FROM   dbo.LeaveBalances AS LB
                     INNER JOIN
                     dbo.Employees AS E
                     ON E.id = LB.EmployeeID
                     INNER JOIN
                     dbo.LeaveTypes AS LT
                     ON LT.LeaveTypeID = LB.LeaveTypeID
              WHERE  LB.Year = @Year
                     AND E.company_id = @CompanyId
                     AND E.is_active = 1
                     AND E.deleted_at IS NULL
                     AND LT.IsActive = 1
                     AND (LT.CompanyId = @CompanyId
                          OR LT.CompanyId IS NULL);
              -- 2. Year-bound accruals. 'ONCE' (once per employment) does not depend on the leave year.
              IF OBJECT_ID('tempdb..#Stale') IS NOT NULL
                     DROP TABLE #Stale;
              SELECT   T.BalanceID,
                       SUM(T.AccruedDays) AS Days
              INTO     #Stale
              FROM     dbo.LeaveAccrualTransactions AS T
                       INNER JOIN
                       #Before AS B
                       ON B.BalanceID = T.BalanceID
              WHERE    T.AccrualPeriodKey <> 'ONCE'
              GROUP BY T.BalanceID;
              DELETE T
              FROM   dbo.LeaveAccrualTransactions AS T
                     INNER JOIN
                     #Before AS B
                     ON B.BalanceID = T.BalanceID
              WHERE  T.AccrualPeriodKey <> 'ONCE';
              -- 3a. Normal rows that had year-bound accruals: total = carried-in + what is left (ONCE).
              --     Ensure re-adds the rest. Rows with nothing stale (legacy balances) are left alone.
              UPDATE LB
              SET    LB.TotalDays = COALESCE (LB.CarriedForwardDays, 0) + COALESCE ((SELECT SUM(T.AccruedDays)
                                                                                     FROM   dbo.LeaveAccrualTransactions AS T
                                                                                     WHERE  T.BalanceID = LB.BalanceID), 0)
              FROM   dbo.LeaveBalances AS LB
                     INNER JOIN
                     #Before AS B
                     ON B.BalanceID = LB.BalanceID
              WHERE  LB.IsManuallyAdjusted = 0
                     AND EXISTS (SELECT 1
                                 FROM   #Stale AS S
                                 WHERE  S.BalanceID = LB.BalanceID);
              -- 3b. Manually adjusted rows: remove only the stale accruals, so the adjustment survives.
              UPDATE LB
              SET    LB.TotalDays = LB.TotalDays - COALESCE (S.Days, 0)
              FROM   dbo.LeaveBalances AS LB
                     INNER JOIN
                     #Before AS B
                     ON B.BalanceID = LB.BalanceID
                     LEFT OUTER JOIN
                     #Stale AS S
                     ON S.BalanceID = LB.BalanceID
              WHERE  LB.IsManuallyAdjusted = 1;
              -- 4. Rebuild accruals against the new LeavePeriods dates (adds them to TotalDays).
              --    @Quiet = 1 suppresses Ensure's summary result set.
              EXECUTE dbo.usp_EnsureLeaveBalances @Year = @Year, @CompanyId = @CompanyId, @Quiet = 1;
              -- 5. Ensure protects only non-manual rows from dropping below used days; do the same here.
              UPDATE LB
              SET    LB.TotalDays = COALESCE (LB.UsedDays, 0)
              FROM   dbo.LeaveBalances AS LB
                     INNER JOIN
                     #Before AS B
                     ON B.BalanceID = LB.BalanceID
              WHERE  LB.IsManuallyAdjusted = 1
                     AND LB.TotalDays < COALESCE (LB.UsedDays, 0);
              DECLARE @Changed AS INT = (SELECT COUNT(*)
                                         FROM   dbo.LeaveBalances AS LB
                                                INNER JOIN
                                                #Before AS B
                                                ON B.BalanceID = LB.BalanceID
                                         WHERE  LB.TotalDays <> B.TotalDays);
              COMMIT TRANSACTION;
              SELECT @Changed AS Value; -- "Value" so EF's SqlQuery<int> can read it
       END TRY
       BEGIN CATCH
              IF @@TRANCOUNT > 0
                     ROLLBACK;
              THROW;
       END CATCH
END