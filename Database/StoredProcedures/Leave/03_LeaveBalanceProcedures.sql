CREATE OR ALTER PROCEDURE dbo.usp_GetLeaveEntitlement
    @EmployeeId BIGINT,
    @LeaveTypeId INT,
    @Year INT
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE
        @ServiceDate DATE,
        @AsAtDate DATE,
        @CompletedYears INT,
        @DefaultDays DECIMAL(18,2),
        @EntitlementDays DECIMAL(18,2),
        @LeaveTypeCompanyId BIGINT,
        @EmployeeCompanyId BIGINT;

    -- Validate leave year.
    IF @Year < 1900 OR @Year > 9999
        THROW 50010, 'Invalid leave year.', 1;

    SET @AsAtDate = DATEFROMPARTS(@Year, 1, 1);

    -- Get employee service information.
    SELECT
        @EmployeeCompanyId = E.company_id,
        @ServiceDate = COALESCE(
            E.service_continuity_date,
            E.date_of_joining
        )
    FROM dbo.Employees E
    WHERE E.id = @EmployeeId
      AND E.deleted_at IS NULL
      AND E.is_active = 1;

    IF @ServiceDate IS NULL
        THROW 50011, 'Employee was not found, inactive, or has no valid service date.', 1;

    -- Get leave type information.
    SELECT
        @DefaultDays = LT.DefaultDays,
        @LeaveTypeCompanyId = LT.CompanyId
    FROM dbo.LeaveTypes LT
    WHERE LT.LeaveTypeID = @LeaveTypeId
      AND LT.IsActive = 1;

    IF @DefaultDays IS NULL
        THROW 50012, 'Leave type was not found or is inactive.', 1;

    -- Ensure the leave type belongs to the employee's company,
    -- or is a shared leave type with CompanyId NULL.
    IF @LeaveTypeCompanyId IS NOT NULL
       AND @LeaveTypeCompanyId <> @EmployeeCompanyId
        THROW 50013, 'Leave type does not belong to the employee company.', 1;

    -- Calculate completed years of service as at 1 January.
    SET @CompletedYears =
        CASE
            WHEN @AsAtDate < @ServiceDate THEN 0
            ELSE DATEDIFF(YEAR, @ServiceDate, @AsAtDate)
                 - CASE
                     WHEN DATEADD(
                         YEAR,
                         DATEDIFF(YEAR, @ServiceDate, @AsAtDate),
                         @ServiceDate
                     ) > @AsAtDate THEN 1
                     ELSE 0
                   END
        END;

    -- Select the highest matching entitlement tier.
    SELECT TOP (1)
        @EntitlementDays = T.Days
    FROM dbo.LeaveEntitlementTiers T
    WHERE T.LeaveTypeID = @LeaveTypeId
      AND T.MinYearsOfService <= @CompletedYears
    ORDER BY T.MinYearsOfService DESC;

    -- Fall back to the leave type default.
    SET @EntitlementDays = COALESCE(
        @EntitlementDays,
        @DefaultDays
    );

    SELECT
        @EmployeeId AS EmployeeId,
        @LeaveTypeId AS LeaveTypeId,
        @Year AS LeaveYear,
        @ServiceDate AS ServiceDate,
        @AsAtDate AS ServiceCalculationDate,
        @CompletedYears AS CompletedYearsOfService,
        @EntitlementDays AS EntitlementDays;
END;
GO



