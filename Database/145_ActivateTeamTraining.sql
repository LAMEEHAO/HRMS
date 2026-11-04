/*
    HQ HRMS - Migration 145: Activate Team Training Module
    - Activates TEAM_TRAINING module in dbo.modules
    - Sets sort_order:
        1. Course Catalogue (COURSE_CATALOGUE)
        2. My Training (MY_TRAINING)
        3. Team Training (TEAM_TRAINING)
        4. Course Management (COURSES_TRAINING)
        5. Training Records (TRAINING_RECORDS)
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRANSACTION;

UPDATE dbo.modules
SET is_active = 1,
    sort_order = 3,
    module_name = N'Team Training',
    route_slug = 'team-training'
WHERE module_code = 'TEAM_TRAINING';

UPDATE dbo.modules
SET sort_order = 4
WHERE module_code = 'COURSES_TRAINING';

UPDATE dbo.modules
SET sort_order = 5
WHERE module_code = 'TRAINING_RECORDS';

COMMIT TRANSACTION;
