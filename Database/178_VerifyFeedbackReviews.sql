SET NOCOUNT ON;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 56970,'Unexpected database.',1;
IF OBJECT_ID('dbo.feedback_rounds','U') IS NULL OR OBJECT_ID('dbo.feedback_assignments','U') IS NULL OR OBJECT_ID('dbo.feedback_summaries','U') IS NULL
 THROW 56971,'Feedback tables are missing.',1;
IF EXISTS(SELECT 1 FROM dbo.feedback_rounds r JOIN dbo.appraisal_cycles c ON c.id=r.cycle_id WHERE c.company_id<>r.company_id)
 THROW 56972,'A feedback round crosses company boundaries.',1;
IF EXISTS(SELECT 1 FROM dbo.feedback_assignments a JOIN dbo.feedback_rounds r ON r.id=a.round_id JOIN dbo.employees e ON e.id=a.employee_id JOIN dbo.employees v ON v.id=a.reviewer_id WHERE e.company_id<>r.company_id OR v.company_id<>r.company_id OR a.employee_id=a.reviewer_id)
 THROW 56973,'A feedback assignment has invalid people.',1;
IF EXISTS(SELECT 1 FROM sys.triggers WHERE name IN('TR_feedback_round_guard','TR_feedback_assignment_guard','TR_feedback_summary_immutable','TR_feedback_summary_release_guard') AND is_disabled=1)
 OR (SELECT COUNT(*) FROM sys.triggers WHERE name IN('TR_feedback_round_guard','TR_feedback_assignment_guard','TR_feedback_summary_immutable','TR_feedback_summary_release_guard'))<>4
 THROW 56974,'Feedback protection triggers are missing or disabled.',1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID('dbo.feedback_rounds'),OBJECT_ID('dbo.feedback_assignments'),OBJECT_ID('dbo.feedback_summaries')) AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>10
 THROW 56975,'Feedback reference protections are incomplete.',1;
IF ISNULL(COL_LENGTH('dbo.feedback_rounds','row_version'),0)<>8 OR ISNULL(COL_LENGTH('dbo.feedback_assignments','row_version'),0)<>8 OR ISNULL(COL_LENGTH('dbo.feedback_summaries','row_version'),0)<>8
 THROW 56977,'Feedback concurrency fields are missing.',1;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.feedback_assignments') AND name='UQ_feedback_assignment' AND is_unique=1 AND is_disabled=0)
 OR NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.feedback_summaries') AND name='UQ_feedback_summary' AND is_unique=1 AND is_disabled=0)
 THROW 56978,'Feedback uniqueness protections are missing.',1;
SELECT N'Feedback schema verified. Existing company grants remain unchanged.' AS result;

IF EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='APPRAISAL_360' AND deleted_at IS NULL AND ISNULL(route_slug,'')<>'appraisal-360') THROW 56979,'Feedback route must be appraisal-360.',1;
