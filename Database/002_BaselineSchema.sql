/* HQ HRMS baseline schema generated from the bigint rehearsal database. */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_users' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_users]
 AS [bigint]
 START WITH 8
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_user_roles' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_user_roles]
 AS [bigint]
 START WITH 8
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_user_password_history' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_user_password_history]
 AS [bigint]
 START WITH 1
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_user_company_access' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_user_company_access]
 AS [bigint]
 START WITH 3
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_system_settings' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_system_settings]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_sensitive_data_access_logs' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_sensitive_data_access_logs]
 AS [bigint]
 START WITH 4
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_roles' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_roles]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_role_module_permissions' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_role_module_permissions]
 AS [bigint]
 START WITH 26
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_reference_values' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_reference_values]
 AS [bigint]
 START WITH 163
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_reference_types' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_reference_types]
 AS [bigint]
 START WITH 40
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_positions' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_positions]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_password_reset_tokens' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_password_reset_tokens]
 AS [bigint]
 START WITH 1
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_onboarding_tasks' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_onboarding_tasks]
 AS [bigint]
 START WITH 4
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_onboarding_cases' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_onboarding_cases]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_modules' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_modules]
 AS [bigint]
 START WITH 9
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_login_attempts_log' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_login_attempts_log]
 AS [bigint]
 START WITH 1
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_job_vacancies' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_job_vacancies]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_job_offers' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_job_offers]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_job_grades' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_job_grades]
 AS [bigint]
 START WITH 8
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_job_applications' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_job_applications]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employees' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employees]
 AS [bigint]
 START WITH 15
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_statutory_profiles' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_statutory_profiles]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_salary_history' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_salary_history]
 AS [bigint]
 START WITH 3
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_personal_profiles' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_personal_profiles]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_exits' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_exits]
 AS [bigint]
 START WITH 1
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_emergency_contacts' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_emergency_contacts]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_documents' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_documents]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_dependents' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_dependents]
 AS [bigint]
 START WITH 6
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_contact_details' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_contact_details]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_company_transfer_history' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_company_transfer_history]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_change_history' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_change_history]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_bank_accounts' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_bank_accounts]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_employee_assignment_history' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_employee_assignment_history]
 AS [bigint]
 START WITH 10
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_departments' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_departments]
 AS [bigint]
 START WITH 9
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_company_job_grades' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_company_job_grades]
 AS [bigint]
 START WITH 13
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_companies' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_companies]
 AS [bigint]
 START WITH 3
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_branches' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_branches]
 AS [bigint]
 START WITH 4
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_audit_logs' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_audit_logs]
 AS [bigint]
 START WITH 4
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisals' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisals]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisal_status_history' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisal_status_history]
 AS [bigint]
 START WITH 5
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisal_scores' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisal_scores]
 AS [bigint]
 START WITH 6
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisal_hr_actions' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisal_hr_actions]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisal_forms' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisal_forms]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisal_form_versions' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisal_form_versions]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisal_form_criteria' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisal_form_criteria]
 AS [bigint]
 START WITH 6
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_appraisal_cycles' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_appraisal_cycles]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_application_interviews' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_application_interviews]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_application_interviewers' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_application_interviewers]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_applicant_statutory_info' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_applicant_statutory_info]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_applicant_references' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_applicant_references]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_applicant_personal_details' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_applicant_personal_details]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_applicant_employment_history' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_applicant_employment_history]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_applicant_education' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_applicant_education]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_applicant_documents' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_applicant_documents]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_applicant_declarations' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_applicant_declarations]
 AS [bigint]
 START WITH 2
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
IF NOT EXISTS (SELECT * FROM sys.sequences WHERE name = N'seq_account_lock_events' AND schema_id = SCHEMA_ID(N'dbo'))
BEGIN
CREATE SEQUENCE [dbo].[seq_account_lock_events]
 AS [bigint]
 START WITH 1
 INCREMENT BY 1
 MINVALUE -9223372036854775808
 MAXVALUE 9223372036854775807
 CACHE
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[user_password_history]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[user_password_history](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NOT NULL,
	[password_hash] [nvarchar](1000) NOT NULL,
	[set_at] [datetimeoffset](7) NOT NULL,
 CONSTRAINT [PK_user_password_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[password_reset_tokens]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[password_reset_tokens](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NOT NULL,
	[token_hash] [varbinary](64) NOT NULL,
	[expires_at] [datetimeoffset](7) NOT NULL,
	[used_at] [datetimeoffset](7) NULL,
	[requested_ip_address] [varchar](45) NULL,
	[revoked_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_password_reset_tokens] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_password_reset_tokens_hash] UNIQUE NONCLUSTERED
(
	[token_hash] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[login_attempts_log]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[login_attempts_log](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NULL,
	[email_attempted] [varchar](320) NULL,
	[ip_address] [varchar](45) NULL,
	[user_agent] [nvarchar](1000) NULL,
	[was_successful] [bit] NOT NULL,
	[failure_reason_code] [varchar](100) NULL,
	[attempted_at] [datetimeoffset](7) NOT NULL,
 CONSTRAINT [PK_login_attempts_log] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_contact_details]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_contact_details](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[personal_email] [varchar](320) NULL,
	[mobile_no] [varchar](50) NULL,
	[home_phone] [varchar](50) NULL,
	[current_address] [nvarchar](500) NULL,
	[permanent_address] [nvarchar](500) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_contact_details] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_employee_contact_employee] UNIQUE NONCLUSTERED
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_scores]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisal_scores](
	[id] [bigint] NOT NULL,
	[appraisal_id] [bigint] NOT NULL,
	[criterion_id] [bigint] NOT NULL,
	[score] [decimal](5, 2) NOT NULL,
	[weighted_score] [decimal](6, 2) NOT NULL,
	[employee_comments] [nvarchar](max) NULL,
	[supervisor_comments] [nvarchar](max) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_appraisal_scores] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_appraisal_scores] UNIQUE NONCLUSTERED
(
	[appraisal_id] ASC,
	[criterion_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisal_form_criteria](
	[id] [bigint] NOT NULL,
	[form_version_id] [bigint] NOT NULL,
	[criterion_code] [varchar](100) NOT NULL,
	[criterion_name] [nvarchar](200) NOT NULL,
	[description] [nvarchar](1000) NULL,
	[display_order] [int] NOT NULL,
	[weight_percentage] [decimal](5, 2) NOT NULL,
	[min_score] [decimal](5, 2) NOT NULL,
	[max_score] [decimal](5, 2) NOT NULL,
	[is_required] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_appraisal_form_criteria] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_appraisal_criteria_code] UNIQUE NONCLUSTERED
