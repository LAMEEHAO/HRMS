CREATE OR ALTER VIEW dbo.LeaveEntitlementCalculationRules
AS
SELECT
    r.Id,
    r.LeaveTypeID,
    r.MinYearsService AS MinYearsOfService,
    r.MaxYearsService AS MaxYearsOfService,
    r.Days AS EntitlementDays,
    r.IsActive,
    g.id AS JobGradeId,
    e.id AS EmploymentTypeId,
    1 AS RulePriority
FROM dbo.LeaveEntitlementRules AS r
INNER JOIN dbo.LeaveTypes AS lt
    ON lt.LeaveTypeID = r.LeaveTypeID
LEFT JOIN dbo.job_grades AS g
    ON (g.grade_code = r.Grade OR g.grade_name = r.Grade)
    AND g.deleted_at IS NULL
LEFT JOIN dbo.reference_values AS e
    ON (
        e.value_code = r.EmploymentType
        OR e.value_name = r.EmploymentType
    )
    AND e.deleted_at IS NULL
    AND (
        e.company_id IS NULL
        OR e.company_id = lt.CompanyId
    )
    AND EXISTS (
        SELECT 1
        FROM dbo.reference_types AS t
        WHERE t.id = e.reference_type_id
          AND t.type_code = 'EMPLOYMENT_TYPE'
    )
WHERE
    (
        NULLIF(LTRIM(RTRIM(r.Grade)), '') IS NULL
        OR g.id IS NOT NULL
    )
    AND (
        NULLIF(LTRIM(RTRIM(r.EmploymentType)), '') IS NULL
        OR e.id IS NOT NULL
    )

-- Retain lower-priority tiers used by leave types created before the rules editor.
UNION ALL
SELECT -tier.Id, tier.LeaveTypeID, tier.MinYearsOfService, NULL, tier.Days,
       CAST(1 AS bit), CAST(NULL AS bigint), CAST(NULL AS bigint), 0
FROM dbo.LeaveEntitlementTiers AS tier;
