-- Replace the calculation procedure only. No balances are rebuilt by this migration.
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
