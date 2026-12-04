/* Remove legacy EIS registration number columns (SOCSO = EIS per HR policy).
   Backfills encrypted_socso_no from encrypted_eis_no only where encrypted_socso_no IS NULL,
   then drops encrypted_eis_no from employee_statutory_profiles and applicant_statutory_info.
   Safe to re-run (idempotent). */
SET XACT_ABORT ON;
SET NOCOUNT ON;

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.employee_statutory_profiles', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.employee_statutory_profiles', N'encrypted_eis_no') IS NOT NULL
BEGIN
    EXEC(N'
        UPDATE dbo.employee_statutory_profiles
        SET encrypted_socso_no = encrypted_eis_no
        WHERE encrypted_socso_no IS NULL
          AND encrypted_eis_no IS NOT NULL;
    ');

    DECLARE @empDc sysname;
    SELECT @empDc = dc.name
    FROM sys.default_constraints dc
    INNER JOIN sys.columns c
        ON c.object_id = dc.parent_object_id
       AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID(N'dbo.employee_statutory_profiles')
      AND c.name = N'encrypted_eis_no';

    IF @empDc IS NOT NULL
    BEGIN
        DECLARE @dropEmpDc nvarchar(max) =
            N'ALTER TABLE dbo.employee_statutory_profiles DROP CONSTRAINT ' + QUOTENAME(@empDc) + N';';
        EXEC(@dropEmpDc);
    END;

    EXEC(N'ALTER TABLE dbo.employee_statutory_profiles DROP COLUMN encrypted_eis_no;');
END;

IF OBJECT_ID(N'dbo.applicant_statutory_info', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.applicant_statutory_info', N'encrypted_eis_no') IS NOT NULL
BEGIN
    EXEC(N'
        UPDATE dbo.applicant_statutory_info
        SET encrypted_socso_no = encrypted_eis_no
        WHERE encrypted_socso_no IS NULL
          AND encrypted_eis_no IS NOT NULL;
    ');

    DECLARE @appDc sysname;
    SELECT @appDc = dc.name
    FROM sys.default_constraints dc
    INNER JOIN sys.columns c
        ON c.object_id = dc.parent_object_id
       AND c.column_id = dc.parent_column_id
    WHERE dc.parent_object_id = OBJECT_ID(N'dbo.applicant_statutory_info')
      AND c.name = N'encrypted_eis_no';

    IF @appDc IS NOT NULL
    BEGIN
        DECLARE @dropAppDc nvarchar(max) =
            N'ALTER TABLE dbo.applicant_statutory_info DROP CONSTRAINT ' + QUOTENAME(@appDc) + N';';
        EXEC(@dropAppDc);
    END;

    EXEC(N'ALTER TABLE dbo.applicant_statutory_info DROP COLUMN encrypted_eis_no;');
END;

COMMIT TRANSACTION;
PRINT 'Removed encrypted_eis_no from statutory profile and applicant statutory tables.';
GO
