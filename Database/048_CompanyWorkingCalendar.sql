-- =====================================================================
-- 048_CompanyWorkingCalendar.sql
-- Company-specific weekly working days used by e-Leave and Payroll.
-- DayOfWeek: Sunday=0, Monday=1, ... Saturday=6.
-- =====================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'[dbo].[CompanyWorkingDays]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CompanyWorkingDays]
    (
        [Id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [CompanyId] BIGINT NOT NULL,
        [DayOfWeek] INT NOT NULL,
        [IsWorkingDay] BIT NOT NULL DEFAULT (0),
        [WorkingHours] DECIMAL(5,2) NOT NULL DEFAULT (8.00),

        CONSTRAINT [FK_CompanyWorkingDays_Companies]
            FOREIGN KEY ([CompanyId]) REFERENCES [dbo].[companies] ([id]) ON DELETE CASCADE,

        CONSTRAINT [CK_CompanyWorkingDays_DayOfWeek]
            CHECK ([DayOfWeek] BETWEEN 0 AND 6),

        CONSTRAINT [CK_CompanyWorkingDays_WorkingHours]
            CHECK ([WorkingHours] >= 0 AND [WorkingHours] <= 24)
    );

    CREATE UNIQUE INDEX [UX_CompanyWorkingDays_Company_Day]
        ON [dbo].[CompanyWorkingDays] ([CompanyId], [DayOfWeek]);
END;
GO

-- Create the normal Monday-Friday schedule for existing companies.
INSERT INTO [dbo].[CompanyWorkingDays]
    ([CompanyId], [DayOfWeek], [IsWorkingDay], [WorkingHours])
SELECT c.[id], d.[DayOfWeek],
       CASE WHEN d.[DayOfWeek] BETWEEN 1 AND 5 THEN CAST(1 AS BIT) ELSE CAST(0 AS BIT) END,
       CAST(8.00 AS DECIMAL(5,2))
FROM [dbo].[companies] c
CROSS JOIN
(
    SELECT 0 AS [DayOfWeek]
    UNION ALL SELECT 1
    UNION ALL SELECT 2
    UNION ALL SELECT 3
    UNION ALL SELECT 4
    UNION ALL SELECT 5
    UNION ALL SELECT 6
) d
WHERE NOT EXISTS
(
    SELECT 1
    FROM [dbo].[CompanyWorkingDays] w
    WHERE w.[CompanyId] = c.[id]
      AND w.[DayOfWeek] = d.[DayOfWeek]
);
GO
