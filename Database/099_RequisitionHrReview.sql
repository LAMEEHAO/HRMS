/* Opt-in deployment. No existing requisition/approval/vacancy rows are changed. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55990, 'Expected HRMS or a disposable HRMS test database.', 1;
IF ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'HRMS_HrReviewApproved')),0) <> 1
    THROW 55991, 'Explicit approval is required for HR review schema deployment.', 1;
IF OBJECT_ID('dbo.requisition_vacancy_drafts','U') IS NULL
    THROW 55992, 'Deploy the approved combined requisition schema first.', 1;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.seq_requisition_hr_rules','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_requisition_hr_rules AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_requisition_hr_routes','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_requisition_hr_routes AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_requisition_hr_events','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_requisition_hr_events AS bigint START WITH 1');
IF OBJECT_ID('dbo.requisition_hr_rules','U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_hr_rules (
        id bigint NOT NULL PRIMARY KEY DEFAULT NEXT VALUE FOR dbo.seq_requisition_hr_rules,
        company_id bigint NOT NULL REFERENCES dbo.companies(id), department_id bigint NULL REFERENCES dbo.departments(id),
        step1_role_id bigint NULL REFERENCES dbo.roles(id), reviewer_user_id bigint NULL REFERENCES dbo.users(id), alternate_user_id bigint NULL REFERENCES dbo.users(id),
        step2_role_id bigint NULL REFERENCES dbo.roles(id), step2_reviewer_user_id bigint NULL REFERENCES dbo.users(id), step2_alternate_user_id bigint NULL REFERENCES dbo.users(id),
        version int NOT NULL DEFAULT 1 CHECK(version>0), is_active bit NOT NULL DEFAULT 1,
        created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id), row_version rowversion NOT NULL, deleted_at datetimeoffset NULL,
        CHECK(alternate_user_id IS NULL OR alternate_user_id<>reviewer_user_id)
    );
    CREATE UNIQUE INDEX IX_requisition_hr_rules_company_id_department_id ON dbo.requisition_hr_rules(company_id,department_id) WHERE department_id IS NOT NULL;
    CREATE UNIQUE INDEX IX_requisition_hr_rules_company_id ON dbo.requisition_hr_rules(company_id) WHERE department_id IS NULL;
END;
IF OBJECT_ID('dbo.requisition_hr_routes','U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_hr_routes (
        id bigint NOT NULL PRIMARY KEY DEFAULT NEXT VALUE FOR dbo.seq_requisition_hr_routes,
        company_id bigint NOT NULL REFERENCES dbo.companies(id), requisition_id bigint NOT NULL REFERENCES dbo.job_requisitions(id),
        workflow_version nvarchar(50) NOT NULL, stage nvarchar(50) NOT NULL,
        revision int NOT NULL DEFAULT 0 CHECK(revision>=0), rule_id bigint NULL REFERENCES dbo.requisition_hr_rules(id), rule_version int NULL,
        step1_role_id bigint NULL REFERENCES dbo.roles(id), step2_role_id bigint NULL REFERENCES dbo.roles(id),
        reviewer_user_id bigint NULL REFERENCES dbo.users(id), management_user_id bigint NULL REFERENCES dbo.users(id),
        reviewed_by bigint NULL REFERENCES dbo.users(id), reviewed_at datetimeoffset NULL, review_notes_ciphertext varbinary(max) NULL,
        return_reason nvarchar(2000) NULL,
        created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id), updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id), row_version rowversion NOT NULL, deleted_at datetimeoffset NULL,
        CHECK(stage IN ('DRAFT','PENDING_HR','PENDING_MANAGEMENT','RETURNED','APPROVED','REJECTED','CANCELLED')),
        CHECK(reviewer_user_id IS NULL OR management_user_id IS NULL OR reviewer_user_id<>management_user_id),
        CHECK((reviewed_at IS NULL AND reviewed_by IS NULL) OR (reviewed_at IS NOT NULL AND reviewed_by IS NOT NULL))
    );
    CREATE UNIQUE INDEX IX_requisition_hr_routes_requisition_id ON dbo.requisition_hr_routes(requisition_id);
END;
IF OBJECT_ID('dbo.requisition_hr_events','U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_hr_events (
        id bigint NOT NULL PRIMARY KEY DEFAULT NEXT VALUE FOR dbo.seq_requisition_hr_events,
        company_id bigint NOT NULL REFERENCES dbo.companies(id), requisition_id bigint NOT NULL REFERENCES dbo.job_requisitions(id),
        revision int NOT NULL, action nvarchar(50) NOT NULL, stage nvarchar(50) NOT NULL, reason nvarchar(2000) NULL,
        previous_reviewer_user_id bigint NULL REFERENCES dbo.users(id), reviewer_user_id bigint NULL REFERENCES dbo.users(id),
        management_user_id bigint NULL REFERENCES dbo.users(id), rule_id bigint NULL REFERENCES dbo.requisition_hr_rules(id), rule_version int NULL,
        snapshot_ciphertext varbinary(max) NOT NULL,
        created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id), updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id), row_version rowversion NOT NULL, deleted_at datetimeoffset NULL
    );
END;
IF NOT EXISTS(SELECT 1 FROM dbo.reference_values v JOIN dbo.reference_types t ON t.id=v.reference_type_id
    WHERE t.type_code='REQUISITION_STATUS' AND v.value_code='RETURNED' AND v.company_id IS NULL)
    INSERT dbo.reference_values(reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
        SELECT id,NULL,'RETURNED','Returned for changes',7,1,1,SYSDATETIMEOFFSET() FROM dbo.reference_types WHERE type_code='REQUISITION_STATUS';
IF NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE major_id=OBJECT_ID('dbo.requisition_hr_routes') AND minor_id=0 AND name='HRMS_WorkflowVersion')
    EXEC sys.sp_addextendedproperty @name=N'HRMS_WorkflowVersion',@value=N'HR_REVIEW_V1',@level0type=N'SCHEMA',@level0name=N'dbo',@level1type=N'TABLE',@level1name=N'requisition_hr_routes';
COMMIT TRANSACTION;
