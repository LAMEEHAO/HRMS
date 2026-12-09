IF OBJECT_ID(N'dbo.scheduled_employee_assignments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.scheduled_employee_assignments (
        id bigint IDENTITY(1,1) NOT NULL PRIMARY KEY,
        company_id bigint NOT NULL,
        employee_id bigint NOT NULL,
        branch_id bigint NOT NULL,
        position_id bigint NOT NULL,
        superior_id bigint NULL,
        reason_id bigint NOT NULL,
        effective_date date NOT NULL,
        remarks nvarchar(1000) NULL,
        acknowledge_warning bit NOT NULL,
        assignment_version binary(8) NULL,
        requested_by bigint NULL,
        requested_at datetimeoffset NOT NULL,
        completed_at datetimeoffset NULL,
        failure nvarchar(1000) NULL,
        row_version rowversion NOT NULL
    );
    CREATE UNIQUE INDEX UX_scheduled_employee_assignment_pending
        ON dbo.scheduled_employee_assignments(company_id, employee_id) WHERE completed_at IS NULL;
    CREATE INDEX IX_scheduled_employee_assignment_due
        ON dbo.scheduled_employee_assignments(effective_date) WHERE completed_at IS NULL;
END;
