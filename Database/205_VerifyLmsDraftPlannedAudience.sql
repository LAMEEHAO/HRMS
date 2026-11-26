/*
    HQ HRMS - Verification 205: LMS Draft Planned Audience Snapshot
*/
SET NOCOUNT ON;

IF COL_LENGTH('dbo.course_versions', 'planned_audience_json') IS NULL
    THROW 55541, 'Missing column dbo.course_versions.planned_audience_json.', 1;

SELECT
    c.name AS ColumnName,
    t.name AS DataType,
    c.max_length AS MaxLength,
    c.is_nullable AS IsNullable
FROM sys.columns c
INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID('dbo.course_versions')
  AND c.name = 'planned_audience_json';

PRINT 'Verification 205 (LMS Draft Planned Audience Snapshot) passed.';
