/* Verification for Interview One-Step User Group Approval Rule table and module registration */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55990, 'Expected HRMS or a disposable HRMS test database.', 1;

IF OBJECT_ID('dbo.interview_approval_rules', 'U') IS NULL
    THROW 55991, 'Table dbo.interview_approval_rules does not exist.', 1;

IF NOT EXISTS (
    SELECT 1 FROM dbo.modules m
    JOIN dbo.modules p ON p.id = m.parent_module_id
    WHERE m.route_slug = 'interview-approval-setup'
      AND p.module_code = 'RECRUITMENT_SETUP'
)
    THROW 55992, 'Module interview-approval-setup is not registered under RECRUITMENT_SETUP.', 1;

PRINT 'Verification SUCCESS: dbo.interview_approval_rules and module interview-approval-setup under RECRUITMENT_SETUP are in place.';
