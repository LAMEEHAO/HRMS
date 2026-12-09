SET NOCOUNT ON;
SET XACT_ABORT ON;

-- Payroll can be installed separately from the core database.
IF COL_LENGTH('dbo.PayrollCarryOverItems', 'ClaimId') IS NULL
    RETURN;

EXEC sys.sp_executesql N'
BEGIN TRANSACTION;

IF EXISTS (SELECT ClaimId FROM dbo.PayrollCarryOverItems WITH (UPDLOCK, HOLDLOCK)
           WHERE ClaimId IS NOT NULL GROUP BY ClaimId HAVING COUNT(*) > 1)
    THROW 50001, ''Duplicate claim carry-overs must be reconciled before adding the unique index.'', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.PayrollCarryOverItems'')
               AND name = N''UX_PayrollCarryOverItems_ClaimId'')
    CREATE UNIQUE INDEX UX_PayrollCarryOverItems_ClaimId ON dbo.PayrollCarryOverItems (ClaimId)
        WHERE ClaimId IS NOT NULL;

COMMIT TRANSACTION;';
