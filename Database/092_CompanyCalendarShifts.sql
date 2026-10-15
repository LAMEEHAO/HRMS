-- =====================================================================
-- 092_CompanyCalendarShifts.sql
-- Company working calendar becomes shift based:
--   * CompanyWorkingDays / CompanyShifts gain a nullable BranchId
--     (NULL = company default calendar, value = branch specific calendar).
--   * The old UNIQUE (CompanyId, DayOfWeek) index would block branch rows and,
--     once branch rows exist, made the company calendar list every day twice.
--     It is replaced by two filtered unique indexes.
-- Idempotent: safe to run more than once.
-- =====================================================================
SET ANSI_NULLS ON;

SET QUOTED_IDENTIFIER ON;


GO
IF COL_LENGTH(N'dbo.CompanyWorkingDays', N'BranchId') IS NULL
  ALTER TABLE dbo.CompanyWorkingDays
    ADD BranchId BIGINT NULL;


GO
IF COL_LENGTH(N'dbo.CompanyShifts', N'BranchId') IS NULL
  ALTER TABLE dbo.CompanyShifts
    ADD BranchId BIGINT NULL;


GO
IF EXISTS (SELECT 1
           FROM   sys.indexes
           WHERE  name = N'UX_CompanyWorkingDays_Company_Day'
                  AND object_id = OBJECT_ID(N'dbo.CompanyWorkingDays'))
  DROP INDEX UX_CompanyWorkingDays_Company_Day
    ON dbo.CompanyWorkingDays;


GO
-- Remove exact duplicate company-default rows (same company + weekday), keeping the oldest.
DELETE w
FROM   dbo.CompanyWorkingDays AS w
WHERE  w.BranchId IS NULL
       AND EXISTS (SELECT 1
                   FROM   dbo.CompanyWorkingDays AS o
                   WHERE  o.BranchId IS NULL
                          AND o.CompanyId = w.CompanyId
                          AND o.DayOfWeek = w.DayOfWeek
                          AND o.Id < w.Id);


GO
DELETE w
FROM   dbo.CompanyWorkingDays AS w
WHERE  w.BranchId IS NOT NULL
       AND EXISTS (SELECT 1
                   FROM   dbo.CompanyWorkingDays AS o
                   WHERE  o.BranchId = w.BranchId
                          AND o.CompanyId = w.CompanyId
                          AND o.DayOfWeek = w.DayOfWeek
                          AND o.Id < w.Id);


GO
IF NOT EXISTS (SELECT 1
               FROM   sys.indexes
               WHERE  name = N'UX_CompanyWorkingDays_Company_Day_Default'
                      AND object_id = OBJECT_ID(N'dbo.CompanyWorkingDays'))
  CREATE UNIQUE INDEX UX_CompanyWorkingDays_Company_Day_Default
    ON dbo.CompanyWorkingDays(CompanyId, DayOfWeek) WHERE BranchId IS NULL;


GO
IF NOT EXISTS (SELECT 1
               FROM   sys.indexes
               WHERE  name = N'UX_CompanyWorkingDays_Company_Branch_Day'
                      AND object_id = OBJECT_ID(N'dbo.CompanyWorkingDays'))
  CREATE UNIQUE INDEX UX_CompanyWorkingDays_Company_Branch_Day
    ON dbo.CompanyWorkingDays(CompanyId, BranchId, DayOfWeek) WHERE BranchId IS NOT NULL;


GO
IF NOT EXISTS (SELECT 1
               FROM   sys.indexes
               WHERE  name = N'IX_CompanyShifts_Company_Branch_Day'
                      AND object_id = OBJECT_ID(N'dbo.CompanyShifts'))
  CREATE INDEX IX_CompanyShifts_Company_Branch_Day
    ON dbo.CompanyShifts(CompanyId, BranchId, DayOfWeek, SortOrder);