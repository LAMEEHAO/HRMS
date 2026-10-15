SET NOCOUNT ON;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.application_interviews') AND name='UX_interview_round' AND is_unique=1)
    OR NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.application_interviewers') AND name='UX_interview_active_employee' AND is_unique=1)
    THROW 51016, 'Duplicate-prevention indexes are missing.', 1;
IF EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID('dbo.interview_scorecard_templates'),OBJECT_ID('dbo.interview_feedback_revisions'),OBJECT_ID('dbo.interview_events')) AND (is_disabled=1 OR is_not_trusted=1))
    THROW 51017, 'Interview foreign keys must remain enabled and trusted.', 1;
IF OBJECT_ID('dbo.interview_scorecard_templates','U') IS NULL OR OBJECT_ID('dbo.interview_feedback_revisions','U') IS NULL OR OBJECT_ID('dbo.interview_events','U') IS NULL
    THROW 51010, 'Interview tables are missing.', 1;
IF COL_LENGTH('dbo.application_interviews','criteria_json') IS NULL OR COL_LENGTH('dbo.interview_feedback','scores_json') IS NULL OR COL_LENGTH('dbo.application_interviewers','waived_at') IS NULL
    THROW 51011, 'Interview columns are missing.', 1;
IF EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.interview_feedback') AND name IN('overall_score','recommendation_id','submitted_at') AND is_nullable=0)
    THROW 51012, 'Draft-compatible feedback nullability is missing.', 1;
IF EXISTS(SELECT 1 FROM dbo.interview_feedback WHERE (scores_json IS NOT NULL AND ISJSON(scores_json)<>1) OR weighted_score NOT BETWEEN 1 AND 5)
    THROW 51013, 'Invalid structured score data requires review.', 1;
IF EXISTS(SELECT 1 FROM dbo.application_interviews WHERE criteria_json IS NOT NULL AND ISJSON(criteria_json)<>1)
    THROW 51014, 'Invalid round criteria require review.', 1;
IF EXISTS(SELECT 1 FROM dbo.interview_scorecard_templates WHERE ISJSON(criteria_json)<>1)
    THROW 51015, 'Invalid template criteria require review.', 1;
SELECT COUNT(*) AS total_feedback,
 SUM(CASE WHEN submitted_at IS NULL THEN 1 ELSE 0 END) AS drafts,
 SUM(CASE WHEN submitted_at IS NOT NULL THEN 1 ELSE 0 END) AS submitted,
 SUM(CASE WHEN overall_score IS NOT NULL AND scores_json IS NULL THEN 1 ELSE 0 END) AS historical_overall_evaluations
FROM dbo.interview_feedback;
SELECT 'Interview schema verification passed' AS result;
