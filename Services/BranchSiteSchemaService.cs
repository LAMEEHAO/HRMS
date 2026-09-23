using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IBranchSiteSchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Extends the existing dbo.branches table for the Branch / Site master page.
/// It never creates a replacement branch table and is safe to run repeatedly.
/// </summary>
public sealed class BranchSiteSchemaService(HrmsDbContext db) : IBranchSiteSchemaService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool _isReady;

    public async Task EnsureReadyAsync(CancellationToken cancellationToken = default)
    {
        if (_isReady) return;

        await Gate.WaitAsync(cancellationToken);
        try
        {
            if (_isReady) return;

            await db.Database.ExecuteSqlRawAsync(
                """
                SET XACT_ABORT ON;

                IF OBJECT_ID(N'dbo.branches', N'U') IS NULL
                    THROW 52100, 'dbo.branches is required before Branch / Site can be used.', 1;

                IF COL_LENGTH(N'dbo.branches', N'site_type') IS NULL
                    ALTER TABLE dbo.branches ADD site_type nvarchar(100) NULL;
                IF COL_LENGTH(N'dbo.branches', N'city') IS NULL
                    ALTER TABLE dbo.branches ADD city nvarchar(100) NULL;
                IF COL_LENGTH(N'dbo.branches', N'phone') IS NULL
                    ALTER TABLE dbo.branches ADD phone varchar(50) NULL;
                IF COL_LENGTH(N'dbo.branches', N'email') IS NULL
                    ALTER TABLE dbo.branches ADD email varchar(320) NULL;
                IF COL_LENGTH(N'dbo.branches', N'site_manager_id') IS NULL
                    ALTER TABLE dbo.branches ADD site_manager_id bigint NULL;
                IF COL_LENGTH(N'dbo.branches', N'effective_date') IS NULL
                    ALTER TABLE dbo.branches ADD effective_date date NULL;

                EXEC(N'
                    UPDATE dbo.branches
                    SET site_type = CASE WHEN is_head_office = 1 THEN N''''Head Office'''' ELSE N''''Branch Office'''' END
                    WHERE site_type IS NULL;

                    UPDATE dbo.branches
                    SET effective_date = CONVERT(date, created_at)
                    WHERE effective_date IS NULL;');

                IF NOT EXISTS (
                    SELECT 1 FROM sys.foreign_keys
                    WHERE name = N'FK_branches_site_manager'
                      AND parent_object_id = OBJECT_ID(N'dbo.branches'))
                BEGIN
                    ALTER TABLE dbo.branches WITH CHECK
                    ADD CONSTRAINT FK_branches_site_manager
                        FOREIGN KEY (site_manager_id) REFERENCES dbo.employees(id);
                    ALTER TABLE dbo.branches CHECK CONSTRAINT FK_branches_site_manager;
                END;

                IF NOT EXISTS (
                    SELECT 1 FROM sys.indexes
                    WHERE object_id = OBJECT_ID(N'dbo.branches')
                      AND name = N'IX_branches_site_manager_id')
                    CREATE INDEX IX_branches_site_manager_id ON dbo.branches(site_manager_id);
                """,
                cancellationToken);

            _isReady = true;
        }
        finally
        {
            Gate.Release();
        }
    }
}
