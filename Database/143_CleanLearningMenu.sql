-- ============================================================================
-- Migration 143: Streamline Learning (LMS) Navigation Menu
-- Description: Consolidates and streamlines LMS navigation to 4 standard HRMS modules:
--   1. Course Catalogue (COURSE_CATALOGUE, sort_order = 1)
--   2. My Training (MY_TRAINING, sort_order = 2)
--   3. Course Management (COURSES_TRAINING, sort_order = 3)
--   4. Training Records (TRAINING_RECORDS, sort_order = 4)
-- Deactivates 10 redundant demo placeholder modules so they no longer clutter the sidebar.
-- ============================================================================

SET NOCOUNT ON;
BEGIN TRANSACTION;

-- 1. Standardize titles, sort order and active status of the 4 surviving modules
UPDATE dbo.modules
SET module_name = N'Course Catalogue',
    route_slug  = 'course-catalogue',
    sort_order  = 1,
    is_active   = 1
WHERE module_code = 'COURSE_CATALOGUE';

UPDATE dbo.modules
SET module_name = N'My Training',
    route_slug  = 'my-training',
    sort_order  = 2,
    is_active   = 1
WHERE module_code = 'MY_TRAINING';

UPDATE dbo.modules
SET module_name = N'Course Management',
    route_slug  = 'courses-training',
    sort_order  = 3,
    is_active   = 1
WHERE module_code = 'COURSES_TRAINING';

UPDATE dbo.modules
SET module_name = N'Training Records',
    route_slug  = 'training-records',
    sort_order  = 4,
    is_active   = 1
WHERE module_code = 'TRAINING_RECORDS';

-- 2. Deactivate redundant demo placeholder modules
UPDATE dbo.modules
SET is_active = 0
WHERE module_code IN (
    'TRAINING_ASSIGNMENT',
    'ENROLLMENT',
    'TRAINING_PROGRESS',
    'MY_ENROLLMENT',
    'MY_TRAINING_PROGRESS',
    'MY_TRAINING_HISTORY',
    'TEAM_TRAINING',
    'RECOMMEND_TRAINING',
    'TEAM_TRAINING_PROGRESS',
    'COURSE_INDEX'
);

COMMIT TRANSACTION;