CREATE OR ALTER PROCEDURE dbo.usp_EnsureLeaveBalances
    @Year INT,
    @EmployeeId BIGINT = NULL,
    @CompanyId BIGINT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Year < 1900 OR @Year > 9999
        THROW 50020, 'Invalid leave year.', 1;

    IF @EmployeeId IS NULL AND @CompanyId IS NULL
        THROW 50022, 'Provide either an EmployeeId or CompanyId.', 1;

    DECLARE @AsAtDate DATE = DATEFROMPARTS(@Year, 1, 1);

    IF @EmployeeId IS NOT NULL
       AND NOT EXISTS
       (
           SELECT 1
           FROM dbo.Employees
           WHERE id = @EmployeeId
             AND is_active = 1
             AND deleted_at IS NULL
       )
        THROW 50021, 'Employee was not found or is inactive.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;

        ------------------------------------------------
        -- 1. Create missing employee leave balances.
        ------------------------------------------------

        INSERT INTO dbo.LeaveBalances
        (
            EmployeeID,
            LeaveTypeID,
            Year,
            TotalDays,
            UsedDays,
            IsManuallyAdjusted
        )
        SELECT
            E.id,
            LT.LeaveTypeID,
            @Year,

            -- Entitlement + eligible carry-forward.
            COALESCE(Tier.Days, LT.DefaultDays)
            +
            CASE
                WHEN LT.CarryForwardAllowed = 1
                THEN
                    CASE
                        WHEN COALESCE(PreviousBalance.TotalDays, 0)
                             - COALESCE(PreviousBalance.UsedDays, 0) > 0
                        THEN
                            CASE
                                WHEN COALESCE(PreviousBalance.TotalDays, 0)
                                     - COALESCE(PreviousBalance.UsedDays, 0)
                                     > LT.MaxCarryForwardDays
                                THEN LT.MaxCarryForwardDays
                                ELSE
                                    COALESCE(PreviousBalance.TotalDays, 0)
                                    - COALESCE(PreviousBalance.UsedDays, 0)
                            END
                        ELSE 0
                    END
                ELSE 0
            END,

            0,
            0

        FROM dbo.Employees E

        INNER JOIN dbo.LeaveTypes LT
            ON (LT.CompanyId = E.company_id OR LT.CompanyId IS NULL)
           AND LT.IsActive = 1

        OUTER APPLY
        (
            SELECT
                COALESCE(
                    E.service_continuity_date,
                    E.date_of_joining
                ) AS ServiceDate
        ) SD

        OUTER APPLY
        (
            SELECT
                CASE
                    WHEN @AsAtDate < SD.ServiceDate THEN 0
                    ELSE
                        DATEDIFF(YEAR, SD.ServiceDate, @AsAtDate)
                        -
                        CASE
                            WHEN DATEADD(
                                YEAR,
                                DATEDIFF(YEAR, SD.ServiceDate, @AsAtDate),
                                SD.ServiceDate
                            ) > @AsAtDate
                            THEN 1
                            ELSE 0
                        END
                END AS CompletedYears
        ) SY

        OUTER APPLY
        (
            SELECT TOP (1)
                T.Days
            FROM dbo.LeaveEntitlementTiers T
            WHERE T.LeaveTypeID = LT.LeaveTypeID
              AND T.MinYearsOfService <= SY.CompletedYears
            ORDER BY
                T.MinYearsOfService DESC,
                T.Id DESC
        ) Tier

        LEFT JOIN dbo.LeaveBalances PreviousBalance
            ON PreviousBalance.EmployeeID = E.id
           AND PreviousBalance.LeaveTypeID = LT.LeaveTypeID
           AND PreviousBalance.Year = @Year - 1

        WHERE E.is_active = 1
          AND E.deleted_at IS NULL
          AND (@EmployeeId IS NULL OR E.id = @EmployeeId)
          AND (@CompanyId IS NULL OR E.company_id = @CompanyId)
          
          -- Only create balances that do not already exist.
          AND NOT EXISTS
          (
              SELECT 1
              FROM dbo.LeaveBalances LB WITH (UPDLOCK, HOLDLOCK)
              WHERE LB.EmployeeID = E.id
                AND LB.LeaveTypeID = LT.LeaveTypeID
                AND LB.Year = @Year
          );

        DECLARE @CreatedCount INT = @@ROWCOUNT;

        ------------------------------------------------
        -- 2. Protect paid leave balances from falling
        --    below the number of days already used.
        ------------------------------------------------

        UPDATE LB
        SET LB.TotalDays = COALESCE(LB.UsedDays, 0)
        FROM dbo.LeaveBalances LB
        INNER JOIN dbo.LeaveTypes LT
            ON LT.LeaveTypeID = LB.LeaveTypeID
        WHERE LB.Year = @Year
          AND LT.IsPaid = 1
          AND LB.IsManuallyAdjusted = 0
          AND LB.TotalDays < COALESCE(LB.UsedDays, 0)
          AND EXISTS
          (
              SELECT 1
              FROM dbo.Employees E
              WHERE E.id = LB.EmployeeID
                AND E.is_active = 1
                AND E.deleted_at IS NULL
                AND (@EmployeeId IS NULL OR E.id = @EmployeeId)
                AND (@CompanyId IS NULL OR E.company_id = @CompanyId)
          );

        DECLARE @UpdatedCount INT = @@ROWCOUNT;

        COMMIT TRANSACTION;

        ------------------------------------------------
        -- 3. Return execution summary.
        ------------------------------------------------

        SELECT
            @Year AS LeaveYear,
            @EmployeeId AS EmployeeId,
            @CreatedCount AS BalancesCreated,
            @UpdatedCount AS PaidBalancesProtected,
            'Success' AS Result;

    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;

        THROW;
    END CATCH;
