SELECT
    s.name AS schema_name,
    t.name AS table_name
FROM sys.tables t
JOIN sys.schemas s
    ON s.schema_id = t.schema_id
WHERE
    t.name LIKE '%Appraisal%'
 OR t.name LIKE '%Kpi%'
 OR t.name LIKE '%Scorecard%'
 OR t.name LIKE '%Reviewer%'
 OR t.name LIKE '%Reminder%'
 OR t.name LIKE '%Metric%'
 OR t.name LIKE '%TrainingRecommendation%'
 OR t.name LIKE '%CorporateKpi%'
 OR t.name LIKE '%SiteOperationalKpi%'
 OR t.name LIKE '%SiteKpiSnapshot%'
ORDER BY s.name, t.name;