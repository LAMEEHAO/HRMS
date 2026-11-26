# HRMS encryption rehearsal

Use a disposable SQL Server database with synthetic payslips or an approved, access-restricted restore. Give it a different database name from the HRMS application database.

1. Set `ConnectionStrings__PayrollEncryptionTest` through your local secret store or environment and run `dotnet run -- --rehearse-payroll-encryption`. The command copies up to 500 payslips' basic salary, gross pay, total deductions and net pay to a session-scoped table as ciphertext. It reads the ciphertext back and compares the four decimal values. The temporary table disappears when the connection closes.
2. On a test restore, install an RSA certificate with its private key accessible to each HRMS instance. Set `DataProtection:CertificateThumbprint` or `DataProtection:CertificatePath` and supply the certificate password through the secret store if needed. Keep a recoverable copy of the certificate and private key outside SQL Server.
3. Point the HRMS connection at the test restore. With application processes stopped for the rehearsal, run `dotnet run -- --protect-data-protection-keys`. The command wraps existing unprotected key material and keeps the key IDs. Restart with the configured certificate and verify that previously encrypted fields still open for authorized users. A repeat run should report zero keys wrapped.

To test the application against staged ciphertext, use a disposable SQL Server database with an `HRMS_EncryptionTest_` name. Set `ASPNETCORE_ENVIRONMENT=EncryptionTest`, point both `ConnectionStrings__HRMS` and `ConnectionStrings__PayrollEncryptionTest` at that database, and configure the test certificate. Run `dotnet run --no-launch-profile -- --stage-payslip-encryption`. It protects the test key ring and backfills all decimal payslip fields into separate encrypted columns. Values and nulls are verified inside the SQL transaction before commit.

Start the test app with `PayrollEncryption__ProtectPayslips=true` to use the staged columns. Use this mode only on the disposable database and keep writers from the earlier version stopped. The new app writes the protected columns while the earlier version reads and writes the original columns. Reset the test database when comparing the two modes after a payroll run. The staging command can be repeated from a fresh restore. Running it again after protected test writes will copy the original values over the staged ones.

Wrapping the key ring does not replace a previously exposed data key. Before production cutover, issue a fresh protected key, re-encrypt existing protected values, and verify that the retired key is retained only for controlled recovery. Review old backups and replicas as well.

The payroll rehearsal tests storage and exact decimal round trips. The production cutover still needs application readers and writers, equivalent handling for SQL filters and reports, coverage of the remaining sensitive columns and exports, and backup and restore testing before the original columns can be retired.

## Live SQL Server file encryption

Use a production TDE certificate in `master` whose certificate and private key have been backed up to the organization's approved recovery storage. Verify that the backup can be restored by the database operator before creating the database encryption key. Coordinate the initial encryption scan with the operator of the shared SQL Server instance. First use of TDE also encrypts the instance's `tempdb`.

Run the following in the confirmed HRMS database with the production certificate name. The script requires a certificate backed up by SQL Server and rejects an existing database encryption key, which should be reviewed with its existing protector.

```sql
DECLARE @certificate sysname = N'<approved production TDE certificate>';
IF DB_ID() <= 4 OR OBJECT_ID(N'dbo.Payslips', N'U') IS NULL
    THROW 51000, 'Select the confirmed HRMS database.', 1;
IF NOT EXISTS (
    SELECT 1 FROM master.sys.certificates
    WHERE name = @certificate
      AND pvt_key_encryption_type_desc = N'ENCRYPTED_BY_MASTER_KEY'
      AND pvt_key_last_backup_date IS NOT NULL
)
    THROW 51001, 'A backed-up production certificate in master is required.', 1;
IF EXISTS (SELECT 1 FROM sys.dm_database_encryption_keys WHERE database_id = DB_ID())
    THROW 51002, 'Review the existing database encryption key before proceeding.', 1;

DECLARE @database sysname = DB_NAME();
DECLARE @createKey nvarchar(max) =
    N'CREATE DATABASE ENCRYPTION KEY WITH ALGORITHM = AES_256 ENCRYPTION BY SERVER CERTIFICATE '
    + QUOTENAME(@certificate) + N';';
EXEC sys.sp_executesql @createKey;

DECLARE @enable nvarchar(max) =
    N'ALTER DATABASE ' + QUOTENAME(@database) + N' SET ENCRYPTION ON;';
EXEC sys.sp_executesql @enable;

SELECT encryption_state, percent_complete, key_algorithm, key_length
FROM sys.dm_database_encryption_keys
WHERE database_id = DB_ID();
```

Verify the scan reaches state `3` and include the certificate backup in a database restore exercise. TDE protects the database files and encrypted backups. The field-level payroll cutover is still required to keep amounts unreadable in direct SQL queries.
