SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.appearance_preferences', N'U') IS NULL
BEGIN
    -- A NULL user is the company default. Other rows are personal overrides.
    CREATE TABLE dbo.appearance_preferences
    (
        company_id bigint NOT NULL REFERENCES dbo.companies(id),
        user_id bigint NULL REFERENCES dbo.users(id) ON DELETE CASCADE,
        appearance varchar(8) NOT NULL,
        updated_at datetimeoffset(7) NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT UQ_appearance_preferences_scope UNIQUE (company_id, user_id),
        CONSTRAINT CK_appearance_preferences_mode CHECK (appearance IN ('light', 'dark', 'system'))
    );
END;

DECLARE @profileModuleId bigint = (
    SELECT id FROM dbo.modules WHERE module_code = N'MY_PROFILE' AND workspace_scope = 'COMPANY' AND deleted_at IS NULL
);

IF @profileModuleId IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM dbo.module_actions WHERE module_id = @profileModuleId AND action_code = N'appearance.change' AND deleted_at IS NULL
)
    INSERT dbo.module_actions (module_id, action_code, label, description, sort_order, is_active, created_at)
    VALUES (@profileModuleId, N'appearance.change', N'Change appearance',
            N'Choose Light, Dark or Follow system for your account in this company.', 100, 1, SYSDATETIMEOFFSET());

COMMIT TRANSACTION;
