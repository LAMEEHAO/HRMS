# Merged branch database setup

Stop HRMS apps and workers. Take and verify a COPY_ONLY backup. Execute these scripts on one connection under one outer transaction, with XACT_ABORT ON:

1. `EXEC sys.sp_set_session_context @key=N'ApproveMergedBranchSetup', @value=1;`
2. `Database/143_LeaveAccrualTransactions.sql` (existing prerequisite, idempotent).
3. `Database/179_MergedLeaveAccountingCompatibility.sql`.
4. `Database/StoredProcedures/Leave/03_LeaveBalanceProcedures.sql`.
5. `Database/AccountingV2.sql`.
6. `Database/180_VerifyMergedLeaveAccountingCompatibility.sql`.

Refresh all four leave procedure dependencies with `sys.sp_refreshsqlmodule` before committing. Roll back on any error. Restart only with the merged application.

179 retains existing entitlement tiers as fallback and normalizes the rule editor's code/name fields for calculation. It creates no employee, salary or balance records. Accounting rights are seeded only from existing company Purchase Orders grants; SMTP must be configured through secrets/environment before purchase-order email can be tested. No real outbound emails were sent during this merge.
