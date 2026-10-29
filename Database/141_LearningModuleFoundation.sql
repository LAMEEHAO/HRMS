/*
    HQ HRMS - Migration 141: Learning (LMS) Foundation
    - Creates sequences and tables for Courses, Modules, Content Blocks, Quizzes, Questions, Options, Enrollments, and Certificates
    - Enables company-scoped and global courses
    - Links enrollments and certificates to dbo.employees and dbo.companies
    - Seeds introductory compliance and workplace safety courses
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Sequences
IF OBJECT_ID('dbo.seq_courses', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_courses AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.seq_course_modules', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_modules AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.seq_course_content_blocks', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_content_blocks AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.seq_course_quizzes', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_quizzes AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.seq_quiz_questions', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_quiz_questions AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.seq_quiz_options', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_quiz_options AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.seq_course_enrollments', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_enrollments AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.seq_course_certificates', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_certificates AS bigint START WITH 1 INCREMENT BY 1');

-- 2. Courses Table
IF OBJECT_ID('dbo.courses', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.courses (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_courses) PRIMARY KEY,
        company_id bigint NULL REFERENCES dbo.companies(id),
        title nvarchar(200) NOT NULL,
        category nvarchar(100) NULL,
        description nvarchar(max) NULL,
        duration_minutes int NULL,
        is_mandatory bit NOT NULL DEFAULT(0),
        training_type varchar(30) NOT NULL DEFAULT('ONLINE'),
        status varchar(30) NOT NULL DEFAULT('Draft'),
        thumbnail_url nvarchar(500) NULL,
        certificate_validity_months int NULL,
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id),
        deleted_at datetimeoffset NULL
    );

    CREATE NONCLUSTERED INDEX IX_courses_company_status
        ON dbo.courses(company_id, status)
        WHERE deleted_at IS NULL;
END;

-- 3. Course Modules Table
IF OBJECT_ID('dbo.course_modules', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_modules (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_modules) PRIMARY KEY,
        course_id bigint NOT NULL REFERENCES dbo.courses(id) ON DELETE CASCADE,
        title nvarchar(200) NOT NULL,
        duration_minutes int NOT NULL DEFAULT(10),
        sort_order int NOT NULL DEFAULT(1),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );

    CREATE NONCLUSTERED INDEX IX_course_modules_course_sort
        ON dbo.course_modules(course_id, sort_order)
        WHERE deleted_at IS NULL;
END;

-- 4. Course Content Blocks Table
IF OBJECT_ID('dbo.course_content_blocks', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_content_blocks (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_content_blocks) PRIMARY KEY,
        module_id bigint NOT NULL REFERENCES dbo.course_modules(id) ON DELETE CASCADE,
        block_type varchar(30) NOT NULL DEFAULT('Markdown'),
        content nvarchar(max) NOT NULL DEFAULT(''),
        sort_order int NOT NULL DEFAULT(1),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );

    CREATE NONCLUSTERED INDEX IX_course_content_blocks_module_sort
        ON dbo.course_content_blocks(module_id, sort_order)
        WHERE deleted_at IS NULL;
END;

-- 5. Course Quizzes Table
IF OBJECT_ID('dbo.course_quizzes', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_quizzes (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_quizzes) PRIMARY KEY,
        course_id bigint NOT NULL REFERENCES dbo.courses(id) ON DELETE CASCADE,
        title nvarchar(200) NOT NULL DEFAULT('Final Assessment'),
        passing_score int NOT NULL DEFAULT(80),
        duration_minutes int NOT NULL DEFAULT(15),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_quizzes_course
        ON dbo.course_quizzes(course_id)
        WHERE deleted_at IS NULL;
END;

-- 6. Quiz Questions Table
IF OBJECT_ID('dbo.quiz_questions', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.quiz_questions (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_quiz_questions) PRIMARY KEY,
        quiz_id bigint NOT NULL REFERENCES dbo.course_quizzes(id) ON DELETE CASCADE,
        question_text nvarchar(1000) NOT NULL,
        correct_option_index int NOT NULL DEFAULT(0),
        sort_order int NOT NULL DEFAULT(1),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );

    CREATE NONCLUSTERED INDEX IX_quiz_questions_quiz_sort
        ON dbo.quiz_questions(quiz_id, sort_order)
        WHERE deleted_at IS NULL;
END;

-- 7. Quiz Options Table
IF OBJECT_ID('dbo.quiz_options', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.quiz_options (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_quiz_options) PRIMARY KEY,
        question_id bigint NOT NULL REFERENCES dbo.quiz_questions(id) ON DELETE CASCADE,
        option_text nvarchar(500) NOT NULL,
        option_index int NOT NULL DEFAULT(0),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );

    CREATE NONCLUSTERED INDEX IX_quiz_options_question_sort
        ON dbo.quiz_options(question_id, option_index)
        WHERE deleted_at IS NULL;
END;

-- 8. Course Enrollments Table
IF OBJECT_ID('dbo.course_enrollments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_enrollments (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_enrollments) PRIMARY KEY,
        company_id bigint NOT NULL REFERENCES dbo.companies(id),
        course_id bigint NOT NULL REFERENCES dbo.courses(id),
        employee_id bigint NOT NULL REFERENCES dbo.employees(id),
        user_id bigint NULL REFERENCES dbo.users(id),
        status varchar(30) NOT NULL DEFAULT('In Progress'),
        progress_percentage int NOT NULL DEFAULT(0),
        completed_items_csv nvarchar(max) NOT NULL DEFAULT(''),
        quiz_score int NULL,
        enrolled_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        completion_date datetimeoffset NULL,
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_enrollments_employee_course
        ON dbo.course_enrollments(employee_id, course_id)
        WHERE deleted_at IS NULL;

    CREATE NONCLUSTERED INDEX IX_course_enrollments_company_status
        ON dbo.course_enrollments(company_id, status)
        WHERE deleted_at IS NULL;
END;

-- 9. Course Certificates Table
IF OBJECT_ID('dbo.course_certificates', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_certificates (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_certificates) PRIMARY KEY,
        enrollment_id bigint NOT NULL REFERENCES dbo.course_enrollments(id),
        employee_id bigint NOT NULL REFERENCES dbo.employees(id),
        course_id bigint NOT NULL REFERENCES dbo.courses(id),
        certificate_code varchar(50) NOT NULL,
        issue_date datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        expiry_date datetimeoffset NULL,
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_certificates_code
        ON dbo.course_certificates(certificate_code);

    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_certificates_enrollment
        ON dbo.course_certificates(enrollment_id)
        WHERE deleted_at IS NULL;
END;

-- 10. Seed Demo / Starter Courses if empty
IF NOT EXISTS (SELECT 1 FROM dbo.courses WHERE deleted_at IS NULL)
BEGIN
    DECLARE @course1Id bigint = NEXT VALUE FOR dbo.seq_courses;
    INSERT INTO dbo.courses (id, title, category, description, duration_minutes, is_mandatory, training_type, status, thumbnail_url, certificate_validity_months)
    VALUES (
        @course1Id,
        N'Cybersecurity & PDPA Compliance',
        N'Compliance',
        N'Essential information security awareness and Personal Data Protection Act (PDPA) guidelines for all staff.',
        25,
        1,
        'ONLINE',
        'Published',
        'https://images.unsplash.com/photo-1563986768609-322da13575f3?w=800&auto=format&fit=crop&q=60',
        12
    );

    -- Modules for Course 1
    DECLARE @c1m1Id bigint = NEXT VALUE FOR dbo.seq_course_modules;
    INSERT INTO dbo.course_modules (id, course_id, title, duration_minutes, sort_order)
    VALUES (@c1m1Id, @course1Id, N'1. Password Security & Phishing Awareness', 10, 1);

    INSERT INTO dbo.course_content_blocks (module_id, block_type, content, sort_order)
    VALUES (
        @c1m1Id,
        'Markdown',
        N'# Password Security & Phishing Awareness

Passwords are the first line of defense against unauthorized access to our company systems.

### Key Rules for Strong Passwords:
1. **Never share your password** with colleagues or supervisors.
2. Use at least **12 characters** with uppercase, lowercase, numbers, and symbols.
3. Enable **Multi-Factor Authentication (MFA)** on all company portals.

### How to Identify Phishing Emails:
* Check the sender''s email domain carefully (e.g. `support@cornpany.com` vs `support@company.com`).
* Beware of urgent or alarming requests asking for sensitive data or gift cards.
* Never click links or download attachments from unfamiliar senders.',
        1
    );

    INSERT INTO dbo.course_content_blocks (module_id, block_type, content, sort_order)
    VALUES (
        @c1m1Id,
        'Video',
        'https://www.youtube.com/watch?v=F_fP4N3PjPQ',
        2
    );

    DECLARE @c1m2Id bigint = NEXT VALUE FOR dbo.seq_course_modules;
    INSERT INTO dbo.course_modules (id, course_id, title, duration_minutes, sort_order)
    VALUES (@c1m2Id, @course1Id, N'2. Personal Data Protection Act (PDPA) Principles', 15, 2);

    INSERT INTO dbo.course_content_blocks (module_id, block_type, content, sort_order)
    VALUES (
        @c1m2Id,
        'Markdown',
        N'# Understanding PDPA Guidelines

As employees of HQ HRMS, we handle personal data of job candidates, employees, and clients daily.

### The 7 Core Data Protection Principles:
1. **General Principle**: Personal data shall only be processed with consent.
2. **Notice & Choice**: Data subjects must be informed why their data is collected.
3. **Disclosure Principle**: Data cannot be disclosed for unauthorized purposes.
4. **Security Principle**: Adequate steps must be taken to protect data from loss or misuse.
5. **Retention Principle**: Data must not be kept longer than necessary.
6. **Data Integrity**: Reasonable steps to ensure personal data is accurate and complete.
7. **Access Principle**: Individuals have the right to access and correct their personal data.',
        1
    );

    -- Quiz for Course 1
    DECLARE @c1qId bigint = NEXT VALUE FOR dbo.seq_course_quizzes;
    INSERT INTO dbo.course_quizzes (id, course_id, title, passing_score, duration_minutes)
    VALUES (@c1qId, @course1Id, N'Cybersecurity & PDPA Assessment', 80, 10);

    DECLARE @q1Id bigint = NEXT VALUE FOR dbo.seq_quiz_questions;
    INSERT INTO dbo.quiz_questions (id, quiz_id, question_text, correct_option_index, sort_order)
    VALUES (@q1Id, @c1qId, N'What should you do if you receive an email from "HR" asking for your password?', 1, 1);

    INSERT INTO dbo.quiz_options (question_id, option_text, option_index) VALUES
    (@q1Id, N'Reply with your password immediately.', 0),
    (@q1Id, N'Do not reply or click any links; report it to IT/Security.', 1),
    (@q1Id, N'Forward the email to all colleagues.', 2),
    (@q1Id, N'Click the link to verify if it is real.', 3);

    DECLARE @q2Id bigint = NEXT VALUE FOR dbo.seq_quiz_questions;
    INSERT INTO dbo.quiz_questions (id, quiz_id, question_text, correct_option_index, sort_order)
    VALUES (@q2Id, @c1qId, N'Under the PDPA, what is required before collecting an individual''s personal data?', 2, 2);

    INSERT INTO dbo.quiz_options (question_id, option_text, option_index) VALUES
    (@q2Id, N'A police report.', 0),
    (@q2Id, N'Nothing, any company can collect data freely.', 1),
    (@q2Id, N'Consent and clear notice of the purpose of collection.', 2),
    (@q2Id, N'Government tax approval.', 3);

    DECLARE @q3Id bigint = NEXT VALUE FOR dbo.seq_quiz_questions;
    INSERT INTO dbo.quiz_questions (id, quiz_id, question_text, correct_option_index, sort_order)
    VALUES (@q3Id, @c1qId, N'Which of the following is considered best practice for password security?', 0, 3);

    INSERT INTO dbo.quiz_options (question_id, option_text, option_index) VALUES
    (@q3Id, N'Using a passphrase with a mix of letters, numbers, and symbols.', 0),
    (@q3Id, N'Writing your password on a sticky note under your keyboard.', 1),
    (@q3Id, N'Using "password123" for all company accounts.', 2),
    (@q3Id, N'Sharing your password with your close teammate.', 3);

    -- Course 2: Workplace Health & Safety
    DECLARE @course2Id bigint = NEXT VALUE FOR dbo.seq_courses;
    INSERT INTO dbo.courses (id, title, category, description, duration_minutes, is_mandatory, training_type, status, thumbnail_url, certificate_validity_months)
    VALUES (
        @course2Id,
        N'Workplace Health & Safety (OSHA Basics)',
        N'Safety',
        N'General workplace ergonomics, fire drill emergency preparedness, and occupational health best practices.',
        35,
        0,
        'ONLINE',
        'Published',
        'https://images.unsplash.com/photo-1581092160607-ee22621dd758?w=800&auto=format&fit=crop&q=60',
        24
    );

    DECLARE @c2m1Id bigint = NEXT VALUE FOR dbo.seq_course_modules;
    INSERT INTO dbo.course_modules (id, course_id, title, duration_minutes, sort_order)
    VALUES (@c2m1Id, @course2Id, N'1. Emergency Evacuation & Fire Safety', 15, 1);

    INSERT INTO dbo.course_content_blocks (module_id, block_type, content, sort_order)
    VALUES (
        @c2m1Id,
        'Markdown',
        N'# Emergency Evacuation & Fire Safety

In the event of a fire or emergency alarm:
1. **Remain calm** and immediately stop what you are doing.
2. Follow the marked **Green Emergency Exit Signs**.
3. **Do not use the elevators** — always take the stairs.
4. Proceed to the designated **Assembly Point** outside the building.
5. Wait for roll-call from your floor fire warden before re-entering.',
        1
    );
END;

COMMIT TRANSACTION;