(
	[form_version_id] ASC,
	[criterion_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[application_interviewers]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[application_interviewers](
	[id] [bigint] NOT NULL,
	[interview_id] [bigint] NOT NULL,
	[interviewer_employee_id] [bigint] NULL,
	[interviewer_user_id] [bigint] NULL,
	[is_lead_interviewer] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
 CONSTRAINT [PK_application_interviewers] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[applicant_statutory_info]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[applicant_statutory_info](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[encrypted_epf_no] [varbinary](max) NULL,
	[encrypted_socso_no] [varbinary](max) NULL,
	[encrypted_income_tax_no] [varbinary](max) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_applicant_statutory_info] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_applicant_statutory_application] UNIQUE NONCLUSTERED
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[applicant_references]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[applicant_references](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[referee_name] [nvarchar](200) NOT NULL,
	[relationship] [nvarchar](100) NULL,
	[contact_no] [varchar](50) NULL,
	[email] [varchar](320) NULL,
	[company_name] [nvarchar](300) NULL,
	[consent_obtained] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_applicant_references] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[applicant_employment_history](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[company_name] [nvarchar](300) NOT NULL,
	[position] [nvarchar](200) NOT NULL,
	[start_date] [date] NULL,
	[end_date] [date] NULL,
	[last_salary] [decimal](14, 2) NULL,
	[reason_for_leaving] [nvarchar](500) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_applicant_employment_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[applicant_declarations]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[applicant_declarations](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[criminal_record_declaration] [bit] NOT NULL,
	[medical_checkup_declaration] [bit] NOT NULL,
	[health_notes] [nvarchar](max) NULL,
	[data_consent] [bit] NOT NULL,
	[privacy_notice_version] [varchar](50) NULL,
	[submitted_ip_address] [varchar](45) NULL,
	[submitted_at] [datetimeoffset](7) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_applicant_declarations] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_applicant_declarations_application] UNIQUE NONCLUSTERED
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[business_number_counters]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[business_number_counters](
	[counter_type] [varchar](30) NOT NULL,
	[company_id] [bigint] NULL,
	[prefix] [varchar](30) NOT NULL,
	[counter_year] [smallint] NULL,
	[position_abbreviation] [varchar](30) NULL,
	[last_value] [bigint] NOT NULL,
	[updated_at] [datetimeoffset](7) NOT NULL,
	[scope_key]  AS (concat([counter_type],'|',coalesce(CONVERT([varchar](30),[company_id]),''),'|',[prefix],'|',coalesce(CONVERT([varchar](4),[counter_year]),''),'|',coalesce([position_abbreviation],''))) PERSISTED NOT NULL,
 CONSTRAINT [PK_business_number_counters] PRIMARY KEY CLUSTERED
(
	[scope_key] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[reference_types]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[reference_types](
	[id] [bigint] NOT NULL,
	[type_code] [varchar](100) NOT NULL,
	[name] [nvarchar](200) NOT NULL,
	[description] [nvarchar](500) NULL,
	[is_system] [bit] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_reference_types] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_reference_types_code] UNIQUE NONCLUSTERED
(
	[type_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[modules]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[modules](
	[id] [bigint] NOT NULL,
	[module_code] [varchar](100) NOT NULL,
	[module_name] [nvarchar](200) NOT NULL,
	[parent_module_id] [bigint] NULL,
	[description] [nvarchar](500) NULL,
	[sort_order] [int] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_modules] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_modules_code] UNIQUE NONCLUSTERED
(
	[module_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[user_roles]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[user_roles](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NOT NULL,
	[role_id] [bigint] NOT NULL,
	[is_primary] [bit] NOT NULL,
	[valid_from] [date] NULL,
	[valid_until] [date] NULL,
 CONSTRAINT [PK_user_roles] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_user_roles_user_role] UNIQUE NONCLUSTERED
(
	[user_id] ASC,
	[role_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[roles]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[roles](
	[id] [bigint] NOT NULL,
	[role_code] [varchar](100) NOT NULL,
	[role_name] [nvarchar](200) NOT NULL,
	[description] [nvarchar](500) NULL,
	[is_system_role] [bit] NOT NULL,
	[is_cross_company] [bit] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_roles] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_roles_code] UNIQUE NONCLUSTERED
(
	[role_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[user_company_access]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[user_company_access](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[is_default] [bit] NOT NULL,
	[valid_from] [date] NULL,
	[valid_until] [date] NULL,
 CONSTRAINT [PK_user_company_access] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_user_company_access] UNIQUE NONCLUSTERED
(
	[user_id] ASC,
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[departments]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[departments](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[department_code] [varchar](50) NOT NULL,
	[department_name] [nvarchar](200) NOT NULL,
	[parent_department_id] [bigint] NULL,
	[department_head_id] [bigint] NULL,
	[branch_id] [bigint] NULL,
	[cost_center_code] [varchar](50) NULL,
	[description] [nvarchar](1000) NULL,
	[effective_date] [date] NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_departments] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_departments_company_code] UNIQUE NONCLUSTERED
(
	[company_id] ASC,
	[department_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[companies]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[companies](
	[id] [bigint] NOT NULL,
	[company_code] [varchar](50) NOT NULL,
	[company_name] [nvarchar](200) NOT NULL,
	[registration_no] [nvarchar](100) NULL,
	[address] [nvarchar](500) NULL,
	[employer_epf_no] [varbinary](max) NULL,
	[employer_socso_no] [varbinary](max) NULL,
	[employer_eis_no] [varbinary](max) NULL,
	[employer_income_tax_no] [varbinary](max) NULL,
	[default_currency_code] [char](3) NOT NULL,
	[timezone] [varchar](100) NOT NULL,
	[logo_url] [nvarchar](500) NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
	[company_type] [nvarchar](100) NULL,
	[country] [nvarchar](100) NULL,
	[state] [nvarchar](100) NULL,
	[phone] [nvarchar](50) NULL,
	[email] [nvarchar](320) NULL,
	[website] [nvarchar](500) NULL,
 CONSTRAINT [PK_companies] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_companies_code] UNIQUE NONCLUSTERED
(
	[company_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_forms]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisal_forms](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[form_code] [varchar](100) NOT NULL,
	[form_name] [nvarchar](200) NOT NULL,
	[description] [nvarchar](max) NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_appraisal_forms] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_appraisal_forms_code] UNIQUE NONCLUSTERED
(
	[company_id] ASC,
	[form_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[role_module_permissions](
	[id] [bigint] NOT NULL,
	[role_id] [bigint] NOT NULL,
	[module_id] [bigint] NOT NULL,
	[can_view] [bit] NOT NULL,
	[can_create] [bit] NOT NULL,
	[can_edit] [bit] NOT NULL,
	[can_delete] [bit] NOT NULL,
	[can_approve] [bit] NOT NULL,
	[can_export] [bit] NOT NULL,
	[can_view_sensitive] [bit] NOT NULL,
 CONSTRAINT [PK_role_module_permissions] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_role_module_permissions] UNIQUE NONCLUSTERED
(
	[role_id] ASC,
	[module_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[users]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[users](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NULL,
	[email] [varchar](320) NOT NULL,
	[password_hash] [nvarchar](1000) NOT NULL,
	[status_id] [bigint] NULL,
	[failed_login_attempts] [int] NOT NULL,
	[locked_at] [datetimeoffset](7) NULL,
	[lock_reason_id] [bigint] NULL,
	[last_login_at] [datetimeoffset](7) NULL,
	[last_login_ip] [varchar](45) NULL,
	[password_changed_at] [datetimeoffset](7) NULL,
	[must_change_password] [bit] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_users] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[sensitive_data_access_logs](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NULL,
	[company_id] [bigint] NULL,
	[employee_id] [bigint] NULL,
	[data_type_id] [bigint] NULL,
	[access_type_id] [bigint] NULL,
	[business_purpose] [nvarchar](1000) NOT NULL,
	[request_id] [varchar](100) NULL,
	[ip_address] [varchar](45) NULL,
	[accessed_at] [datetimeoffset](7) NOT NULL,
 CONSTRAINT [PK_sensitive_data_access_logs] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[onboarding_tasks](
	[id] [bigint] NOT NULL,
	[onboarding_case_id] [bigint] NOT NULL,
	[task_code] [varchar](100) NOT NULL,
	[task_name] [nvarchar](200) NOT NULL,
	[description] [nvarchar](1000) NULL,
	[assigned_to_user_id] [bigint] NULL,
	[due_date] [date] NULL,
	[completed_at] [datetimeoffset](7) NULL,
	[status_id] [bigint] NOT NULL,
	[is_required] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_onboarding_tasks] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_onboarding_tasks_code] UNIQUE NONCLUSTERED
(
	[onboarding_case_id] ASC,
	[task_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_cases]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[onboarding_cases](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NULL,
	[employee_id] [bigint] NULL,
	[onboarding_no] [varchar](100) NOT NULL,
	[start_date] [date] NOT NULL,
	[status_id] [bigint] NOT NULL,
	[assigned_hr_user_id] [bigint] NOT NULL,
	[completed_at] [datetimeoffset](7) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_onboarding_cases] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_onboarding_cases_no] UNIQUE NONCLUSTERED
(
	[onboarding_no] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[job_vacancies]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[job_vacancies](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[position_id] [bigint] NOT NULL,
	[vacancy_code] [varchar](100) NOT NULL,
	[title] [nvarchar](200) NOT NULL,
	[description] [nvarchar](max) NULL,
	[openings] [int] NOT NULL,
	[status_id] [bigint] NOT NULL,
	[opening_date] [date] NOT NULL,
	[closing_date] [date] NULL,
	[hiring_manager_id] [bigint] NULL,
	[recruiter_user_id] [bigint] NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_job_vacancies] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_job_vacancies_code] UNIQUE NONCLUSTERED
(
	[vacancy_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[job_offers]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[job_offers](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[offer_no] [varchar](100) NOT NULL,
	[offer_date] [date] NOT NULL,
	[position_id] [bigint] NOT NULL,
	[proposed_start_date] [date] NULL,
	[basic_salary] [decimal](14, 2) NOT NULL,
	[status_id] [bigint] NOT NULL,
	[expiry_date] [date] NULL,
	[accepted_at] [datetimeoffset](7) NULL,
	[rejected_at] [datetimeoffset](7) NULL,
	[rejection_reason] [nvarchar](500) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_job_offers] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_job_offers_no] UNIQUE NONCLUSTERED
(
	[offer_no] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[job_applications]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[job_applications](
	[id] [bigint] NOT NULL,
	[vacancy_id] [bigint] NOT NULL,
	[applied_company_id] [bigint] NOT NULL,
	[applied_position_id] [bigint] NOT NULL,
	[application_no] [varchar](100) NOT NULL,
	[application_date] [datetimeoffset](7) NOT NULL,
	[status_id] [bigint] NOT NULL,
	[source_id] [bigint] NULL,
	[expected_salary] [decimal](14, 2) NULL,
	[notice_period_days] [int] NULL,
	[converted_employee_id] [bigint] NULL,
	[converted_at] [datetimeoffset](7) NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_job_applications] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_job_applications_no] UNIQUE NONCLUSTERED
(
	[application_no] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_statutory_profiles]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_statutory_profiles](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[encrypted_epf_no] [varbinary](max) NULL,
	[encrypted_socso_no] [varbinary](max) NULL,
	[encrypted_eis_no] [varbinary](max) NULL,
	[encrypted_income_tax_no] [varbinary](max) NULL,
	[tax_residency_id] [bigint] NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_statutory_profiles] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_employee_statutory_employee] UNIQUE NONCLUSTERED
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_salary_history]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_salary_history](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[effective_from] [date] NOT NULL,
	[effective_to] [date] NULL,
	[basic_salary] [decimal](14, 2) NOT NULL,
	[salary_type_id] [bigint] NOT NULL,
	[salary_change_reason_id] [bigint] NULL,
	[currency_code] [char](3) NOT NULL,
	[approved_by] [bigint] NULL,
	[approved_at] [datetimeoffset](7) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[created_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
 CONSTRAINT [PK_employee_salary_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_personal_profiles](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[encrypted_nric_or_passport] [varbinary](max) NULL,
	[nric_or_passport_blind_index] [varbinary](64) NULL,
	[passport_expiry_date] [date] NULL,
	[date_of_birth] [date] NULL,
	[gender_id] [bigint] NULL,
	[race_id] [bigint] NULL,
	[religion_id] [bigint] NULL,
	[nationality_id] [bigint] NULL,
	[marital_status_id] [bigint] NULL,
	[dependents_count] [int] NOT NULL,
	[disability_status] [bit] NOT NULL,
	[oku_registration_no] [nvarchar](100) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_personal_profiles] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_employee_personal_employee] UNIQUE NONCLUSTERED
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_exits]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_exits](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[exit_type_id] [bigint] NULL,
	[notice_date] [date] NULL,
	[last_working_date] [date] NULL,
	[exit_reason_id] [bigint] NULL,
	[interview_notes] [nvarchar](max) NULL,
	[clearance_status_id] [bigint] NULL,
	[approved_by] [bigint] NULL,
	[completed_at] [datetimeoffset](7) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_exits] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_emergency_contacts](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[contact_name] [nvarchar](200) NOT NULL,
	[relationship_id] [bigint] NULL,
	[contact_no] [varchar](50) NULL,
	[email] [varchar](320) NULL,
	[is_primary] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
 CONSTRAINT [PK_employee_emergency_contacts] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_documents]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_documents](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[document_type_id] [bigint] NULL,
	[file_object_key] [nvarchar](500) NOT NULL,
	[metadata] [nvarchar](max) NULL,
	[checksum] [varchar](255) NULL,
	[issue_date] [date] NULL,
	[expiry_date] [date] NULL,
	[verification_status_id] [bigint] NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_documents] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_employee_documents_file] UNIQUE NONCLUSTERED
(
	[file_object_key] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_dependents]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_dependents](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[full_name] [nvarchar](200) NOT NULL,
	[relationship_id] [bigint] NULL,
	[date_of_birth] [date] NULL,
	[encrypted_ic_or_passport] [varbinary](max) NULL,
	[is_nominee] [bit] NOT NULL,
	[nomination_percentage] [decimal](5, 2) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_dependents] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_change_history]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_change_history](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[change_type_id] [bigint] NOT NULL,
	[change_reason_id] [bigint] NULL,
	[field_name] [varchar](200) NOT NULL,
	[old_value] [nvarchar](max) NULL,
	[new_value] [nvarchar](max) NULL,
	[changed_by] [bigint] NULL,
	[changed_at] [datetimeoffset](7) NOT NULL,
 CONSTRAINT [PK_employee_change_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_bank_accounts](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[bank_name_id] [bigint] NULL,
	[account_holder_name] [nvarchar](200) NOT NULL,
	[encrypted_account_no] [varbinary](max) NULL,
	[account_no_last4] [char](4) NULL,
	[is_primary] [bit] NOT NULL,
	[valid_from] [date] NULL,
	[valid_until] [date] NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_bank_accounts] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[audit_logs]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[audit_logs](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NULL,
	[company_id] [bigint] NULL,
	[action_type_id] [bigint] NULL,
	[entity_type] [varchar](200) NOT NULL,
	[entity_id] [bigint] NULL,
	[action_description] [nvarchar](1000) NULL,
	[request_id] [varchar](100) NULL,
	[ip_address] [varchar](45) NULL,
	[user_agent] [nvarchar](1000) NULL,
	[metadata_json] [nvarchar](max) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
 CONSTRAINT [PK_audit_logs] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisal_status_history](
	[id] [bigint] NOT NULL,
	[appraisal_id] [bigint] NOT NULL,
	[old_status_id] [bigint] NULL,
	[new_status_id] [bigint] NOT NULL,
	[changed_by] [bigint] NULL,
	[changed_at] [datetimeoffset](7) NOT NULL,
	[remarks] [nvarchar](1000) NULL,
 CONSTRAINT [PK_appraisal_status_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisal_form_versions](
	[id] [bigint] NOT NULL,
	[appraisal_form_id] [bigint] NOT NULL,
	[version_no] [int] NOT NULL,
	[version_name] [nvarchar](200) NOT NULL,
	[status_id] [bigint] NOT NULL,
	[effective_from] [date] NOT NULL,
	[effective_to] [date] NULL,
	[published_at] [datetimeoffset](7) NULL,
	[published_by] [bigint] NULL,
	[is_immutable] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_appraisal_form_versions] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_appraisal_form_versions] UNIQUE NONCLUSTERED
(
	[appraisal_form_id] ASC,
	[version_no] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[application_interviews]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[application_interviews](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[round_no] [int] NOT NULL,
	[scheduled_start] [datetimeoffset](7) NOT NULL,
	[scheduled_end] [datetimeoffset](7) NOT NULL,
	[interview_type_id] [bigint] NULL,
	[location] [nvarchar](300) NULL,
	[meeting_url] [nvarchar](1000) NULL,
	[status_id] [bigint] NULL,
	[outcome_id] [bigint] NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_application_interviews] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[applicant_personal_details](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[full_name] [nvarchar](200) NOT NULL,
	[encrypted_nric_or_passport] [varbinary](max) NULL,
	[nric_or_passport_blind_index] [varbinary](64) NULL,
	[date_of_birth] [date] NULL,
	[gender_id] [bigint] NULL,
	[race_id] [bigint] NULL,
	[religion_id] [bigint] NULL,
	[nationality_id] [bigint] NULL,
	[marital_status_id] [bigint] NULL,
	[dependents_count] [int] NOT NULL,
	[address] [nvarchar](500) NULL,
	[personal_email] [varchar](320) NULL,
	[mobile_no] [varchar](50) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_applicant_personal_details] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_applicant_personal_application] UNIQUE NONCLUSTERED
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[applicant_education]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[applicant_education](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[education_level_id] [bigint] NOT NULL,
	[institution] [nvarchar](300) NOT NULL,
	[field_of_study] [nvarchar](300) NULL,
	[grade_or_cgpa] [varchar](50) NULL,
	[start_year] [int] NULL,
	[end_year] [int] NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_applicant_education] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[applicant_documents]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[applicant_documents](
	[id] [bigint] NOT NULL,
	[application_id] [bigint] NOT NULL,
	[document_type_id] [bigint] NULL,
	[file_object_key] [nvarchar](500) NOT NULL,
	[metadata] [nvarchar](max) NULL,
	[checksum] [varchar](255) NULL,
	[uploaded_at] [datetimeoffset](7) NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_applicant_documents] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_applicant_documents_file] UNIQUE NONCLUSTERED
(
	[file_object_key] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[account_lock_events]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[account_lock_events](
	[id] [bigint] NOT NULL,
	[user_id] [bigint] NOT NULL,
	[locked_at] [datetimeoffset](7) NOT NULL,
	[lock_reason_id] [bigint] NULL,
	[unlocked_at] [datetimeoffset](7) NULL,
	[unlocked_by] [bigint] NULL,
	[notes] [nvarchar](500) NULL,
 CONSTRAINT [PK_account_lock_events] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[reference_values]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[reference_values](
	[id] [bigint] NOT NULL,
	[reference_type_id] [bigint] NOT NULL,
	[company_id] [bigint] NULL,
	[value_code] [varchar](100) NOT NULL,
	[value_name] [nvarchar](200) NOT NULL,
	[description] [nvarchar](1000) NULL,
	[sort_order] [int] NOT NULL,
	[metadata] [nvarchar](max) NULL,
	[is_system] [bit] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_reference_values] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[system_settings]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[system_settings](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NULL,
	[setting_key] [varchar](150) NOT NULL,
	[value_json] [nvarchar](max) NOT NULL,
	[description] [nvarchar](500) NULL,
	[is_sensitive] [bit] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_system_settings] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_company_transfer_history](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[from_company_id] [bigint] NULL,
	[to_company_id] [bigint] NOT NULL,
	[from_branch_id] [bigint] NULL,
	[to_branch_id] [bigint] NOT NULL,
	[effective_date] [date] NOT NULL,
	[transfer_reason_id] [bigint] NULL,
	[approved_by] [bigint] NULL,
	[approved_at] [datetimeoffset](7) NULL,
	[remarks] [nvarchar](1000) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[created_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
 CONSTRAINT [PK_employee_company_transfer_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[branches]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[branches](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[branch_code] [varchar](50) NOT NULL,
	[branch_name] [nvarchar](200) NOT NULL,
	[address] [nvarchar](500) NULL,
	[state] [nvarchar](100) NULL,
	[country] [nvarchar](100) NULL,
	[site_type] [nvarchar](100) NULL,
	[city] [nvarchar](100) NULL,
	[phone] [varchar](50) NULL,
	[email] [varchar](320) NULL,
	[site_manager_id] [bigint] NULL,
	[effective_date] [date] NULL,
	[is_head_office] [bit] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_branches] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_branches_company_code] UNIQUE NONCLUSTERED
(
	[company_id] ASC,
	[branch_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[positions]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[positions](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[department_id] [bigint] NOT NULL,
	[job_grade_id] [bigint] NOT NULL,
	[position_code] [varchar](50) NOT NULL,
	[position_title] [nvarchar](200) NOT NULL,
	[reports_to_position_id] [bigint] NULL,
	[employment_category_id] [bigint] NULL,
	[job_description] [nvarchar](max) NULL,
	[minimum_headcount] [int] NOT NULL,
	[headcount_limit] [int] NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_positions] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_positions_company_code] UNIQUE NONCLUSTERED
(
	[company_id] ASC,
	[position_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employees](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[employee_no] [varchar](50) NOT NULL,
	[full_name] [nvarchar](200) NOT NULL,
	[preferred_name] [nvarchar](200) NULL,
	[date_of_joining] [date] NOT NULL,
	[confirmation_date] [date] NULL,
	[employment_type_id] [bigint] NULL,
	[status_id] [bigint] NULL,
	[position_id] [bigint] NOT NULL,
	[department_id] [bigint] NOT NULL,
	[job_grade_id] [bigint] NOT NULL,
	[superior_id] [bigint] NULL,
	[branch_id] [bigint] NOT NULL,
	[photo_url] [nvarchar](500) NULL,
	[resignation_date] [date] NULL,
	[last_working_date] [date] NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employees] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_employees_employee_no] UNIQUE NONCLUSTERED
(
	[employee_no] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[employee_assignment_history](
	[id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[branch_id] [bigint] NOT NULL,
	[department_id] [bigint] NOT NULL,
	[position_id] [bigint] NOT NULL,
	[job_grade_id] [bigint] NOT NULL,
	[superior_id] [bigint] NULL,
	[effective_from] [date] NOT NULL,
	[effective_to] [date] NULL,
	[change_reason_id] [bigint] NULL,
	[approved_by] [bigint] NULL,
	[remarks] [nvarchar](1000) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_employee_assignment_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisal_hr_actions](
	[id] [bigint] NOT NULL,
	[appraisal_id] [bigint] NOT NULL,
	[action_type_id] [bigint] NOT NULL,
	[action_status_id] [bigint] NOT NULL,
	[effective_date] [date] NULL,
	[previous_salary] [decimal](14, 2) NULL,
	[new_salary] [decimal](14, 2) NULL,
	[previous_position_id] [bigint] NULL,
	[new_position_id] [bigint] NULL,
	[previous_job_grade_id] [bigint] NULL,
	[new_job_grade_id] [bigint] NULL,
	[remarks] [nvarchar](1000) NULL,
	[decided_by] [bigint] NULL,
	[decided_at] [datetimeoffset](7) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_appraisal_hr_actions] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[job_grades]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[job_grades](
	[id] [bigint] NOT NULL,
	[grade_code] [varchar](50) NOT NULL,
	[grade_name] [nvarchar](200) NOT NULL,
	[grade_category_id] [bigint] NULL,
	[grade_level] [int] NOT NULL,
	[description] [nvarchar](2000) NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_job_grades] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_job_grades_code] UNIQUE NONCLUSTERED
(
	[grade_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisals]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisals](
	[id] [bigint] NOT NULL,
	[appraisal_cycle_id] [bigint] NOT NULL,
	[employee_id] [bigint] NOT NULL,
	[form_version_id] [bigint] NOT NULL,
	[supervisor_id] [bigint] NOT NULL,
	[status_id] [bigint] NOT NULL,
	[started_at] [datetimeoffset](7) NULL,
	[supervisor_submitted_at] [datetimeoffset](7) NULL,
	[hr_reviewed_at] [datetimeoffset](7) NULL,
	[total_score] [decimal](6, 2) NULL,
	[final_rating_id] [bigint] NULL,
	[employee_comments] [nvarchar](max) NULL,
	[supervisor_comments] [nvarchar](max) NULL,
	[hr_comments] [nvarchar](max) NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_appraisals] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_appraisals_cycle_employee] UNIQUE NONCLUSTERED
(
	[appraisal_cycle_id] ASC,
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[appraisal_cycles](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[cycle_code] [varchar](100) NOT NULL,
	[cycle_name] [nvarchar](200) NOT NULL,
	[period_start] [date] NOT NULL,
	[period_end] [date] NOT NULL,
	[status_id] [bigint] NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_appraisal_cycles] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_appraisal_cycles_code] UNIQUE NONCLUSTERED
(
	[company_id] ASC,
	[cycle_code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[company_job_grades]') AND type in (N'U'))
BEGIN
CREATE TABLE [dbo].[company_job_grades](
	[id] [bigint] NOT NULL,
	[company_id] [bigint] NOT NULL,
	[job_grade_id] [bigint] NOT NULL,
	[min_salary] [decimal](14, 2) NOT NULL,
	[max_salary] [decimal](14, 2) NOT NULL,
	[is_active] [bit] NOT NULL,
	[created_at] [datetimeoffset](7) NOT NULL,
	[updated_at] [datetimeoffset](7) NULL,
	[created_by] [bigint] NULL,
	[updated_by] [bigint] NULL,
	[row_version] [timestamp] NOT NULL,
	[deleted_at] [datetimeoffset](7) NULL,
 CONSTRAINT [PK_company_job_grades] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
 CONSTRAINT [UQ_company_job_grades] UNIQUE NONCLUSTERED
(
	[company_id] ASC,
	[job_grade_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
END
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[user_password_history]') AND name = N'IX_user_password_history_user')
CREATE NONCLUSTERED INDEX [IX_user_password_history_user] ON [dbo].[user_password_history]
(
	[user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[password_reset_tokens]') AND name = N'IX_password_reset_tokens_expires')
CREATE NONCLUSTERED INDEX [IX_password_reset_tokens_expires] ON [dbo].[password_reset_tokens]
(
	[expires_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[password_reset_tokens]') AND name = N'IX_password_reset_tokens_user')
CREATE NONCLUSTERED INDEX [IX_password_reset_tokens_user] ON [dbo].[password_reset_tokens]
(
	[user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[login_attempts_log]') AND name = N'IX_login_attempts_log_attempted_at')
CREATE NONCLUSTERED INDEX [IX_login_attempts_log_attempted_at] ON [dbo].[login_attempts_log]
(
	[attempted_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[login_attempts_log]') AND name = N'IX_login_attempts_log_user')
CREATE NONCLUSTERED INDEX [IX_login_attempts_log_user] ON [dbo].[login_attempts_log]
(
	[user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_scores]') AND name = N'IX_appraisal_scores_appraisal')
CREATE NONCLUSTERED INDEX [IX_appraisal_scores_appraisal] ON [dbo].[appraisal_scores]
(
	[appraisal_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_scores]') AND name = N'IX_appraisal_scores_criterion')
CREATE NONCLUSTERED INDEX [IX_appraisal_scores_criterion] ON [dbo].[appraisal_scores]
(
	[criterion_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]') AND name = N'IX_appraisal_form_criteria_version')
CREATE NONCLUSTERED INDEX [IX_appraisal_form_criteria_version] ON [dbo].[appraisal_form_criteria]
(
	[form_version_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[application_interviewers]') AND name = N'IX_application_interviewers_interview')
CREATE NONCLUSTERED INDEX [IX_application_interviewers_interview] ON [dbo].[application_interviewers]
(
	[interview_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[applicant_references]') AND name = N'IX_applicant_references_application')
CREATE NONCLUSTERED INDEX [IX_applicant_references_application] ON [dbo].[applicant_references]
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]') AND name = N'IX_applicant_employment_history_application')
CREATE NONCLUSTERED INDEX [IX_applicant_employment_history_application] ON [dbo].[applicant_employment_history]
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[user_roles]') AND name = N'IX_user_roles_role')
CREATE NONCLUSTERED INDEX [IX_user_roles_role] ON [dbo].[user_roles]
(
	[role_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[user_company_access]') AND name = N'IX_user_company_access_company')
CREATE NONCLUSTERED INDEX [IX_user_company_access_company] ON [dbo].[user_company_access]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[departments]') AND name = N'IX_departments_company')
CREATE NONCLUSTERED INDEX [IX_departments_company] ON [dbo].[departments]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[departments]') AND name = N'IX_departments_parent')
CREATE NONCLUSTERED INDEX [IX_departments_parent] ON [dbo].[departments]
(
	[parent_department_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[departments]') AND name = N'IX_departments_branch')
CREATE NONCLUSTERED INDEX [IX_departments_branch] ON [dbo].[departments]
(
	[branch_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[companies]') AND name = N'IX_companies_active')
CREATE NONCLUSTERED INDEX [IX_companies_active] ON [dbo].[companies]
(
	[is_active] ASC
)
WHERE ([is_active]=(1))
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_forms]') AND name = N'IX_appraisal_forms_company')
CREATE NONCLUSTERED INDEX [IX_appraisal_forms_company] ON [dbo].[appraisal_forms]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND name = N'IX_role_module_permissions_module')
CREATE NONCLUSTERED INDEX [IX_role_module_permissions_module] ON [dbo].[role_module_permissions]
(
	[module_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[users]') AND name = N'IX_users_active')
CREATE NONCLUSTERED INDEX [IX_users_active] ON [dbo].[users]
(
	[is_active] ASC
)
WHERE ([is_active]=(1))
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[users]') AND name = N'IX_users_deleted_at')
CREATE NONCLUSTERED INDEX [IX_users_deleted_at] ON [dbo].[users]
(
	[deleted_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[users]') AND name = N'IX_users_status')
CREATE NONCLUSTERED INDEX [IX_users_status] ON [dbo].[users]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[users]') AND name = N'UX_users_email')
CREATE UNIQUE NONCLUSTERED INDEX [UX_users_email] ON [dbo].[users]
(
	[email] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[users]') AND name = N'UX_users_employee')
CREATE UNIQUE NONCLUSTERED INDEX [UX_users_employee] ON [dbo].[users]
(
	[employee_id] ASC
)
WHERE ([employee_id] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]') AND name = N'IX_sensitive_access_accessed_at')
CREATE NONCLUSTERED INDEX [IX_sensitive_access_accessed_at] ON [dbo].[sensitive_data_access_logs]
(
	[accessed_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]') AND name = N'IX_sensitive_access_company')
CREATE NONCLUSTERED INDEX [IX_sensitive_access_company] ON [dbo].[sensitive_data_access_logs]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]') AND name = N'IX_sensitive_access_employee')
CREATE NONCLUSTERED INDEX [IX_sensitive_access_employee] ON [dbo].[sensitive_data_access_logs]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]') AND name = N'IX_sensitive_access_user')
CREATE NONCLUSTERED INDEX [IX_sensitive_access_user] ON [dbo].[sensitive_data_access_logs]
(
	[user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]') AND name = N'IX_onboarding_tasks_assigned_to')
CREATE NONCLUSTERED INDEX [IX_onboarding_tasks_assigned_to] ON [dbo].[onboarding_tasks]
(
	[assigned_to_user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]') AND name = N'IX_onboarding_tasks_case')
CREATE NONCLUSTERED INDEX [IX_onboarding_tasks_case] ON [dbo].[onboarding_tasks]
(
	[onboarding_case_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]') AND name = N'IX_onboarding_tasks_status')
CREATE NONCLUSTERED INDEX [IX_onboarding_tasks_status] ON [dbo].[onboarding_tasks]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_cases]') AND name = N'IX_onboarding_cases_application')
CREATE NONCLUSTERED INDEX [IX_onboarding_cases_application] ON [dbo].[onboarding_cases]
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_cases]') AND name = N'IX_onboarding_cases_employee')
CREATE NONCLUSTERED INDEX [IX_onboarding_cases_employee] ON [dbo].[onboarding_cases]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[onboarding_cases]') AND name = N'IX_onboarding_cases_status')
CREATE NONCLUSTERED INDEX [IX_onboarding_cases_status] ON [dbo].[onboarding_cases]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_vacancies]') AND name = N'IX_job_vacancies_company')
CREATE NONCLUSTERED INDEX [IX_job_vacancies_company] ON [dbo].[job_vacancies]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_vacancies]') AND name = N'IX_job_vacancies_hiring_manager')
CREATE NONCLUSTERED INDEX [IX_job_vacancies_hiring_manager] ON [dbo].[job_vacancies]
(
	[hiring_manager_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_vacancies]') AND name = N'IX_job_vacancies_position')
CREATE NONCLUSTERED INDEX [IX_job_vacancies_position] ON [dbo].[job_vacancies]
(
	[position_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_vacancies]') AND name = N'IX_job_vacancies_recruiter')
CREATE NONCLUSTERED INDEX [IX_job_vacancies_recruiter] ON [dbo].[job_vacancies]
(
	[recruiter_user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_vacancies]') AND name = N'IX_job_vacancies_status')
CREATE NONCLUSTERED INDEX [IX_job_vacancies_status] ON [dbo].[job_vacancies]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_offers]') AND name = N'IX_job_offers_application')
CREATE NONCLUSTERED INDEX [IX_job_offers_application] ON [dbo].[job_offers]
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_offers]') AND name = N'IX_job_offers_status')
CREATE NONCLUSTERED INDEX [IX_job_offers_status] ON [dbo].[job_offers]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_applications]') AND name = N'IX_job_applications_company')
CREATE NONCLUSTERED INDEX [IX_job_applications_company] ON [dbo].[job_applications]
(
	[applied_company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_applications]') AND name = N'IX_job_applications_position')
CREATE NONCLUSTERED INDEX [IX_job_applications_position] ON [dbo].[job_applications]
(
	[applied_position_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_applications]') AND name = N'IX_job_applications_source')
CREATE NONCLUSTERED INDEX [IX_job_applications_source] ON [dbo].[job_applications]
(
	[source_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_applications]') AND name = N'IX_job_applications_status')
CREATE NONCLUSTERED INDEX [IX_job_applications_status] ON [dbo].[job_applications]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_applications]') AND name = N'IX_job_applications_vacancy')
CREATE NONCLUSTERED INDEX [IX_job_applications_vacancy] ON [dbo].[job_applications]
(
	[vacancy_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_applications]') AND name = N'UX_job_applications_converted_employee')
CREATE UNIQUE NONCLUSTERED INDEX [UX_job_applications_converted_employee] ON [dbo].[job_applications]
(
	[converted_employee_id] ASC
)
WHERE ([converted_employee_id] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_statutory_profiles]') AND name = N'IX_employee_statutory_profiles_employee')
CREATE NONCLUSTERED INDEX [IX_employee_statutory_profiles_employee] ON [dbo].[employee_statutory_profiles]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_salary_history]') AND name = N'IX_employee_salary_history_approved_by')
CREATE NONCLUSTERED INDEX [IX_employee_salary_history_approved_by] ON [dbo].[employee_salary_history]
(
	[approved_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_salary_history]') AND name = N'IX_employee_salary_history_effective_from')
CREATE NONCLUSTERED INDEX [IX_employee_salary_history_effective_from] ON [dbo].[employee_salary_history]
(
	[effective_from] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_salary_history]') AND name = N'IX_employee_salary_history_employee')
CREATE NONCLUSTERED INDEX [IX_employee_salary_history_employee] ON [dbo].[employee_salary_history]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]') AND name = N'IX_employee_personal_profiles_blind_index')
CREATE NONCLUSTERED INDEX [IX_employee_personal_profiles_blind_index] ON [dbo].[employee_personal_profiles]
(
	[nric_or_passport_blind_index] ASC
)
WHERE ([nric_or_passport_blind_index] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_exits]') AND name = N'IX_employee_exits_employee')
CREATE NONCLUSTERED INDEX [IX_employee_exits_employee] ON [dbo].[employee_exits]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_exits]') AND name = N'IX_employee_exits_last_working_date')
CREATE NONCLUSTERED INDEX [IX_employee_exits_last_working_date] ON [dbo].[employee_exits]
(
	[last_working_date] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]') AND name = N'IX_employee_emergency_contacts_employee')
CREATE NONCLUSTERED INDEX [IX_employee_emergency_contacts_employee] ON [dbo].[employee_emergency_contacts]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]') AND name = N'UX_employee_emergency_primary')
CREATE UNIQUE NONCLUSTERED INDEX [UX_employee_emergency_primary] ON [dbo].[employee_emergency_contacts]
(
	[employee_id] ASC
)
WHERE ([is_primary]=(1))
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_documents]') AND name = N'IX_employee_documents_employee')
CREATE NONCLUSTERED INDEX [IX_employee_documents_employee] ON [dbo].[employee_documents]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_dependents]') AND name = N'IX_employee_dependents_employee')
CREATE NONCLUSTERED INDEX [IX_employee_dependents_employee] ON [dbo].[employee_dependents]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_change_history]') AND name = N'IX_employee_change_history_changed_at')
CREATE NONCLUSTERED INDEX [IX_employee_change_history_changed_at] ON [dbo].[employee_change_history]
(
	[changed_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_change_history]') AND name = N'IX_employee_change_history_changed_by')
CREATE NONCLUSTERED INDEX [IX_employee_change_history_changed_by] ON [dbo].[employee_change_history]
(
	[changed_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_change_history]') AND name = N'IX_employee_change_history_employee')
CREATE NONCLUSTERED INDEX [IX_employee_change_history_employee] ON [dbo].[employee_change_history]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]') AND name = N'IX_employee_bank_accounts_employee')
CREATE NONCLUSTERED INDEX [IX_employee_bank_accounts_employee] ON [dbo].[employee_bank_accounts]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]') AND name = N'UX_employee_bank_primary')
CREATE UNIQUE NONCLUSTERED INDEX [UX_employee_bank_primary] ON [dbo].[employee_bank_accounts]
(
	[employee_id] ASC
)
WHERE ([is_primary]=(1))
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[audit_logs]') AND name = N'IX_audit_logs_company')
CREATE NONCLUSTERED INDEX [IX_audit_logs_company] ON [dbo].[audit_logs]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[audit_logs]') AND name = N'IX_audit_logs_created_at')
CREATE NONCLUSTERED INDEX [IX_audit_logs_created_at] ON [dbo].[audit_logs]
(
	[created_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[audit_logs]') AND name = N'IX_audit_logs_entity')
CREATE NONCLUSTERED INDEX [IX_audit_logs_entity] ON [dbo].[audit_logs]
(
	[entity_type] ASC,
	[entity_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[audit_logs]') AND name = N'IX_audit_logs_request_id')
CREATE NONCLUSTERED INDEX [IX_audit_logs_request_id] ON [dbo].[audit_logs]
(
	[request_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[audit_logs]') AND name = N'IX_audit_logs_user')
CREATE NONCLUSTERED INDEX [IX_audit_logs_user] ON [dbo].[audit_logs]
(
	[user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]') AND name = N'IX_appraisal_status_history_appraisal')
CREATE NONCLUSTERED INDEX [IX_appraisal_status_history_appraisal] ON [dbo].[appraisal_status_history]
(
	[appraisal_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]') AND name = N'IX_appraisal_status_history_changed_at')
CREATE NONCLUSTERED INDEX [IX_appraisal_status_history_changed_at] ON [dbo].[appraisal_status_history]
(
	[changed_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]') AND name = N'IX_appraisal_form_versions_form')
CREATE NONCLUSTERED INDEX [IX_appraisal_form_versions_form] ON [dbo].[appraisal_form_versions]
(
	[appraisal_form_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]') AND name = N'IX_appraisal_form_versions_status')
CREATE NONCLUSTERED INDEX [IX_appraisal_form_versions_status] ON [dbo].[appraisal_form_versions]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[application_interviews]') AND name = N'IX_application_interviews_application')
CREATE NONCLUSTERED INDEX [IX_application_interviews_application] ON [dbo].[application_interviews]
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[application_interviews]') AND name = N'IX_application_interviews_start')
CREATE NONCLUSTERED INDEX [IX_application_interviews_start] ON [dbo].[application_interviews]
(
	[scheduled_start] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]') AND name = N'IX_applicant_personal_details_blind_index')
CREATE NONCLUSTERED INDEX [IX_applicant_personal_details_blind_index] ON [dbo].[applicant_personal_details]
(
	[nric_or_passport_blind_index] ASC
)
WHERE ([nric_or_passport_blind_index] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[applicant_education]') AND name = N'IX_applicant_education_application')
CREATE NONCLUSTERED INDEX [IX_applicant_education_application] ON [dbo].[applicant_education]
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[applicant_documents]') AND name = N'IX_applicant_documents_application')
CREATE NONCLUSTERED INDEX [IX_applicant_documents_application] ON [dbo].[applicant_documents]
(
	[application_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[account_lock_events]') AND name = N'IX_account_lock_events_locked_at')
CREATE NONCLUSTERED INDEX [IX_account_lock_events_locked_at] ON [dbo].[account_lock_events]
(
	[locked_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[account_lock_events]') AND name = N'IX_account_lock_events_user')
CREATE NONCLUSTERED INDEX [IX_account_lock_events_user] ON [dbo].[account_lock_events]
(
	[user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[reference_values]') AND name = N'IX_reference_values_company')
CREATE NONCLUSTERED INDEX [IX_reference_values_company] ON [dbo].[reference_values]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[reference_values]') AND name = N'IX_reference_values_reference_type')
CREATE NONCLUSTERED INDEX [IX_reference_values_reference_type] ON [dbo].[reference_values]
(
	[reference_type_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[reference_values]') AND name = N'UQ_reference_values_type_code')
CREATE UNIQUE NONCLUSTERED INDEX [UQ_reference_values_type_code] ON [dbo].[reference_values]
(
	[reference_type_id] ASC,
	[value_code] ASC
)
WHERE ([deleted_at] IS NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[system_settings]') AND name = N'IX_system_settings_company')
CREATE NONCLUSTERED INDEX [IX_system_settings_company] ON [dbo].[system_settings]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]') AND name = N'IX_employee_company_transfer_history_effective_date')
CREATE NONCLUSTERED INDEX [IX_employee_company_transfer_history_effective_date] ON [dbo].[employee_company_transfer_history]
(
	[effective_date] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]') AND name = N'IX_employee_company_transfer_history_employee')
CREATE NONCLUSTERED INDEX [IX_employee_company_transfer_history_employee] ON [dbo].[employee_company_transfer_history]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]') AND name = N'IX_employee_company_transfer_history_from_company')
CREATE NONCLUSTERED INDEX [IX_employee_company_transfer_history_from_company] ON [dbo].[employee_company_transfer_history]
(
	[from_company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]') AND name = N'IX_employee_company_transfer_history_to_company')
CREATE NONCLUSTERED INDEX [IX_employee_company_transfer_history_to_company] ON [dbo].[employee_company_transfer_history]
(
	[to_company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[branches]') AND name = N'IX_branches_company')
CREATE NONCLUSTERED INDEX [IX_branches_company] ON [dbo].[branches]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[positions]') AND name = N'IX_positions_company')
CREATE NONCLUSTERED INDEX [IX_positions_company] ON [dbo].[positions]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[positions]') AND name = N'IX_positions_department')
CREATE NONCLUSTERED INDEX [IX_positions_department] ON [dbo].[positions]
(
	[department_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[positions]') AND name = N'IX_positions_job_grade')
CREATE NONCLUSTERED INDEX [IX_positions_job_grade] ON [dbo].[positions]
(
	[job_grade_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[positions]') AND name = N'IX_positions_reports_to')
CREATE NONCLUSTERED INDEX [IX_positions_reports_to] ON [dbo].[positions]
(
	[reports_to_position_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[positions]') AND name = N'IX_positions_employment_category')
CREATE NONCLUSTERED INDEX [IX_positions_employment_category] ON [dbo].[positions]
(
	[employment_category_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_active')
CREATE NONCLUSTERED INDEX [IX_employees_active] ON [dbo].[employees]
(
	[company_id] ASC,
	[is_active] ASC
)
WHERE ([is_active]=(1))
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_branch')
CREATE NONCLUSTERED INDEX [IX_employees_branch] ON [dbo].[employees]
(
	[branch_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_company')
CREATE NONCLUSTERED INDEX [IX_employees_company] ON [dbo].[employees]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_department')
CREATE NONCLUSTERED INDEX [IX_employees_department] ON [dbo].[employees]
(
	[department_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_job_grade')
CREATE NONCLUSTERED INDEX [IX_employees_job_grade] ON [dbo].[employees]
(
	[job_grade_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_position')
CREATE NONCLUSTERED INDEX [IX_employees_position] ON [dbo].[employees]
(
	[position_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_status')
CREATE NONCLUSTERED INDEX [IX_employees_status] ON [dbo].[employees]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employees]') AND name = N'IX_employees_superior')
CREATE NONCLUSTERED INDEX [IX_employees_superior] ON [dbo].[employees]
(
	[superior_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]') AND name = N'IX_employee_assignment_history_company')
CREATE NONCLUSTERED INDEX [IX_employee_assignment_history_company] ON [dbo].[employee_assignment_history]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]') AND name = N'IX_employee_assignment_history_effective_from')
CREATE NONCLUSTERED INDEX [IX_employee_assignment_history_effective_from] ON [dbo].[employee_assignment_history]
(
	[effective_from] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]') AND name = N'IX_employee_assignment_history_employee')
CREATE NONCLUSTERED INDEX [IX_employee_assignment_history_employee] ON [dbo].[employee_assignment_history]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]') AND name = N'IX_appraisal_hr_actions_appraisal')
CREATE NONCLUSTERED INDEX [IX_appraisal_hr_actions_appraisal] ON [dbo].[appraisal_hr_actions]
(
	[appraisal_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]') AND name = N'IX_appraisal_hr_actions_decided_by')
CREATE NONCLUSTERED INDEX [IX_appraisal_hr_actions_decided_by] ON [dbo].[appraisal_hr_actions]
(
	[decided_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[job_grades]') AND name = N'IX_job_grades_category')
CREATE NONCLUSTERED INDEX [IX_job_grades_category] ON [dbo].[job_grades]
(
	[grade_category_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisals]') AND name = N'IX_appraisals_cycle')
CREATE NONCLUSTERED INDEX [IX_appraisals_cycle] ON [dbo].[appraisals]
(
	[appraisal_cycle_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisals]') AND name = N'IX_appraisals_employee')
CREATE NONCLUSTERED INDEX [IX_appraisals_employee] ON [dbo].[appraisals]
(
	[employee_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisals]') AND name = N'IX_appraisals_status')
CREATE NONCLUSTERED INDEX [IX_appraisals_status] ON [dbo].[appraisals]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisals]') AND name = N'IX_appraisals_supervisor')
CREATE NONCLUSTERED INDEX [IX_appraisals_supervisor] ON [dbo].[appraisals]
(
	[supervisor_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]') AND name = N'IX_appraisal_cycles_company')
CREATE NONCLUSTERED INDEX [IX_appraisal_cycles_company] ON [dbo].[appraisal_cycles]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]') AND name = N'IX_appraisal_cycles_status')
CREATE NONCLUSTERED INDEX [IX_appraisal_cycles_status] ON [dbo].[appraisal_cycles]
(
	[status_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[company_job_grades]') AND name = N'IX_company_job_grades_company')
CREATE NONCLUSTERED INDEX [IX_company_job_grades_company] ON [dbo].[company_job_grades]
(
	[company_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[company_job_grades]') AND name = N'IX_company_job_grades_job_grade')
CREATE NONCLUSTERED INDEX [IX_company_job_grades_job_grade] ON [dbo].[company_job_grades]
(
	[job_grade_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_user_password_history_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[user_password_history] ADD  CONSTRAINT [DF_user_password_history_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_user_password_history]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_password_history_set]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[user_password_history] ADD  CONSTRAINT [DF_password_history_set]  DEFAULT (sysdatetimeoffset()) FOR [set_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_password_reset_tokens_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[password_reset_tokens] ADD  CONSTRAINT [DF_password_reset_tokens_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_password_reset_tokens]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_login_attempts_log_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[login_attempts_log] ADD  CONSTRAINT [DF_login_attempts_log_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_login_attempts_log]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_login_attempts_attempted]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[login_attempts_log] ADD  CONSTRAINT [DF_login_attempts_attempted]  DEFAULT (sysdatetimeoffset()) FOR [attempted_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_contact_details_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_contact_details] ADD  CONSTRAINT [DF_employee_contact_details_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_contact_details]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_contact_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_contact_details] ADD  CONSTRAINT [DF_employee_contact_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_scores_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_scores] ADD  CONSTRAINT [DF_appraisal_scores_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisal_scores]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_scores_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_scores] ADD  CONSTRAINT [DF_appraisal_scores_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_form_criteria_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_form_criteria] ADD  CONSTRAINT [DF_appraisal_form_criteria_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisal_form_criteria]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]') AND c.name = N'is_required')
BEGIN
ALTER TABLE [dbo].[appraisal_form_criteria] ADD  DEFAULT ((1)) FOR [is_required]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_criteria_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_form_criteria] ADD  CONSTRAINT [DF_appraisal_criteria_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_application_interviewers_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[application_interviewers] ADD  CONSTRAINT [DF_application_interviewers_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_application_interviewers]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]') AND c.name = N'is_lead_interviewer')
BEGIN
ALTER TABLE [dbo].[application_interviewers] ADD  DEFAULT ((0)) FOR [is_lead_interviewer]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_application_interviewers_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[application_interviewers] ADD  CONSTRAINT [DF_application_interviewers_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_statutory_info_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_statutory_info] ADD  CONSTRAINT [DF_applicant_statutory_info_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_applicant_statutory_info]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_statutory_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_statutory_info] ADD  CONSTRAINT [DF_applicant_statutory_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_references_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_references] ADD  CONSTRAINT [DF_applicant_references_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_applicant_references]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[applicant_references]') AND c.name = N'consent_obtained')
BEGIN
ALTER TABLE [dbo].[applicant_references] ADD  DEFAULT ((0)) FOR [consent_obtained]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_references_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_references] ADD  CONSTRAINT [DF_applicant_references_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_employment_history_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_employment_history] ADD  CONSTRAINT [DF_applicant_employment_history_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_applicant_employment_history]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_employment_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_employment_history] ADD  CONSTRAINT [DF_applicant_employment_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_declarations_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_declarations] ADD  CONSTRAINT [DF_applicant_declarations_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_applicant_declarations]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_declarations_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_declarations] ADD  CONSTRAINT [DF_applicant_declarations_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_business_number_counters_updated_at]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[business_number_counters] ADD  CONSTRAINT [DF_business_number_counters_updated_at]  DEFAULT (sysdatetimeoffset()) FOR [updated_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_types_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_types] ADD  CONSTRAINT [DF_reference_types_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_reference_types]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_types_system]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_types] ADD  CONSTRAINT [DF_reference_types_system]  DEFAULT ((0)) FOR [is_system]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_types_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_types] ADD  CONSTRAINT [DF_reference_types_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_types_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_types] ADD  CONSTRAINT [DF_reference_types_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_modules_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[modules] ADD  CONSTRAINT [DF_modules_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_modules]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_modules_sort]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[modules] ADD  CONSTRAINT [DF_modules_sort]  DEFAULT ((0)) FOR [sort_order]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_modules_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[modules] ADD  CONSTRAINT [DF_modules_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_modules_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[modules] ADD  CONSTRAINT [DF_modules_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_user_roles_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[user_roles] ADD  CONSTRAINT [DF_user_roles_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_user_roles]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[user_roles]') AND c.name = N'is_primary')
BEGIN
ALTER TABLE [dbo].[user_roles] ADD  DEFAULT ((0)) FOR [is_primary]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_roles_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[roles] ADD  CONSTRAINT [DF_roles_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_roles]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_roles_system]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[roles] ADD  CONSTRAINT [DF_roles_system]  DEFAULT ((0)) FOR [is_system_role]
END
GO
IF COL_LENGTH(N'dbo.roles', N'is_cross_company') IS NOT NULL
AND NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_roles_cross_company]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[roles] ADD  CONSTRAINT [DF_roles_cross_company]  DEFAULT ((0)) FOR [is_cross_company]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_roles_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[roles] ADD  CONSTRAINT [DF_roles_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_roles_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[roles] ADD  CONSTRAINT [DF_roles_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_user_company_access_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[user_company_access] ADD  CONSTRAINT [DF_user_company_access_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_user_company_access]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[user_company_access]') AND c.name = N'is_default')
BEGIN
ALTER TABLE [dbo].[user_company_access] ADD  DEFAULT ((0)) FOR [is_default]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_departments_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[departments] ADD  CONSTRAINT [DF_departments_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_departments]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_departments_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[departments] ADD  CONSTRAINT [DF_departments_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_departments_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[departments] ADD  CONSTRAINT [DF_departments_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_companies_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[companies] ADD  CONSTRAINT [DF_companies_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_companies]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_companies_currency]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[companies] ADD  CONSTRAINT [DF_companies_currency]  DEFAULT ('MYR') FOR [default_currency_code]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_companies_timezone]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[companies] ADD  CONSTRAINT [DF_companies_timezone]  DEFAULT ('Asia/Kuala_Lumpur') FOR [timezone]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_companies_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[companies] ADD  CONSTRAINT [DF_companies_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_companies_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[companies] ADD  CONSTRAINT [DF_companies_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_forms_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_forms] ADD  CONSTRAINT [DF_appraisal_forms_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisal_forms]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[appraisal_forms]') AND c.name = N'is_active')
BEGIN
ALTER TABLE [dbo].[appraisal_forms] ADD  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_forms_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_forms] ADD  CONSTRAINT [DF_appraisal_forms_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_role_module_permissions_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  CONSTRAINT [DF_role_module_permissions_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_role_module_permissions]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND c.name = N'can_view')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  DEFAULT ((0)) FOR [can_view]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND c.name = N'can_create')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  DEFAULT ((0)) FOR [can_create]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND c.name = N'can_edit')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  DEFAULT ((0)) FOR [can_edit]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND c.name = N'can_delete')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  DEFAULT ((0)) FOR [can_delete]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND c.name = N'can_approve')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  DEFAULT ((0)) FOR [can_approve]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND c.name = N'can_export')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  DEFAULT ((0)) FOR [can_export]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]') AND c.name = N'can_view_sensitive')
BEGIN
ALTER TABLE [dbo].[role_module_permissions] ADD  DEFAULT ((0)) FOR [can_view_sensitive]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_users_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[users] ADD  CONSTRAINT [DF_users_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_users]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_users_failed]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[users] ADD  CONSTRAINT [DF_users_failed]  DEFAULT ((0)) FOR [failed_login_attempts]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_users_change_password]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[users] ADD  CONSTRAINT [DF_users_change_password]  DEFAULT ((0)) FOR [must_change_password]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_users_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[users] ADD  CONSTRAINT [DF_users_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_users_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[users] ADD  CONSTRAINT [DF_users_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_sensitive_data_access_logs_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[sensitive_data_access_logs] ADD  CONSTRAINT [DF_sensitive_data_access_logs_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_sensitive_data_access_logs]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_sensitive_access_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[sensitive_data_access_logs] ADD  CONSTRAINT [DF_sensitive_access_created]  DEFAULT (sysdatetimeoffset()) FOR [accessed_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_onboarding_tasks_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[onboarding_tasks] ADD  CONSTRAINT [DF_onboarding_tasks_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_onboarding_tasks]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]') AND c.name = N'is_required')
BEGIN
ALTER TABLE [dbo].[onboarding_tasks] ADD  DEFAULT ((1)) FOR [is_required]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_onboarding_tasks_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[onboarding_tasks] ADD  CONSTRAINT [DF_onboarding_tasks_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_onboarding_cases_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[onboarding_cases] ADD  CONSTRAINT [DF_onboarding_cases_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_onboarding_cases]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_onboarding_cases_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[onboarding_cases] ADD  CONSTRAINT [DF_onboarding_cases_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_vacancies_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_vacancies] ADD  CONSTRAINT [DF_job_vacancies_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_job_vacancies]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]') AND c.name = N'is_active')
BEGIN
ALTER TABLE [dbo].[job_vacancies] ADD  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_vacancies_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_vacancies] ADD  CONSTRAINT [DF_job_vacancies_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_offers_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_offers] ADD  CONSTRAINT [DF_job_offers_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_job_offers]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_offers_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_offers] ADD  CONSTRAINT [DF_job_offers_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_applications_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_applications] ADD  CONSTRAINT [DF_job_applications_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_job_applications]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_applications_date]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_applications] ADD  CONSTRAINT [DF_job_applications_date]  DEFAULT (sysdatetimeoffset()) FOR [application_date]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[job_applications]') AND c.name = N'is_active')
BEGIN
ALTER TABLE [dbo].[job_applications] ADD  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_applications_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_applications] ADD  CONSTRAINT [DF_job_applications_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_statutory_profiles_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_statutory_profiles] ADD  CONSTRAINT [DF_employee_statutory_profiles_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_statutory_profiles]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_statutory_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_statutory_profiles] ADD  CONSTRAINT [DF_employee_statutory_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_salary_history_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_salary_history] ADD  CONSTRAINT [DF_employee_salary_history_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_salary_history]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]') AND c.name = N'currency_code')
BEGIN
ALTER TABLE [dbo].[employee_salary_history] ADD  DEFAULT ('MYR') FOR [currency_code]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_salary_history_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_salary_history] ADD  CONSTRAINT [DF_employee_salary_history_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_personal_profiles_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_personal_profiles] ADD  CONSTRAINT [DF_employee_personal_profiles_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_personal_profiles]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]') AND c.name = N'dependents_count')
BEGIN
ALTER TABLE [dbo].[employee_personal_profiles] ADD  DEFAULT ((0)) FOR [dependents_count]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]') AND c.name = N'disability_status')
BEGIN
ALTER TABLE [dbo].[employee_personal_profiles] ADD  DEFAULT ((0)) FOR [disability_status]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_personal_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_personal_profiles] ADD  CONSTRAINT [DF_employee_personal_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_exits_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_exits] ADD  CONSTRAINT [DF_employee_exits_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_exits]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_exits_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_exits] ADD  CONSTRAINT [DF_employee_exits_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_emergency_contacts_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_emergency_contacts] ADD  CONSTRAINT [DF_employee_emergency_contacts_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_emergency_contacts]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]') AND c.name = N'is_primary')
BEGIN
ALTER TABLE [dbo].[employee_emergency_contacts] ADD  DEFAULT ((0)) FOR [is_primary]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_emergency_contacts_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_emergency_contacts] ADD  CONSTRAINT [DF_emergency_contacts_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_documents_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_documents] ADD  CONSTRAINT [DF_employee_documents_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_documents]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_documents_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_documents] ADD  CONSTRAINT [DF_employee_documents_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_dependents_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_dependents] ADD  CONSTRAINT [DF_employee_dependents_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_dependents]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[employee_dependents]') AND c.name = N'is_nominee')
BEGIN
ALTER TABLE [dbo].[employee_dependents] ADD  DEFAULT ((0)) FOR [is_nominee]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_dependents_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_dependents] ADD  CONSTRAINT [DF_employee_dependents_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_change_history_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_change_history] ADD  CONSTRAINT [DF_employee_change_history_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_change_history]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_change_history_changed]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_change_history] ADD  CONSTRAINT [DF_employee_change_history_changed]  DEFAULT (sysdatetimeoffset()) FOR [changed_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_bank_accounts_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_bank_accounts] ADD  CONSTRAINT [DF_employee_bank_accounts_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_bank_accounts]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]') AND c.name = N'is_primary')
BEGIN
ALTER TABLE [dbo].[employee_bank_accounts] ADD  DEFAULT ((0)) FOR [is_primary]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_bank_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_bank_accounts] ADD  CONSTRAINT [DF_employee_bank_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_audit_logs_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[audit_logs] ADD  CONSTRAINT [DF_audit_logs_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_audit_logs]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_audit_logs_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[audit_logs] ADD  CONSTRAINT [DF_audit_logs_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_status_history_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_status_history] ADD  CONSTRAINT [DF_appraisal_status_history_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisal_status_history]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_form_versions_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_form_versions] ADD  CONSTRAINT [DF_appraisal_form_versions_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisal_form_versions]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]') AND c.name = N'is_immutable')
BEGIN
ALTER TABLE [dbo].[appraisal_form_versions] ADD  DEFAULT ((0)) FOR [is_immutable]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_versions_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_form_versions] ADD  CONSTRAINT [DF_appraisal_versions_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_application_interviews_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[application_interviews] ADD  CONSTRAINT [DF_application_interviews_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_application_interviews]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_application_interviews_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[application_interviews] ADD  CONSTRAINT [DF_application_interviews_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_personal_details_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_personal_details] ADD  CONSTRAINT [DF_applicant_personal_details_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_applicant_personal_details]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]') AND c.name = N'dependents_count')
BEGIN
ALTER TABLE [dbo].[applicant_personal_details] ADD  DEFAULT ((0)) FOR [dependents_count]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_personal_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_personal_details] ADD  CONSTRAINT [DF_applicant_personal_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_education_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_education] ADD  CONSTRAINT [DF_applicant_education_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_applicant_education]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_education_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_education] ADD  CONSTRAINT [DF_applicant_education_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_documents_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_documents] ADD  CONSTRAINT [DF_applicant_documents_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_applicant_documents]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_documents_uploaded]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_documents] ADD  CONSTRAINT [DF_applicant_documents_uploaded]  DEFAULT (sysdatetimeoffset()) FOR [uploaded_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_applicant_documents_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[applicant_documents] ADD  CONSTRAINT [DF_applicant_documents_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_account_lock_events_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[account_lock_events] ADD  CONSTRAINT [DF_account_lock_events_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_account_lock_events]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_values_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_values] ADD  CONSTRAINT [DF_reference_values_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_reference_values]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_values_sort]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_values] ADD  CONSTRAINT [DF_reference_values_sort]  DEFAULT ((0)) FOR [sort_order]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_values_system]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_values] ADD  CONSTRAINT [DF_reference_values_system]  DEFAULT ((0)) FOR [is_system]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_values_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_values] ADD  CONSTRAINT [DF_reference_values_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_reference_values_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[reference_values] ADD  CONSTRAINT [DF_reference_values_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_system_settings_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[system_settings] ADD  CONSTRAINT [DF_system_settings_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_system_settings]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_system_settings_sensitive]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[system_settings] ADD  CONSTRAINT [DF_system_settings_sensitive]  DEFAULT ((0)) FOR [is_sensitive]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_system_settings_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[system_settings] ADD  CONSTRAINT [DF_system_settings_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_system_settings_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[system_settings] ADD  CONSTRAINT [DF_system_settings_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_company_transfer_history_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_company_transfer_history] ADD  CONSTRAINT [DF_employee_company_transfer_history_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_company_transfer_history]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_transfer_history_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_company_transfer_history] ADD  CONSTRAINT [DF_employee_transfer_history_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_branches_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[branches] ADD  CONSTRAINT [DF_branches_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_branches]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_branches_head_office]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[branches] ADD  CONSTRAINT [DF_branches_head_office]  DEFAULT ((0)) FOR [is_head_office]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_branches_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[branches] ADD  CONSTRAINT [DF_branches_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_branches_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[branches] ADD  CONSTRAINT [DF_branches_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_positions_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[positions] ADD  CONSTRAINT [DF_positions_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_positions]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_positions_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[positions] ADD  CONSTRAINT [DF_positions_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[positions]') AND c.name = N'minimum_headcount')
BEGIN
ALTER TABLE [dbo].[positions] ADD CONSTRAINT [DF_positions_minimum_headcount] DEFAULT ((0)) FOR [minimum_headcount]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_positions_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[positions] ADD  CONSTRAINT [DF_positions_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employees_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employees] ADD  CONSTRAINT [DF_employees_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employees]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[employees]') AND c.name = N'is_active')
BEGIN
ALTER TABLE [dbo].[employees] ADD  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employees_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employees] ADD  CONSTRAINT [DF_employees_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_employee_assignment_history_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_assignment_history] ADD  CONSTRAINT [DF_employee_assignment_history_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_assignment_history]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_assignment_history_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[employee_assignment_history] ADD  CONSTRAINT [DF_assignment_history_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_hr_actions_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_hr_actions] ADD  CONSTRAINT [DF_appraisal_hr_actions_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisal_hr_actions]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_hr_actions_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_hr_actions] ADD  CONSTRAINT [DF_appraisal_hr_actions_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_grades_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_grades] ADD  CONSTRAINT [DF_job_grades_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_job_grades]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_grades_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_grades] ADD  CONSTRAINT [DF_job_grades_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_job_grades_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[job_grades] ADD  CONSTRAINT [DF_job_grades_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisals_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisals] ADD  CONSTRAINT [DF_appraisals_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisals]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisals_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisals] ADD  CONSTRAINT [DF_appraisals_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_cycles_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_cycles] ADD  CONSTRAINT [DF_appraisal_cycles_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_appraisal_cycles]) FOR [id]
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]') AND c.name = N'is_active')
BEGIN
ALTER TABLE [dbo].[appraisal_cycles] ADD  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_appraisal_cycles_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[appraisal_cycles] ADD  CONSTRAINT [DF_appraisal_cycles_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_company_job_grades_id]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[company_job_grades] ADD  CONSTRAINT [DF_company_job_grades_id]  DEFAULT (NEXT VALUE FOR [dbo].[seq_company_job_grades]) FOR [id]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_company_job_grades_active]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[company_job_grades] ADD  CONSTRAINT [DF_company_job_grades_active]  DEFAULT ((1)) FOR [is_active]
END
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[DF_company_job_grades_created]') AND type = 'D')
BEGIN
ALTER TABLE [dbo].[company_job_grades] ADD  CONSTRAINT [DF_company_job_grades_created]  DEFAULT (sysdatetimeoffset()) FOR [created_at]
END
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_password_history_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_password_history]'))
ALTER TABLE [dbo].[user_password_history]  WITH CHECK ADD  CONSTRAINT [FK_user_password_history_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_password_history_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_password_history]'))
ALTER TABLE [dbo].[user_password_history] CHECK CONSTRAINT [FK_user_password_history_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_password_reset_tokens_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[password_reset_tokens]'))
ALTER TABLE [dbo].[password_reset_tokens]  WITH CHECK ADD  CONSTRAINT [FK_password_reset_tokens_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_password_reset_tokens_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[password_reset_tokens]'))
ALTER TABLE [dbo].[password_reset_tokens] CHECK CONSTRAINT [FK_password_reset_tokens_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_login_attempts_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[login_attempts_log]'))
ALTER TABLE [dbo].[login_attempts_log]  WITH CHECK ADD  CONSTRAINT [FK_login_attempts_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_login_attempts_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[login_attempts_log]'))
ALTER TABLE [dbo].[login_attempts_log] CHECK CONSTRAINT [FK_login_attempts_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_contact_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_contact_details]'))
ALTER TABLE [dbo].[employee_contact_details]  WITH CHECK ADD  CONSTRAINT [FK_employee_contact_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_contact_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_contact_details]'))
ALTER TABLE [dbo].[employee_contact_details] CHECK CONSTRAINT [FK_employee_contact_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_scores_appraisal]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_scores_appraisal] FOREIGN KEY([appraisal_id])
REFERENCES [dbo].[appraisals] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_scores_appraisal]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores] CHECK CONSTRAINT [FK_appraisal_scores_appraisal]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_scores_criterion]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_scores_criterion] FOREIGN KEY([criterion_id])
REFERENCES [dbo].[appraisal_form_criteria] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_scores_criterion]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores] CHECK CONSTRAINT [FK_appraisal_scores_criterion]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_criteria_version]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]'))
ALTER TABLE [dbo].[appraisal_form_criteria]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_criteria_version] FOREIGN KEY([form_version_id])
REFERENCES [dbo].[appraisal_form_versions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_criteria_version]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]'))
ALTER TABLE [dbo].[appraisal_form_criteria] CHECK CONSTRAINT [FK_appraisal_criteria_version]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviewers_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers]  WITH CHECK ADD  CONSTRAINT [FK_application_interviewers_employee] FOREIGN KEY([interviewer_employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviewers_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers] CHECK CONSTRAINT [FK_application_interviewers_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviewers_interview]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers]  WITH CHECK ADD  CONSTRAINT [FK_application_interviewers_interview] FOREIGN KEY([interview_id])
REFERENCES [dbo].[application_interviews] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviewers_interview]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers] CHECK CONSTRAINT [FK_application_interviewers_interview]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviewers_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers]  WITH CHECK ADD  CONSTRAINT [FK_application_interviewers_user] FOREIGN KEY([interviewer_user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviewers_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers] CHECK CONSTRAINT [FK_application_interviewers_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_statutory_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_statutory_info]'))
ALTER TABLE [dbo].[applicant_statutory_info]  WITH CHECK ADD  CONSTRAINT [FK_applicant_statutory_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_statutory_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_statutory_info]'))
ALTER TABLE [dbo].[applicant_statutory_info] CHECK CONSTRAINT [FK_applicant_statutory_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_references_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_references]'))
ALTER TABLE [dbo].[applicant_references]  WITH CHECK ADD  CONSTRAINT [FK_applicant_references_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_references_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_references]'))
ALTER TABLE [dbo].[applicant_references] CHECK CONSTRAINT [FK_applicant_references_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_employment_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]'))
ALTER TABLE [dbo].[applicant_employment_history]  WITH CHECK ADD  CONSTRAINT [FK_applicant_employment_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_employment_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]'))
ALTER TABLE [dbo].[applicant_employment_history] CHECK CONSTRAINT [FK_applicant_employment_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_declarations_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_declarations]'))
ALTER TABLE [dbo].[applicant_declarations]  WITH CHECK ADD  CONSTRAINT [FK_applicant_declarations_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_declarations_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_declarations]'))
ALTER TABLE [dbo].[applicant_declarations] CHECK CONSTRAINT [FK_applicant_declarations_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_modules_parent]') AND parent_object_id = OBJECT_ID(N'[dbo].[modules]'))
ALTER TABLE [dbo].[modules]  WITH CHECK ADD  CONSTRAINT [FK_modules_parent] FOREIGN KEY([parent_module_id])
REFERENCES [dbo].[modules] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_modules_parent]') AND parent_object_id = OBJECT_ID(N'[dbo].[modules]'))
ALTER TABLE [dbo].[modules] CHECK CONSTRAINT [FK_modules_parent]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_roles_role]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_roles]'))
ALTER TABLE [dbo].[user_roles]  WITH CHECK ADD  CONSTRAINT [FK_user_roles_role] FOREIGN KEY([role_id])
REFERENCES [dbo].[roles] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_roles_role]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_roles]'))
ALTER TABLE [dbo].[user_roles] CHECK CONSTRAINT [FK_user_roles_role]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_roles_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_roles]'))
ALTER TABLE [dbo].[user_roles]  WITH CHECK ADD  CONSTRAINT [FK_user_roles_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_roles_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_roles]'))
ALTER TABLE [dbo].[user_roles] CHECK CONSTRAINT [FK_user_roles_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_company_access_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_company_access]'))
ALTER TABLE [dbo].[user_company_access]  WITH CHECK ADD  CONSTRAINT [FK_user_company_access_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_company_access_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_company_access]'))
ALTER TABLE [dbo].[user_company_access] CHECK CONSTRAINT [FK_user_company_access_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_company_access_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_company_access]'))
ALTER TABLE [dbo].[user_company_access]  WITH CHECK ADD  CONSTRAINT [FK_user_company_access_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_user_company_access_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_company_access]'))
ALTER TABLE [dbo].[user_company_access] CHECK CONSTRAINT [FK_user_company_access_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments]  WITH CHECK ADD  CONSTRAINT [FK_departments_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments] CHECK CONSTRAINT [FK_departments_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments] WITH CHECK ADD CONSTRAINT [FK_departments_branch] FOREIGN KEY([branch_id])
REFERENCES [dbo].[branches] ([id])
GO
IF EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments] CHECK CONSTRAINT [FK_departments_branch]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_head]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments]  WITH CHECK ADD  CONSTRAINT [FK_departments_head] FOREIGN KEY([department_head_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_head]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments] CHECK CONSTRAINT [FK_departments_head]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_parent]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments]  WITH CHECK ADD  CONSTRAINT [FK_departments_parent] FOREIGN KEY([parent_department_id])
REFERENCES [dbo].[departments] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_departments_parent]') AND parent_object_id = OBJECT_ID(N'[dbo].[departments]'))
ALTER TABLE [dbo].[departments] CHECK CONSTRAINT [FK_departments_parent]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_forms_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_forms]'))
ALTER TABLE [dbo].[appraisal_forms]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_forms_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_forms_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_forms]'))
ALTER TABLE [dbo].[appraisal_forms] CHECK CONSTRAINT [FK_appraisal_forms_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_role_module_permissions_module]') AND parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]'))
ALTER TABLE [dbo].[role_module_permissions]  WITH CHECK ADD  CONSTRAINT [FK_role_module_permissions_module] FOREIGN KEY([module_id])
REFERENCES [dbo].[modules] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_role_module_permissions_module]') AND parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]'))
ALTER TABLE [dbo].[role_module_permissions] CHECK CONSTRAINT [FK_role_module_permissions_module]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_role_module_permissions_role]') AND parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]'))
ALTER TABLE [dbo].[role_module_permissions]  WITH CHECK ADD  CONSTRAINT [FK_role_module_permissions_role] FOREIGN KEY([role_id])
REFERENCES [dbo].[roles] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_role_module_permissions_role]') AND parent_object_id = OBJECT_ID(N'[dbo].[role_module_permissions]'))
ALTER TABLE [dbo].[role_module_permissions] CHECK CONSTRAINT [FK_role_module_permissions_role]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_users_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[users]'))
ALTER TABLE [dbo].[users]  WITH CHECK ADD  CONSTRAINT [FK_users_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_users_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[users]'))
ALTER TABLE [dbo].[users] CHECK CONSTRAINT [FK_users_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_users_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[users]'))
ALTER TABLE [dbo].[users]  WITH CHECK ADD  CONSTRAINT [FK_users_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_users_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[users]'))
ALTER TABLE [dbo].[users] CHECK CONSTRAINT [FK_users_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs]  WITH CHECK ADD  CONSTRAINT [FK_sensitive_access_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs] CHECK CONSTRAINT [FK_sensitive_access_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_data_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs]  WITH CHECK ADD  CONSTRAINT [FK_sensitive_access_data_type] FOREIGN KEY([data_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_data_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs] CHECK CONSTRAINT [FK_sensitive_access_data_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs]  WITH CHECK ADD  CONSTRAINT [FK_sensitive_access_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs] CHECK CONSTRAINT [FK_sensitive_access_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs]  WITH CHECK ADD  CONSTRAINT [FK_sensitive_access_type] FOREIGN KEY([access_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs] CHECK CONSTRAINT [FK_sensitive_access_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs]  WITH CHECK ADD  CONSTRAINT [FK_sensitive_access_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_sensitive_access_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[sensitive_data_access_logs]'))
ALTER TABLE [dbo].[sensitive_data_access_logs] CHECK CONSTRAINT [FK_sensitive_access_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_tasks_case]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]'))
ALTER TABLE [dbo].[onboarding_tasks]  WITH CHECK ADD  CONSTRAINT [FK_onboarding_tasks_case] FOREIGN KEY([onboarding_case_id])
REFERENCES [dbo].[onboarding_cases] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_tasks_case]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]'))
ALTER TABLE [dbo].[onboarding_tasks] CHECK CONSTRAINT [FK_onboarding_tasks_case]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_tasks_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]'))
ALTER TABLE [dbo].[onboarding_tasks]  WITH CHECK ADD  CONSTRAINT [FK_onboarding_tasks_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_tasks_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]'))
ALTER TABLE [dbo].[onboarding_tasks] CHECK CONSTRAINT [FK_onboarding_tasks_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_tasks_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]'))
ALTER TABLE [dbo].[onboarding_tasks]  WITH CHECK ADD  CONSTRAINT [FK_onboarding_tasks_user] FOREIGN KEY([assigned_to_user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_tasks_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_tasks]'))
ALTER TABLE [dbo].[onboarding_tasks] CHECK CONSTRAINT [FK_onboarding_tasks_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases]  WITH CHECK ADD  CONSTRAINT [FK_onboarding_cases_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases] CHECK CONSTRAINT [FK_onboarding_cases_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases]  WITH CHECK ADD  CONSTRAINT [FK_onboarding_cases_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases] CHECK CONSTRAINT [FK_onboarding_cases_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_hr_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases]  WITH CHECK ADD  CONSTRAINT [FK_onboarding_cases_hr_user] FOREIGN KEY([assigned_hr_user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_hr_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases] CHECK CONSTRAINT [FK_onboarding_cases_hr_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases]  WITH CHECK ADD  CONSTRAINT [FK_onboarding_cases_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_onboarding_cases_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[onboarding_cases]'))
ALTER TABLE [dbo].[onboarding_cases] CHECK CONSTRAINT [FK_onboarding_cases_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies]  WITH CHECK ADD  CONSTRAINT [FK_job_vacancies_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies] CHECK CONSTRAINT [FK_job_vacancies_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_manager]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies]  WITH CHECK ADD  CONSTRAINT [FK_job_vacancies_manager] FOREIGN KEY([hiring_manager_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_manager]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies] CHECK CONSTRAINT [FK_job_vacancies_manager]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies]  WITH CHECK ADD  CONSTRAINT [FK_job_vacancies_position] FOREIGN KEY([position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies] CHECK CONSTRAINT [FK_job_vacancies_position]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_recruiter]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies]  WITH CHECK ADD  CONSTRAINT [FK_job_vacancies_recruiter] FOREIGN KEY([recruiter_user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_recruiter]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies] CHECK CONSTRAINT [FK_job_vacancies_recruiter]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies]  WITH CHECK ADD  CONSTRAINT [FK_job_vacancies_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_vacancies_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies] CHECK CONSTRAINT [FK_job_vacancies_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_offers_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers]  WITH CHECK ADD  CONSTRAINT [FK_job_offers_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_offers_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers] CHECK CONSTRAINT [FK_job_offers_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_offers_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers]  WITH CHECK ADD  CONSTRAINT [FK_job_offers_position] FOREIGN KEY([position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_offers_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers] CHECK CONSTRAINT [FK_job_offers_position]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_offers_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers]  WITH CHECK ADD  CONSTRAINT [FK_job_offers_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_offers_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers] CHECK CONSTRAINT [FK_job_offers_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [FK_job_applications_company] FOREIGN KEY([applied_company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [FK_job_applications_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [FK_job_applications_employee] FOREIGN KEY([converted_employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [FK_job_applications_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [FK_job_applications_position] FOREIGN KEY([applied_position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [FK_job_applications_position]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_source]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [FK_job_applications_source] FOREIGN KEY([source_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_source]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [FK_job_applications_source]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [FK_job_applications_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [FK_job_applications_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_vacancy]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [FK_job_applications_vacancy] FOREIGN KEY([vacancy_id])
REFERENCES [dbo].[job_vacancies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_applications_vacancy]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [FK_job_applications_vacancy]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_statutory_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_statutory_profiles]'))
ALTER TABLE [dbo].[employee_statutory_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_statutory_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_statutory_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_statutory_profiles]'))
ALTER TABLE [dbo].[employee_statutory_profiles] CHECK CONSTRAINT [FK_employee_statutory_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_statutory_tax]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_statutory_profiles]'))
ALTER TABLE [dbo].[employee_statutory_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_statutory_tax] FOREIGN KEY([tax_residency_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_statutory_tax]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_statutory_profiles]'))
ALTER TABLE [dbo].[employee_statutory_profiles] CHECK CONSTRAINT [FK_employee_statutory_tax]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_approved]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_salary_history_approved] FOREIGN KEY([approved_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_approved]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history] CHECK CONSTRAINT [FK_employee_salary_history_approved]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_salary_history_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history] CHECK CONSTRAINT [FK_employee_salary_history_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_salary_history_reason] FOREIGN KEY([salary_change_reason_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history] CHECK CONSTRAINT [FK_employee_salary_history_reason]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_salary_history_type] FOREIGN KEY([salary_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_salary_history_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history] CHECK CONSTRAINT [FK_employee_salary_history_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_personal_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles] CHECK CONSTRAINT [FK_employee_personal_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_gender]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_personal_gender] FOREIGN KEY([gender_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_gender]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles] CHECK CONSTRAINT [FK_employee_personal_gender]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_marital]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_personal_marital] FOREIGN KEY([marital_status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_marital]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles] CHECK CONSTRAINT [FK_employee_personal_marital]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_nationality]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_personal_nationality] FOREIGN KEY([nationality_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_nationality]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles] CHECK CONSTRAINT [FK_employee_personal_nationality]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_race]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_personal_race] FOREIGN KEY([race_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_race]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles] CHECK CONSTRAINT [FK_employee_personal_race]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_religion]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles]  WITH CHECK ADD  CONSTRAINT [FK_employee_personal_religion] FOREIGN KEY([religion_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_personal_religion]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles] CHECK CONSTRAINT [FK_employee_personal_religion]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_approved_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits]  WITH CHECK ADD  CONSTRAINT [FK_employee_exits_approved_by] FOREIGN KEY([approved_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_approved_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits] CHECK CONSTRAINT [FK_employee_exits_approved_by]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_clearance]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits]  WITH CHECK ADD  CONSTRAINT [FK_employee_exits_clearance] FOREIGN KEY([clearance_status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_clearance]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits] CHECK CONSTRAINT [FK_employee_exits_clearance]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits]  WITH CHECK ADD  CONSTRAINT [FK_employee_exits_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits] CHECK CONSTRAINT [FK_employee_exits_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits]  WITH CHECK ADD  CONSTRAINT [FK_employee_exits_reason] FOREIGN KEY([exit_reason_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits] CHECK CONSTRAINT [FK_employee_exits_reason]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits]  WITH CHECK ADD  CONSTRAINT [FK_employee_exits_type] FOREIGN KEY([exit_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_exits_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits] CHECK CONSTRAINT [FK_employee_exits_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_emergency_contacts_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]'))
ALTER TABLE [dbo].[employee_emergency_contacts]  WITH CHECK ADD  CONSTRAINT [FK_emergency_contacts_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_emergency_contacts_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]'))
ALTER TABLE [dbo].[employee_emergency_contacts] CHECK CONSTRAINT [FK_emergency_contacts_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_emergency_contacts_relationship]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]'))
ALTER TABLE [dbo].[employee_emergency_contacts]  WITH CHECK ADD  CONSTRAINT [FK_emergency_contacts_relationship] FOREIGN KEY([relationship_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_emergency_contacts_relationship]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_emergency_contacts]'))
ALTER TABLE [dbo].[employee_emergency_contacts] CHECK CONSTRAINT [FK_emergency_contacts_relationship]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_documents_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents]  WITH CHECK ADD  CONSTRAINT [FK_employee_documents_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_documents_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents] CHECK CONSTRAINT [FK_employee_documents_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_documents_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents]  WITH CHECK ADD  CONSTRAINT [FK_employee_documents_type] FOREIGN KEY([document_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_documents_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents] CHECK CONSTRAINT [FK_employee_documents_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_documents_verification]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents]  WITH CHECK ADD  CONSTRAINT [FK_employee_documents_verification] FOREIGN KEY([verification_status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_documents_verification]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents] CHECK CONSTRAINT [FK_employee_documents_verification]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_dependents_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_dependents]'))
ALTER TABLE [dbo].[employee_dependents]  WITH CHECK ADD  CONSTRAINT [FK_employee_dependents_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_dependents_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_dependents]'))
ALTER TABLE [dbo].[employee_dependents] CHECK CONSTRAINT [FK_employee_dependents_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_dependents_relationship]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_dependents]'))
ALTER TABLE [dbo].[employee_dependents]  WITH CHECK ADD  CONSTRAINT [FK_employee_dependents_relationship] FOREIGN KEY([relationship_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_dependents_relationship]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_dependents]'))
ALTER TABLE [dbo].[employee_dependents] CHECK CONSTRAINT [FK_employee_dependents_relationship]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_change_history_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history] CHECK CONSTRAINT [FK_employee_change_history_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_change_history_reason] FOREIGN KEY([change_reason_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history] CHECK CONSTRAINT [FK_employee_change_history_reason]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_change_history_type] FOREIGN KEY([change_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history] CHECK CONSTRAINT [FK_employee_change_history_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_change_history_user] FOREIGN KEY([changed_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_change_history_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_change_history]'))
ALTER TABLE [dbo].[employee_change_history] CHECK CONSTRAINT [FK_employee_change_history_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_bank_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts]  WITH CHECK ADD  CONSTRAINT [FK_employee_bank_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_bank_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts] CHECK CONSTRAINT [FK_employee_bank_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_bank_name]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts]  WITH CHECK ADD  CONSTRAINT [FK_employee_bank_name] FOREIGN KEY([bank_name_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_bank_name]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts] CHECK CONSTRAINT [FK_employee_bank_name]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_audit_logs_action]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs]  WITH CHECK ADD  CONSTRAINT [FK_audit_logs_action] FOREIGN KEY([action_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_audit_logs_action]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs] CHECK CONSTRAINT [FK_audit_logs_action]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_audit_logs_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs]  WITH CHECK ADD  CONSTRAINT [FK_audit_logs_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_audit_logs_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs] CHECK CONSTRAINT [FK_audit_logs_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_audit_logs_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs]  WITH CHECK ADD  CONSTRAINT [FK_audit_logs_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_audit_logs_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs] CHECK CONSTRAINT [FK_audit_logs_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_appraisal]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_status_history_appraisal] FOREIGN KEY([appraisal_id])
REFERENCES [dbo].[appraisals] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_appraisal]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history] CHECK CONSTRAINT [FK_appraisal_status_history_appraisal]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_new]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_status_history_new] FOREIGN KEY([new_status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_new]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history] CHECK CONSTRAINT [FK_appraisal_status_history_new]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_old]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_status_history_old] FOREIGN KEY([old_status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_old]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history] CHECK CONSTRAINT [FK_appraisal_status_history_old]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_status_history_user] FOREIGN KEY([changed_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_status_history_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_status_history]'))
ALTER TABLE [dbo].[appraisal_status_history] CHECK CONSTRAINT [FK_appraisal_status_history_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_versions_form]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_versions_form] FOREIGN KEY([appraisal_form_id])
REFERENCES [dbo].[appraisal_forms] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_versions_form]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions] CHECK CONSTRAINT [FK_appraisal_versions_form]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_versions_published_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_versions_published_by] FOREIGN KEY([published_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_versions_published_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions] CHECK CONSTRAINT [FK_appraisal_versions_published_by]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_versions_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_versions_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_versions_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions] CHECK CONSTRAINT [FK_appraisal_versions_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews]  WITH CHECK ADD  CONSTRAINT [FK_application_interviews_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews] CHECK CONSTRAINT [FK_application_interviews_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_outcome]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews]  WITH CHECK ADD  CONSTRAINT [FK_application_interviews_outcome] FOREIGN KEY([outcome_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_outcome]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews] CHECK CONSTRAINT [FK_application_interviews_outcome]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews]  WITH CHECK ADD  CONSTRAINT [FK_application_interviews_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews] CHECK CONSTRAINT [FK_application_interviews_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews]  WITH CHECK ADD  CONSTRAINT [FK_application_interviews_type] FOREIGN KEY([interview_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_application_interviews_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews] CHECK CONSTRAINT [FK_application_interviews_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details]  WITH CHECK ADD  CONSTRAINT [FK_applicant_personal_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details] CHECK CONSTRAINT [FK_applicant_personal_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_gender]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details]  WITH CHECK ADD  CONSTRAINT [FK_applicant_personal_gender] FOREIGN KEY([gender_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_gender]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details] CHECK CONSTRAINT [FK_applicant_personal_gender]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_marital]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details]  WITH CHECK ADD  CONSTRAINT [FK_applicant_personal_marital] FOREIGN KEY([marital_status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_marital]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details] CHECK CONSTRAINT [FK_applicant_personal_marital]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_nationality]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details]  WITH CHECK ADD  CONSTRAINT [FK_applicant_personal_nationality] FOREIGN KEY([nationality_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_nationality]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details] CHECK CONSTRAINT [FK_applicant_personal_nationality]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_race]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details]  WITH CHECK ADD  CONSTRAINT [FK_applicant_personal_race] FOREIGN KEY([race_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_race]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details] CHECK CONSTRAINT [FK_applicant_personal_race]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_religion]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details]  WITH CHECK ADD  CONSTRAINT [FK_applicant_personal_religion] FOREIGN KEY([religion_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_personal_religion]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details] CHECK CONSTRAINT [FK_applicant_personal_religion]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_education_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_education]'))
ALTER TABLE [dbo].[applicant_education]  WITH CHECK ADD  CONSTRAINT [FK_applicant_education_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_education_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_education]'))
ALTER TABLE [dbo].[applicant_education] CHECK CONSTRAINT [FK_applicant_education_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_education_level]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_education]'))
ALTER TABLE [dbo].[applicant_education]  WITH CHECK ADD  CONSTRAINT [FK_applicant_education_level] FOREIGN KEY([education_level_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_education_level]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_education]'))
ALTER TABLE [dbo].[applicant_education] CHECK CONSTRAINT [FK_applicant_education_level]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_documents_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_documents]'))
ALTER TABLE [dbo].[applicant_documents]  WITH CHECK ADD  CONSTRAINT [FK_applicant_documents_application] FOREIGN KEY([application_id])
REFERENCES [dbo].[job_applications] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_documents_application]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_documents]'))
ALTER TABLE [dbo].[applicant_documents] CHECK CONSTRAINT [FK_applicant_documents_application]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_documents_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_documents]'))
ALTER TABLE [dbo].[applicant_documents]  WITH CHECK ADD  CONSTRAINT [FK_applicant_documents_type] FOREIGN KEY([document_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_applicant_documents_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_documents]'))
ALTER TABLE [dbo].[applicant_documents] CHECK CONSTRAINT [FK_applicant_documents_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_account_lock_events_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[account_lock_events]'))
ALTER TABLE [dbo].[account_lock_events]  WITH CHECK ADD  CONSTRAINT [FK_account_lock_events_reason] FOREIGN KEY([lock_reason_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_account_lock_events_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[account_lock_events]'))
ALTER TABLE [dbo].[account_lock_events] CHECK CONSTRAINT [FK_account_lock_events_reason]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_account_lock_events_unlocked_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[account_lock_events]'))
ALTER TABLE [dbo].[account_lock_events]  WITH CHECK ADD  CONSTRAINT [FK_account_lock_events_unlocked_by] FOREIGN KEY([unlocked_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_account_lock_events_unlocked_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[account_lock_events]'))
ALTER TABLE [dbo].[account_lock_events] CHECK CONSTRAINT [FK_account_lock_events_unlocked_by]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_account_lock_events_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[account_lock_events]'))
ALTER TABLE [dbo].[account_lock_events]  WITH CHECK ADD  CONSTRAINT [FK_account_lock_events_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_account_lock_events_user]') AND parent_object_id = OBJECT_ID(N'[dbo].[account_lock_events]'))
ALTER TABLE [dbo].[account_lock_events] CHECK CONSTRAINT [FK_account_lock_events_user]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_reference_values_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[reference_values]'))
ALTER TABLE [dbo].[reference_values]  WITH CHECK ADD  CONSTRAINT [FK_reference_values_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_reference_values_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[reference_values]'))
ALTER TABLE [dbo].[reference_values] CHECK CONSTRAINT [FK_reference_values_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_reference_values_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[reference_values]'))
ALTER TABLE [dbo].[reference_values]  WITH CHECK ADD  CONSTRAINT [FK_reference_values_type] FOREIGN KEY([reference_type_id])
REFERENCES [dbo].[reference_types] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_reference_values_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[reference_values]'))
ALTER TABLE [dbo].[reference_values] CHECK CONSTRAINT [FK_reference_values_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_system_settings_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[system_settings]'))
ALTER TABLE [dbo].[system_settings]  WITH CHECK ADD  CONSTRAINT [FK_system_settings_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_system_settings_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[system_settings]'))
ALTER TABLE [dbo].[system_settings] CHECK CONSTRAINT [FK_system_settings_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_approved]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_transfer_approved] FOREIGN KEY([approved_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_approved]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [FK_employee_transfer_approved]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_transfer_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [FK_employee_transfer_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_from_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_transfer_from_branch] FOREIGN KEY([from_branch_id])
REFERENCES [dbo].[branches] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_from_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [FK_employee_transfer_from_branch]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_from_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_transfer_from_company] FOREIGN KEY([from_company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_from_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [FK_employee_transfer_from_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_transfer_reason] FOREIGN KEY([transfer_reason_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [FK_employee_transfer_reason]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_to_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_transfer_to_branch] FOREIGN KEY([to_branch_id])
REFERENCES [dbo].[branches] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_to_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [FK_employee_transfer_to_branch]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_to_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [FK_employee_transfer_to_company] FOREIGN KEY([to_company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employee_transfer_to_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [FK_employee_transfer_to_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_branches_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[branches]'))
ALTER TABLE [dbo].[branches]  WITH CHECK ADD  CONSTRAINT [FK_branches_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_branches_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[branches]'))
ALTER TABLE [dbo].[branches] CHECK CONSTRAINT [FK_branches_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions]  WITH CHECK ADD  CONSTRAINT [FK_positions_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [FK_positions_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_department]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions]  WITH CHECK ADD  CONSTRAINT [FK_positions_department] FOREIGN KEY([department_id])
REFERENCES [dbo].[departments] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_department]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [FK_positions_department]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions]  WITH CHECK ADD  CONSTRAINT [FK_positions_grade] FOREIGN KEY([job_grade_id])
REFERENCES [dbo].[job_grades] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [FK_positions_grade]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_reports_to]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions]  WITH CHECK ADD  CONSTRAINT [FK_positions_reports_to] FOREIGN KEY([reports_to_position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_reports_to]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [FK_positions_reports_to]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_employment_category]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] WITH CHECK ADD CONSTRAINT [FK_positions_employment_category] FOREIGN KEY([employment_category_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_positions_employment_category]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [FK_positions_employment_category]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_branch] FOREIGN KEY([branch_id])
REFERENCES [dbo].[branches] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_branch]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_department]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_department] FOREIGN KEY([department_id])
REFERENCES [dbo].[departments] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_department]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_department]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_employment_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_employment_type] FOREIGN KEY([employment_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_employment_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_employment_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_job_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_job_grade] FOREIGN KEY([job_grade_id])
REFERENCES [dbo].[job_grades] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_job_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_job_grade]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_position] FOREIGN KEY([position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_position]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [FK_employees_superior] FOREIGN KEY([superior_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_employees_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [FK_employees_superior]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_approved_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_approved_by] FOREIGN KEY([approved_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_approved_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_approved_by]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_branch] FOREIGN KEY([branch_id])
REFERENCES [dbo].[branches] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_branch]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_branch]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_department]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_department] FOREIGN KEY([department_id])
REFERENCES [dbo].[departments] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_department]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_department]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_grade] FOREIGN KEY([job_grade_id])
REFERENCES [dbo].[job_grades] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_grade]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_position] FOREIGN KEY([position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_position]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_reason] FOREIGN KEY([change_reason_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_reason]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_reason]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [FK_assignment_superior] FOREIGN KEY([superior_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_assignment_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [FK_assignment_superior]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_appraisal]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_appraisal] FOREIGN KEY([appraisal_id])
REFERENCES [dbo].[appraisals] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_appraisal]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_appraisal]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_decided_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_decided_by] FOREIGN KEY([decided_by])
REFERENCES [dbo].[users] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_decided_by]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_decided_by]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_new_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_new_grade] FOREIGN KEY([new_job_grade_id])
REFERENCES [dbo].[job_grades] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_new_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_new_grade]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_new_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_new_position] FOREIGN KEY([new_position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_new_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_new_position]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_previous_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_previous_grade] FOREIGN KEY([previous_job_grade_id])
REFERENCES [dbo].[job_grades] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_previous_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_previous_grade]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_previous_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_previous_position] FOREIGN KEY([previous_position_id])
REFERENCES [dbo].[positions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_previous_position]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_previous_position]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_status] FOREIGN KEY([action_status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_hr_actions_type] FOREIGN KEY([action_type_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_hr_actions_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [FK_appraisal_hr_actions_type]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_grades_category]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_grades]'))
ALTER TABLE [dbo].[job_grades]  WITH CHECK ADD  CONSTRAINT [FK_job_grades_category] FOREIGN KEY([grade_category_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_job_grades_category]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_grades]'))
ALTER TABLE [dbo].[job_grades] CHECK CONSTRAINT [FK_job_grades_category]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_cycle]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals]  WITH CHECK ADD  CONSTRAINT [FK_appraisals_cycle] FOREIGN KEY([appraisal_cycle_id])
REFERENCES [dbo].[appraisal_cycles] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_cycle]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals] CHECK CONSTRAINT [FK_appraisals_cycle]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals]  WITH CHECK ADD  CONSTRAINT [FK_appraisals_employee] FOREIGN KEY([employee_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_employee]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals] CHECK CONSTRAINT [FK_appraisals_employee]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_form_version]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals]  WITH CHECK ADD  CONSTRAINT [FK_appraisals_form_version] FOREIGN KEY([form_version_id])
REFERENCES [dbo].[appraisal_form_versions] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_form_version]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals] CHECK CONSTRAINT [FK_appraisals_form_version]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_rating]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals]  WITH CHECK ADD  CONSTRAINT [FK_appraisals_rating] FOREIGN KEY([final_rating_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_rating]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals] CHECK CONSTRAINT [FK_appraisals_rating]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals]  WITH CHECK ADD  CONSTRAINT [FK_appraisals_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals] CHECK CONSTRAINT [FK_appraisals_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_supervisor]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals]  WITH CHECK ADD  CONSTRAINT [FK_appraisals_supervisor] FOREIGN KEY([supervisor_id])
REFERENCES [dbo].[employees] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisals_supervisor]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals] CHECK CONSTRAINT [FK_appraisals_supervisor]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_cycles_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]'))
ALTER TABLE [dbo].[appraisal_cycles]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_cycles_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_cycles_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]'))
ALTER TABLE [dbo].[appraisal_cycles] CHECK CONSTRAINT [FK_appraisal_cycles_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_cycles_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]'))
ALTER TABLE [dbo].[appraisal_cycles]  WITH CHECK ADD  CONSTRAINT [FK_appraisal_cycles_status] FOREIGN KEY([status_id])
REFERENCES [dbo].[reference_values] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_appraisal_cycles_status]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]'))
ALTER TABLE [dbo].[appraisal_cycles] CHECK CONSTRAINT [FK_appraisal_cycles_status]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_company_job_grades_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades]  WITH CHECK ADD  CONSTRAINT [FK_company_job_grades_company] FOREIGN KEY([company_id])
REFERENCES [dbo].[companies] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_company_job_grades_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades] CHECK CONSTRAINT [FK_company_job_grades_company]
GO
IF NOT EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_company_job_grades_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades]  WITH CHECK ADD  CONSTRAINT [FK_company_job_grades_grade] FOREIGN KEY([job_grade_id])
REFERENCES [dbo].[job_grades] ([id])
GO
IF  EXISTS (SELECT * FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'[dbo].[FK_company_job_grades_grade]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades] CHECK CONSTRAINT [FK_company_job_grades_grade]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_scores_score]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_scores_score] CHECK  (([score]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_scores_score]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores] CHECK CONSTRAINT [CK_appraisal_scores_score]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_scores_weighted]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_scores_weighted] CHECK  (([weighted_score]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_scores_weighted]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_scores]'))
ALTER TABLE [dbo].[appraisal_scores] CHECK CONSTRAINT [CK_appraisal_scores_weighted]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_criteria_scores]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]'))
ALTER TABLE [dbo].[appraisal_form_criteria]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_criteria_scores] CHECK  (([min_score]>=(0) AND [max_score]>[min_score]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_criteria_scores]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]'))
ALTER TABLE [dbo].[appraisal_form_criteria] CHECK CONSTRAINT [CK_appraisal_criteria_scores]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_criteria_weight]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]'))
ALTER TABLE [dbo].[appraisal_form_criteria]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_criteria_weight] CHECK  (([weight_percentage]>(0) AND [weight_percentage]<=(100)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_criteria_weight]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_criteria]'))
ALTER TABLE [dbo].[appraisal_form_criteria] CHECK CONSTRAINT [CK_appraisal_criteria_weight]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_application_interviewers_person]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers]  WITH CHECK ADD  CONSTRAINT [CK_application_interviewers_person] CHECK  (([interviewer_employee_id] IS NOT NULL OR [interviewer_user_id] IS NOT NULL))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_application_interviewers_person]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviewers]'))
ALTER TABLE [dbo].[application_interviewers] CHECK CONSTRAINT [CK_application_interviewers_person]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_employment_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]'))
ALTER TABLE [dbo].[applicant_employment_history]  WITH CHECK ADD  CONSTRAINT [CK_applicant_employment_dates] CHECK  (([end_date] IS NULL OR [start_date] IS NULL OR [end_date]>=[start_date]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_employment_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]'))
ALTER TABLE [dbo].[applicant_employment_history] CHECK CONSTRAINT [CK_applicant_employment_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_employment_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]'))
ALTER TABLE [dbo].[applicant_employment_history]  WITH CHECK ADD  CONSTRAINT [CK_applicant_employment_salary] CHECK  (([last_salary] IS NULL OR [last_salary]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_employment_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_employment_history]'))
ALTER TABLE [dbo].[applicant_employment_history] CHECK CONSTRAINT [CK_applicant_employment_salary]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_business_number_counters_value]') AND parent_object_id = OBJECT_ID(N'[dbo].[business_number_counters]'))
ALTER TABLE [dbo].[business_number_counters]  WITH CHECK ADD  CONSTRAINT [CK_business_number_counters_value] CHECK  (([last_value]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_business_number_counters_value]') AND parent_object_id = OBJECT_ID(N'[dbo].[business_number_counters]'))
ALTER TABLE [dbo].[business_number_counters] CHECK CONSTRAINT [CK_business_number_counters_value]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_user_roles_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_roles]'))
ALTER TABLE [dbo].[user_roles]  WITH CHECK ADD  CONSTRAINT [CK_user_roles_dates] CHECK  (([valid_until] IS NULL OR [valid_from] IS NULL OR [valid_until]>=[valid_from]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_user_roles_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_roles]'))
ALTER TABLE [dbo].[user_roles] CHECK CONSTRAINT [CK_user_roles_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_user_company_access_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_company_access]'))
ALTER TABLE [dbo].[user_company_access]  WITH CHECK ADD  CONSTRAINT [CK_user_company_access_dates] CHECK  (([valid_until] IS NULL OR [valid_from] IS NULL OR [valid_until]>=[valid_from]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_user_company_access_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[user_company_access]'))
ALTER TABLE [dbo].[user_company_access] CHECK CONSTRAINT [CK_user_company_access_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_users_failed_login]') AND parent_object_id = OBJECT_ID(N'[dbo].[users]'))
ALTER TABLE [dbo].[users]  WITH CHECK ADD  CONSTRAINT [CK_users_failed_login] CHECK  (([failed_login_attempts]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_users_failed_login]') AND parent_object_id = OBJECT_ID(N'[dbo].[users]'))
ALTER TABLE [dbo].[users] CHECK CONSTRAINT [CK_users_failed_login]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_vacancies_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies]  WITH CHECK ADD  CONSTRAINT [CK_job_vacancies_dates] CHECK  (([closing_date] IS NULL OR [closing_date]>=[opening_date]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_vacancies_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies] CHECK CONSTRAINT [CK_job_vacancies_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_vacancies_openings]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies]  WITH CHECK ADD  CONSTRAINT [CK_job_vacancies_openings] CHECK  (([openings]>(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_vacancies_openings]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_vacancies]'))
ALTER TABLE [dbo].[job_vacancies] CHECK CONSTRAINT [CK_job_vacancies_openings]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_offers_expiry]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers]  WITH CHECK ADD  CONSTRAINT [CK_job_offers_expiry] CHECK  (([expiry_date] IS NULL OR [expiry_date]>=[offer_date]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_offers_expiry]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers] CHECK CONSTRAINT [CK_job_offers_expiry]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_offers_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers]  WITH CHECK ADD  CONSTRAINT [CK_job_offers_salary] CHECK  (([basic_salary]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_offers_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_offers]'))
ALTER TABLE [dbo].[job_offers] CHECK CONSTRAINT [CK_job_offers_salary]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_applications_notice]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [CK_job_applications_notice] CHECK  (([notice_period_days] IS NULL OR [notice_period_days]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_applications_notice]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [CK_job_applications_notice]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_applications_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications]  WITH CHECK ADD  CONSTRAINT [CK_job_applications_salary] CHECK  (([expected_salary] IS NULL OR [expected_salary]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_applications_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_applications]'))
ALTER TABLE [dbo].[job_applications] CHECK CONSTRAINT [CK_job_applications_salary]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_salary_history_currency]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history]  WITH CHECK ADD  CONSTRAINT [CK_employee_salary_history_currency] CHECK  (([currency_code] like '[A-Z][A-Z][A-Z]'))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_salary_history_currency]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history] CHECK CONSTRAINT [CK_employee_salary_history_currency]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_salary_history_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history]  WITH CHECK ADD  CONSTRAINT [CK_employee_salary_history_dates] CHECK  (([effective_to] IS NULL OR [effective_to]>=[effective_from]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_salary_history_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history] CHECK CONSTRAINT [CK_employee_salary_history_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_salary_history_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history]  WITH CHECK ADD  CONSTRAINT [CK_employee_salary_history_salary] CHECK  (([basic_salary]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_salary_history_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_salary_history]'))
ALTER TABLE [dbo].[employee_salary_history] CHECK CONSTRAINT [CK_employee_salary_history_salary]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_personal_dependents]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles]  WITH CHECK ADD  CONSTRAINT [CK_employee_personal_dependents] CHECK  (([dependents_count]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_personal_dependents]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_personal_profiles]'))
ALTER TABLE [dbo].[employee_personal_profiles] CHECK CONSTRAINT [CK_employee_personal_dependents]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_exits_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits]  WITH CHECK ADD  CONSTRAINT [CK_employee_exits_dates] CHECK  (([last_working_date] IS NULL OR [notice_date] IS NULL OR [last_working_date]>=[notice_date]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_exits_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_exits]'))
ALTER TABLE [dbo].[employee_exits] CHECK CONSTRAINT [CK_employee_exits_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_documents_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents]  WITH CHECK ADD  CONSTRAINT [CK_employee_documents_dates] CHECK  (([expiry_date] IS NULL OR [issue_date] IS NULL OR [expiry_date]>=[issue_date]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_documents_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents] CHECK CONSTRAINT [CK_employee_documents_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_documents_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents]  WITH CHECK ADD  CONSTRAINT [CK_employee_documents_json] CHECK  (([metadata] IS NULL OR isjson([metadata])=(1)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_documents_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_documents]'))
ALTER TABLE [dbo].[employee_documents] CHECK CONSTRAINT [CK_employee_documents_json]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_dependents_percentage]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_dependents]'))
ALTER TABLE [dbo].[employee_dependents]  WITH CHECK ADD  CONSTRAINT [CK_employee_dependents_percentage] CHECK  (([nomination_percentage] IS NULL OR [nomination_percentage]>=(0) AND [nomination_percentage]<=(100)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_dependents_percentage]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_dependents]'))
ALTER TABLE [dbo].[employee_dependents] CHECK CONSTRAINT [CK_employee_dependents_percentage]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_bank_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts]  WITH CHECK ADD  CONSTRAINT [CK_employee_bank_dates] CHECK  (([valid_until] IS NULL OR [valid_from] IS NULL OR [valid_until]>=[valid_from]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_bank_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts] CHECK CONSTRAINT [CK_employee_bank_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_bank_last4]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts]  WITH CHECK ADD  CONSTRAINT [CK_employee_bank_last4] CHECK  (([account_no_last4] IS NULL OR NOT [account_no_last4] like '%[^0-9]%'))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_bank_last4]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_bank_accounts]'))
ALTER TABLE [dbo].[employee_bank_accounts] CHECK CONSTRAINT [CK_employee_bank_last4]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_audit_logs_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs]  WITH CHECK ADD  CONSTRAINT [CK_audit_logs_json] CHECK  (([metadata_json] IS NULL OR isjson([metadata_json])=(1)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_audit_logs_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[audit_logs]'))
ALTER TABLE [dbo].[audit_logs] CHECK CONSTRAINT [CK_audit_logs_json]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_versions_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_versions_dates] CHECK  (([effective_to] IS NULL OR [effective_to]>=[effective_from]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_versions_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions] CHECK CONSTRAINT [CK_appraisal_versions_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_versions_no]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_versions_no] CHECK  (([version_no]>(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_versions_no]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_form_versions]'))
ALTER TABLE [dbo].[appraisal_form_versions] CHECK CONSTRAINT [CK_appraisal_versions_no]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_application_interviews_round]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews]  WITH CHECK ADD  CONSTRAINT [CK_application_interviews_round] CHECK  (([round_no]>(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_application_interviews_round]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews] CHECK CONSTRAINT [CK_application_interviews_round]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_application_interviews_time]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews]  WITH CHECK ADD  CONSTRAINT [CK_application_interviews_time] CHECK  (([scheduled_end]>[scheduled_start]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_application_interviews_time]') AND parent_object_id = OBJECT_ID(N'[dbo].[application_interviews]'))
ALTER TABLE [dbo].[application_interviews] CHECK CONSTRAINT [CK_application_interviews_time]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_personal_dependents]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details]  WITH CHECK ADD  CONSTRAINT [CK_applicant_personal_dependents] CHECK  (([dependents_count]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_personal_dependents]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_personal_details]'))
ALTER TABLE [dbo].[applicant_personal_details] CHECK CONSTRAINT [CK_applicant_personal_dependents]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_education_years]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_education]'))
ALTER TABLE [dbo].[applicant_education]  WITH CHECK ADD  CONSTRAINT [CK_applicant_education_years] CHECK  (([end_year] IS NULL OR [start_year] IS NULL OR [end_year]>=[start_year]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_education_years]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_education]'))
ALTER TABLE [dbo].[applicant_education] CHECK CONSTRAINT [CK_applicant_education_years]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_documents_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_documents]'))
ALTER TABLE [dbo].[applicant_documents]  WITH CHECK ADD  CONSTRAINT [CK_applicant_documents_json] CHECK  (([metadata] IS NULL OR isjson([metadata])=(1)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_applicant_documents_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[applicant_documents]'))
ALTER TABLE [dbo].[applicant_documents] CHECK CONSTRAINT [CK_applicant_documents_json]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_reference_values_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[reference_values]'))
ALTER TABLE [dbo].[reference_values]  WITH CHECK ADD  CONSTRAINT [CK_reference_values_json] CHECK  (([metadata] IS NULL OR isjson([metadata])=(1)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_reference_values_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[reference_values]'))
ALTER TABLE [dbo].[reference_values] CHECK CONSTRAINT [CK_reference_values_json]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_system_settings_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[system_settings]'))
ALTER TABLE [dbo].[system_settings]  WITH CHECK ADD  CONSTRAINT [CK_system_settings_json] CHECK  ((isjson([value_json])=(1)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_system_settings_json]') AND parent_object_id = OBJECT_ID(N'[dbo].[system_settings]'))
ALTER TABLE [dbo].[system_settings] CHECK CONSTRAINT [CK_system_settings_json]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_transfer_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history]  WITH CHECK ADD  CONSTRAINT [CK_employee_transfer_company] CHECK  (([from_company_id] IS NULL OR [from_company_id]<>[to_company_id]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employee_transfer_company]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_company_transfer_history]'))
ALTER TABLE [dbo].[employee_company_transfer_history] CHECK CONSTRAINT [CK_employee_transfer_company]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_positions_headcount]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions]  WITH CHECK ADD  CONSTRAINT [CK_positions_headcount] CHECK  (([headcount_limit] IS NULL OR [headcount_limit]>(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_positions_headcount]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [CK_positions_headcount]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_positions_minimum_headcount]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] WITH CHECK ADD CONSTRAINT [CK_positions_minimum_headcount] CHECK (([minimum_headcount]>=(0)))
GO
IF EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_positions_minimum_headcount]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [CK_positions_minimum_headcount]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_positions_headcount_range]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] WITH CHECK ADD CONSTRAINT [CK_positions_headcount_range] CHECK (([headcount_limit] IS NULL OR [headcount_limit]>=[minimum_headcount]))
GO
IF EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_positions_headcount_range]') AND parent_object_id = OBJECT_ID(N'[dbo].[positions]'))
ALTER TABLE [dbo].[positions] CHECK CONSTRAINT [CK_positions_headcount_range]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_confirmation]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [CK_employees_confirmation] CHECK  (([confirmation_date] IS NULL OR [confirmation_date]>=[date_of_joining]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_confirmation]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [CK_employees_confirmation]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_last_working]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [CK_employees_last_working] CHECK  (([last_working_date] IS NULL OR [last_working_date]>=[date_of_joining]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_last_working]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [CK_employees_last_working]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_resignation]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [CK_employees_resignation] CHECK  (([resignation_date] IS NULL OR [resignation_date]>=[date_of_joining]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_resignation]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [CK_employees_resignation]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees]  WITH CHECK ADD  CONSTRAINT [CK_employees_superior] CHECK  (([superior_id] IS NULL OR [superior_id]<>[id]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_employees_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employees]'))
ALTER TABLE [dbo].[employees] CHECK CONSTRAINT [CK_employees_superior]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_assignment_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [CK_assignment_dates] CHECK  (([effective_to] IS NULL OR [effective_to]>=[effective_from]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_assignment_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [CK_assignment_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_assignment_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history]  WITH CHECK ADD  CONSTRAINT [CK_assignment_superior] CHECK  (([superior_id] IS NULL OR [superior_id]<>[employee_id]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_assignment_superior]') AND parent_object_id = OBJECT_ID(N'[dbo].[employee_assignment_history]'))
ALTER TABLE [dbo].[employee_assignment_history] CHECK CONSTRAINT [CK_assignment_superior]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_hr_actions_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_hr_actions_salary] CHECK  ((([previous_salary] IS NULL OR [previous_salary]>=(0)) AND ([new_salary] IS NULL OR [new_salary]>=(0))))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_hr_actions_salary]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_hr_actions]'))
ALTER TABLE [dbo].[appraisal_hr_actions] CHECK CONSTRAINT [CK_appraisal_hr_actions_salary]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_grades_level]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_grades]'))
ALTER TABLE [dbo].[job_grades]  WITH CHECK ADD  CONSTRAINT [CK_job_grades_level] CHECK  (([grade_level]>(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_job_grades_level]') AND parent_object_id = OBJECT_ID(N'[dbo].[job_grades]'))
ALTER TABLE [dbo].[job_grades] CHECK CONSTRAINT [CK_job_grades_level]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisals_total]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals]  WITH CHECK ADD  CONSTRAINT [CK_appraisals_total] CHECK  (([total_score] IS NULL OR [total_score]>=(0) AND [total_score]<=(100)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisals_total]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisals]'))
ALTER TABLE [dbo].[appraisals] CHECK CONSTRAINT [CK_appraisals_total]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_cycles_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]'))
ALTER TABLE [dbo].[appraisal_cycles]  WITH CHECK ADD  CONSTRAINT [CK_appraisal_cycles_dates] CHECK  (([period_end]>=[period_start]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_appraisal_cycles_dates]') AND parent_object_id = OBJECT_ID(N'[dbo].[appraisal_cycles]'))
ALTER TABLE [dbo].[appraisal_cycles] CHECK CONSTRAINT [CK_appraisal_cycles_dates]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_company_job_grades_max]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades]  WITH CHECK ADD  CONSTRAINT [CK_company_job_grades_max] CHECK  (([max_salary]>=[min_salary]))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_company_job_grades_max]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades] CHECK CONSTRAINT [CK_company_job_grades_max]
GO
IF NOT EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_company_job_grades_min]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades]  WITH CHECK ADD  CONSTRAINT [CK_company_job_grades_min] CHECK  (([min_salary]>=(0)))
GO
IF  EXISTS (SELECT * FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_company_job_grades_min]') AND parent_object_id = OBJECT_ID(N'[dbo].[company_job_grades]'))
ALTER TABLE [dbo].[company_job_grades] CHECK CONSTRAINT [CK_company_job_grades_min]
GO
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
IF NOT EXISTS (SELECT * FROM sys.objects WHERE object_id = OBJECT_ID(N'[dbo].[sp_next_hrms_business_number]') AND type in (N'P', N'PC'))
BEGIN
EXEC dbo.sp_executesql @statement = N'CREATE PROCEDURE [dbo].[sp_next_hrms_business_number] AS'
END
GO

