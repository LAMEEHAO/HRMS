/* Read-only verification of Learning (LMS) Foundation tables and sequences. */
SET NOCOUNT ON;
IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55501, 'Expected HRMS or a disposable HRMS test database.', 1;

DECLARE @missing nvarchar(max) = N'';

SELECT @missing += N'Missing table: ' + t.name + CHAR(10)
FROM (VALUES 
    ('dbo.courses'),
    ('dbo.course_modules'),
    ('dbo.course_content_blocks'),
    ('dbo.course_quizzes'),
    ('dbo.quiz_questions'),
    ('dbo.quiz_options'),
    ('dbo.course_enrollments'),
    ('dbo.course_certificates')
) AS t(name)
WHERE OBJECT_ID(t.name, 'U') IS NULL;

IF LEN(@missing) > 0
    THROW 55502, @missing, 1;

PRINT 'Learning (LMS) Foundation tables verified successfully.';
