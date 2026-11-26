/*
    HQ HRMS - Verification 207: LMS Recertification Reminder Email Template & Legacy Version Sync
*/
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.system_email_template_defaults', N'U') IS NOT NULL
BEGIN
    IF (SELECT COUNT(*) FROM dbo.system_email_template_defaults WHERE code = N'TRAINING_RECERTIFICATION_REMINDER' AND culture IN ('zh-CN', 'ms')) < 2
        THROW 55542, 'Missing zh-CN or ms default for TRAINING_RECERTIFICATION_REMINDER.', 1;

    SELECT code, culture, subject
    FROM dbo.system_email_template_defaults
    WHERE code IN (N'TRAINING_REMINDER', N'TRAINING_RECERTIFICATION_REMINDER')
    ORDER BY code, culture;
END;

SELECT c.id, c.title, c.status AS course_status, cv.version_no, cv.status AS version_status
FROM dbo.courses c
INNER JOIN dbo.course_versions cv ON cv.course_id = c.id AND cv.deleted_at IS NULL
WHERE c.deleted_at IS NULL AND c.status = 'Published' AND cv.version_no = 1
ORDER BY c.id;

PRINT 'Verification 207 passed.';