END;
GO



CREATE OR ALTER PROCEDURE dbo.usp_GetLeaveBalances
    @EmployeeId BIGINT,
    @Year INT
AS
BEGIN
    SET NOCOUNT ON;

    IF @Year < 1900 OR @Year > 9999
        THROW 50030, 'Invalid leave year.', 1;

    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.Employees
        WHERE id = @EmployeeId
          AND deleted_at IS NULL
    )
        THROW 50031, 'Employee was not found.', 1;

    SELECT
        LB.BalanceID,
        LB.EmployeeID,
        LB.LeaveTypeID,
        LT.Name AS LeaveTypeName,
        LT.ColorCode,
        LT.IsPaid,
        LT.CarryForwardAllowed,
        LB.Year,
        LB.TotalDays,
        COALESCE(LB.UsedDays, 0) AS UsedDays,
        LB.TotalDays - COALESCE(LB.UsedDays, 0) AS RemainingDays,
        LB.IsManuallyAdjusted,
        LB.AdjustedBy,
        LB.AdjustedAt,
        LB.AdjustmentRemark,
        LT.IsActive AS LeaveTypeIsActive
    FROM dbo.LeaveBalances LB
    LEFT JOIN dbo.LeaveTypes LT
        ON LT.LeaveTypeID = LB.LeaveTypeID
    WHERE LB.EmployeeID = @EmployeeId
      AND LB.Year = @Year
    ORDER BY
        LT.Name,
        LB.LeaveTypeID;
END;
GO



CREATE OR ALTER PROCEDURE dbo.usp_AdjustLeaveBalance
    @EmployeeId BIGINT,
    @LeaveTypeId INT,
    @Year INT,
    @AdjustmentDays DECIMAL(18,2),
    @AdjustedBy NVARCHAR(450),
    @AdjustmentRemark NVARCHAR(500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Year < 1900 OR @Year > 9999
        THROW 50040, 'Invalid leave year.', 1;

    IF @AdjustmentDays = 0
        THROW 50041, 'Adjustment days cannot be zero.', 1;

    IF NULLIF(LTRIM(RTRIM(@AdjustedBy)), '') IS NULL
        THROW 50042, 'AdjustedBy is required.', 1;

    IF NULLIF(LTRIM(RTRIM(@AdjustmentRemark)), '') IS NULL
        THROW 50043, 'Adjustment remark is required.', 1;

    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.Employees
        WHERE id = @EmployeeId
          AND deleted_at IS NULL
    )
        THROW 50044, 'Employee was not found.', 1;

    IF NOT EXISTS
    (
        SELECT 1
        FROM dbo.LeaveTypes
        WHERE LeaveTypeID = @LeaveTypeId
          AND IsActive = 1
    )
        THROW 50045, 'Leave type was not found or is inactive.', 1;

    BEGIN TRY
        BEGIN TRANSACTION;

        DECLARE
            @BalanceID INT,
            @CurrentTotal DECIMAL(18,2),
            @UsedDays DECIMAL(18,2),
            @NewTotal DECIMAL(18,2);

        SELECT
            @BalanceID = LB.BalanceID,
            @CurrentTotal = LB.TotalDays,
            @UsedDays = COALESCE(LB.UsedDays, 0)
        FROM dbo.LeaveBalances LB WITH (UPDLOCK, HOLDLOCK)
        WHERE LB.EmployeeID = @EmployeeId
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
        SET
            TotalDays = @NewTotal,
            IsManuallyAdjusted = 1,
            AdjustedBy = @AdjustedBy,
            AdjustedAt = SYSDATETIME(),
            AdjustmentRemark = @AdjustmentRemark
        WHERE BalanceID = @BalanceID;

        COMMIT TRANSACTION;

        SELECT
            LB.BalanceID,
            LB.EmployeeID,
            LB.LeaveTypeID,
            LT.Name AS LeaveTypeName,
            LB.Year,
            LB.TotalDays,
            COALESCE(LB.UsedDays, 0) AS UsedDays,
            LB.TotalDays - COALESCE(LB.UsedDays, 0) AS RemainingDays,
            LB.IsManuallyAdjusted,
            LB.AdjustedBy,
            LB.AdjustedAt,
            LB.AdjustmentRemark
        FROM dbo.LeaveBalances LB
        LEFT JOIN dbo.LeaveTypes LT
            ON LT.LeaveTypeID = LB.LeaveTypeID
        WHERE LB.BalanceID = @BalanceID;

    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;

        THROW;
    END CATCH;
END;
GO
