SET NOCOUNT ON;

IF COL_LENGTH(N'dbo.appraisal_review_versions', N'requires_release') IS NULL
    OR COL_LENGTH(N'dbo.appraisal_cycles', N'cycle_managers_json') IS NULL
    OR OBJECT_ID(N'dbo.appearance_preferences', N'U') IS NULL
    THROW 57210, 'KPI appraisal and company appearance prerequisites are incomplete.', 1;

IF NOT EXISTS (
    SELECT 1
    FROM dbo.modules AS guide
    JOIN dbo.modules AS section ON section.id = guide.parent_module_id
    JOIN dbo.modules AS audit ON audit.parent_module_id = section.id
    WHERE guide.module_code = 'CALCULATION_GUIDE' AND guide.is_active = 1 AND guide.deleted_at IS NULL
      AND section.module_code = 'APPRAISAL_HR_AUDIT'
      AND audit.module_code = 'APPRAISAL_AUDIT_TRAIL' AND audit.deleted_at IS NULL
      AND guide.sort_order < audit.sort_order
)
    THROW 57211, 'Calculation Guide must appear above Audit Trail under HR & Audit.', 1;

IF NOT EXISTS (
    SELECT 1 FROM dbo.module_actions AS action
    JOIN dbo.modules AS module ON module.id = action.module_id
    WHERE module.module_code = N'MY_PROFILE' AND module.workspace_scope = N'COMPANY'
      AND action.action_code = N'appearance.change' AND action.is_active = 1 AND action.deleted_at IS NULL
)
    THROW 57215, 'The company Change appearance action is missing.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.module_actions AS action
    JOIN dbo.modules AS module ON module.id = action.module_id
    WHERE action.action_code = N'theme.manage' AND action.is_active = 1 AND action.deleted_at IS NULL
      AND module.module_code IN (N'SYSTEM_PARAMETER_GLOBAL', N'SYSTEM_PARAMETER_SETUP')
)
    THROW 57212, 'The platform palette action is still active.', 1;

IF COL_LENGTH(N'dbo.FiscalYearSettings', N'CarryElectionEnabled') IS NULL
    OR COL_LENGTH(N'dbo.FiscalYearSettings', N'CarryElectionOpenDays') IS NULL
    OR COL_LENGTH(N'dbo.FiscalYearSettings', N'CarryDefaultChoice') IS NULL
    OR OBJECT_ID(N'dbo.LeaveCarryForwardElections', N'U') IS NULL
    OR NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.LeaveCarryForwardElections') AND is_unique = 1 AND is_primary_key = 0
    )
    THROW 57213, 'Leave carry-forward elections are incomplete.', 1;

IF OBJECT_ID(N'dbo.LeaveEntitlementCalculationRules', N'V') IS NULL
    OR COALESCE(OBJECT_DEFINITION(OBJECT_ID(N'dbo.LeaveEntitlementCalculationRules')), N'') NOT LIKE '%LeaveEntitlementTiers%'
    OR COALESCE(OBJECT_DEFINITION(OBJECT_ID(N'dbo.fn_CarryForwardCalc')), N'') NOT LIKE '%LeaveCarryForwardElections%'
    OR COALESCE(OBJECT_DEFINITION(OBJECT_ID(N'dbo.usp_EnsureLeaveBalances')), N'') NOT LIKE '%fn_CarryForwardCalc%'
    OR COALESCE(OBJECT_DEFINITION(OBJECT_ID(N'dbo.usp_RecalculateCarryForward')), N'') NOT LIKE '%fn_CarryForwardCalc%'
    THROW 57214, 'Leave balance calculations must handle legacy tiers and carry-forward elections.', 1;
