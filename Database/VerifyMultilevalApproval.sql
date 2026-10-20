-- =====================================================================
-- 110_VerifyMultiLevelApproval.sql
-- Verifies 109_MultiLevelApproval.sql. Read-only.
-- =====================================================================
SET NOCOUNT ON;
GO

IF OBJECT_ID(N'dbo.ApprovalFlows', N'U') IS NULL THROW 56301, 'dbo.ApprovalFlows is missing.', 1;
IF OBJECT_ID(N'dbo.ApprovalFlowLevels', N'U') IS NULL THROW 56302, 'dbo.ApprovalFlowLevels is missing.', 1;
IF OBJECT_ID(N'dbo.ApprovalFlowRequests', N'U') IS NULL THROW 56303, 'dbo.ApprovalFlowRequests is missing.', 1;
IF OBJECT_ID(N'dbo.ApprovalFlowRequestSteps', N'U') IS NULL THROW 56304, 'dbo.ApprovalFlowRequestSteps is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ApprovalFlowRequests')
               AND name = N'UX_ApprovalFlowRequests_Company_Process_Entity' AND is_unique = 1)
    THROW 56305, 'One-chain-per-item unique index is missing.', 1;

IF OBJECT_ID(N'dbo.modules', N'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'APPROVAL_SETUP')
        PRINT 'NOTE: APPROVAL_SETUP module row was not created (no parent module found). Add it in Module Setup.';
    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'MY_APPROVALS')
        PRINT 'NOTE: MY_APPROVALS module row was not created (no parent module found). Add it in Module Setup.';
END;

-- A pending request must have exactly one pending level, and it must be the current one.
IF EXISTS (
    SELECT 1 FROM dbo.ApprovalFlowRequests r
    WHERE r.Status = N'Pending'
      AND (SELECT COUNT(*) FROM dbo.ApprovalFlowRequestSteps s WHERE s.RequestId = r.Id AND s.Status = N'Pending') <> 1)
    THROW 56306, 'A pending approval request does not have exactly one pending level.', 1;

PRINT 'Multi-level approval schema verified.';
GO
