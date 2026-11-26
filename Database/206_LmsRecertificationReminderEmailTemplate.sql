/*
    HQ HRMS - Migration 206: LMS Training Recertification Reminder Email Template & Legacy Version Sync
    - Installs built-in zh-CN and ms translations for TRAINING_RECERTIFICATION_REMINDER
      in dbo.system_email_template_defaults (matching Migration 194).
    - Syncs legacy dbo.course_versions rows where parent dbo.courses.status = 'Published'
      and the only active version (v1) still has status = 'Draft' -> 'Published'.
    Safe to run repeatedly.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;
SET ANSI_PADDING ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55540, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.system_email_template_defaults', N'U') IS NOT NULL
BEGIN
    DECLARE @n NVARCHAR(2) = NCHAR(10);

    MERGE dbo.system_email_template_defaults AS target
    USING (VALUES
        (N'TRAINING_RECERTIFICATION_REMINDER', 'zh-CN',
         N'证书续期提醒 · {{CourseTitle}}',
         N'尊敬的 {{EmployeeName}}：' + @n + @n
         + N'{{SupervisorName}} 提醒您，以下课程的培训证书已过期，需要在 HRMS 学习门户上进行重新认证：' + @n + @n
         + N'**课程详情**' + @n
         + N'- 名称：{{CourseTitle}}' + @n
         + N'- 类别：{{Category}}' + @n
         + N'- 证书过期日期：{{ExpiredDate}}' + @n + @n
         + N'请登录学习门户并点击“立即重新认证”以更新您的证书：' + @n
         + N'{{ActionLink}}' + @n + @n
         + N'此致' + @n
         + N'{{SupervisorName}}' + @n
         + N'HRMS 学习与发展'),
        (N'TRAINING_RECERTIFICATION_REMINDER', 'ms',
         N'Peringatan Pembaharuan Sijil · {{CourseTitle}}',
         N'{{EmployeeName}} yang dihormati,' + @n + @n
         + N'Ini ialah peringatan daripada {{SupervisorName}} bahawa sijil latihan anda bagi kursus berikut telah tamat tempoh dan memerlukan pensijilan semula di Portal Pembelajaran HRMS:' + @n + @n
         + N'**Butiran Kursus**' + @n
         + N'- Tajuk: {{CourseTitle}}' + @n
         + N'- Kategori: {{Category}}' + @n
         + N'- Tarikh Tamat Tempoh Sijil: {{ExpiredDate}}' + @n + @n
         + N'Sila log masuk ke portal pembelajaran dan pilih Sijilkan Semula Sekarang untuk memperbaharui sijil anda:' + @n
         + N'{{ActionLink}}' + @n + @n
         + N'Sekian, terima kasih.' + @n
         + N'{{SupervisorName}}' + @n
         + N'Pembelajaran & Pembangunan HRMS')
    ) AS source (code, culture, subject, body)
    ON target.code = source.code AND target.culture = source.culture
    WHEN MATCHED AND (target.subject <> source.subject OR target.body <> source.body) THEN
        UPDATE SET subject = source.subject, body = source.body, updated_at = SYSDATETIMEOFFSET()
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (code, culture, subject, body) VALUES (source.code, source.culture, source.subject, source.body);
END;

/* Sync legacy published courses whose sole v1 row remained in Draft status from pre-versioning data */
IF OBJECT_ID(N'dbo.courses', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.course_versions', N'U') IS NOT NULL
BEGIN
    UPDATE cv
    SET cv.[status] = 'Published',
        cv.[published_at] = COALESCE(cv.[published_at], c.[updated_at], c.[created_at], SYSUTCDATETIME()),
        cv.[updated_at] = SYSUTCDATETIME()
    FROM [dbo].[course_versions] cv
    INNER JOIN [dbo].[courses] c ON c.[id] = cv.[course_id]
    WHERE c.[deleted_at] IS NULL
      AND c.[status] = 'Published'
      AND cv.[deleted_at] IS NULL
      AND cv.[version_no] = 1
      AND cv.[status] = 'Draft'
      AND NOT EXISTS (
          SELECT 1
          FROM [dbo].[course_versions] other
          WHERE other.[course_id] = c.[id]
            AND other.[deleted_at] IS NULL
            AND other.[id] <> cv.[id]
      );
END;

COMMIT TRANSACTION;
PRINT 'Migration 206 (LMS Recertification Reminder Email Template & Legacy Version Sync) completed successfully.';