ALTER PROCEDURE [dbo].[sp_next_hrms_business_number]
    @counter_type varchar(30),
    @company_id bigint = NULL,
    @prefix varchar(30),
    @counter_year smallint = NULL,
    @position_abbreviation varchar(30) = NULL,
    @generated_number varchar(100) OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @counter_type NOT IN ('EMPLOYEE_NO','APPLICATION_NO','OFFER_NO','ONBOARDING_NO','VACANCY_CODE','REQUISITION_NO')
        THROW 51020, 'Unsupported HRMS business-number counter.', 1;

    BEGIN TRANSACTION;

    DECLARE @last_value bigint;
    SELECT @last_value = last_value
    FROM dbo.business_number_counters WITH (UPDLOCK, HOLDLOCK)
    WHERE counter_type = @counter_type
      AND ISNULL(company_id, -1) = ISNULL(@company_id, -1)
      AND prefix = @prefix
      AND ISNULL(counter_year, -1) = ISNULL(@counter_year, -1)
      AND ISNULL(position_abbreviation, '') = ISNULL(@position_abbreviation, '');

    IF @last_value IS NULL
    BEGIN
        SET @last_value = 1;
        INSERT dbo.business_number_counters
            (counter_type, company_id, prefix, counter_year, position_abbreviation, last_value)
        VALUES
            (@counter_type, @company_id, @prefix, @counter_year, @position_abbreviation, @last_value);
    END
    ELSE
    BEGIN
        SET @last_value += 1;
        UPDATE dbo.business_number_counters
        SET last_value = @last_value, updated_at = SYSDATETIMEOFFSET()
        WHERE counter_type = @counter_type
          AND ISNULL(company_id, -1) = ISNULL(@company_id, -1)
          AND prefix = @prefix
          AND ISNULL(counter_year, -1) = ISNULL(@counter_year, -1)
          AND ISNULL(position_abbreviation, '') = ISNULL(@position_abbreviation, '');
    END;

    SET @generated_number =
        CASE @counter_type
            WHEN 'EMPLOYEE_NO' THEN @prefix + CONVERT(varchar(30), @last_value)
            WHEN 'VACANCY_CODE' THEN @prefix + '-' + @position_abbreviation + '-' + CONVERT(varchar(30), @last_value)
            ELSE @prefix + '-' + CONVERT(varchar(4), @counter_year) + '-' + CONVERT(varchar(30), @last_value)
        END;

    COMMIT TRANSACTION;
END;
GO
