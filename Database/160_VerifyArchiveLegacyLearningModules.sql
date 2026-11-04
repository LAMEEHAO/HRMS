-- 160_VerifyArchiveLegacyLearningModules.sql
IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code IN (
        'TRAINING_ASSIGNMENT',
        'ENROLLMENT',
        'TRAINING_PROGRESS',
        'MY_ENROLLMENT',
        'MY_TRAINING_PROGRESS',
        'MY_TRAINING_HISTORY',
        'RECOMMEND_TRAINING',
        'TEAM_TRAINING_PROGRESS',
        'COURSE_INDEX'
    )
    AND deleted_at IS NULL
)
    THROW 50000, 'Legacy LMS modules have not been properly archived (deleted_at is still NULL)', 1;

PRINT 'Verification 160 passed: All legacy LMS modules are archived.';
GO
