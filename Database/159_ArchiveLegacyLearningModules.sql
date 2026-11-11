/*
    HQ HRMS - Migration 159: Archive Legacy Consolidated Learning (LMS) Modules
    - Sets deleted_at = SYSUTCDATETIME() and is_active = 0 for the 9 redundant legacy LMS modules
      that were merged into unified hubs in Migration 143:
        1. TRAINING_ASSIGNMENT (merged into Course Management)
        2. ENROLLMENT (merged into Course Management)
        3. TRAINING_PROGRESS (merged into Training Records)
        4. MY_ENROLLMENT (merged into My Training)
        5. MY_TRAINING_PROGRESS (merged into My Training)
        6. MY_TRAINING_HISTORY (merged into My Training)
        7. RECOMMEND_TRAINING (merged into Course Catalogue & Team Assignment)
        8. TEAM_TRAINING_PROGRESS (merged into Team Training)
        9. COURSE_INDEX (merged into Course Management)
    - Excludes them from the Access Right Setup permissions matrix while retaining saved permission rows and audit trails.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

BEGIN TRANSACTION;

UPDATE dbo.modules
SET is_active = 0,
    deleted_at = SYSUTCDATETIME(),
    updated_at = SYSUTCDATETIME()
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
) AND deleted_at IS NULL;

COMMIT TRANSACTION;
PRINT 'Migration 159: Legacy LMS modules archived successfully.';
