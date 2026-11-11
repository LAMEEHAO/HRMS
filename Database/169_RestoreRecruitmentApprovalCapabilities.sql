/* Migration 169: restore capabilities still consumed by recruitment authorization.
   Migration 165 hid Approve on these modules, but interview coordinator checks,
   HR reviewer eligibility and specific-user offer approvers still require it.
   This restores capability metadata only. No saved permission is granted. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56900, 'Use HRMS or an isolated HRMS_Tests database.', 1;
IF ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'ApproveRecruitmentCapabilityRepair')),0) <> 1
    THROW 56901, 'Explicit approval is required for recruitment capability repair.', 1;
BEGIN TRANSACTION;
UPDATE dbo.modules
SET supports_approve=1, updated_at=SYSUTCDATETIME()
WHERE module_code IN ('RECRUITMENT_REQUISITIONS','RECRUITMENT_INTERVIEWS','RECRUITMENT_OFFERS')
  AND supports_approve=0;
COMMIT TRANSACTION;
