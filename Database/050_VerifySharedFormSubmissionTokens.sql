SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.form_submission_tokens', N'U') IS NULL
    THROW 51000, 'dbo.form_submission_tokens is missing.', 1;

IF COL_LENGTH(N'dbo.form_submission_tokens', N'consumed_at') IS NULL
    THROW 51000, 'form_submission_tokens.consumed_at is missing.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.form_submission_tokens')
      AND name = N'UQ_form_submission_tokens_hash'
      AND is_unique = 1
)
    THROW 51000, 'The form token uniqueness constraint is missing.', 1;

SELECT COUNT_BIG(*) AS unconsumed_live_tokens
FROM dbo.form_submission_tokens
WHERE consumed_at IS NULL AND expires_at >= SYSUTCDATETIME();
