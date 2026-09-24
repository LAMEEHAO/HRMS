using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface ICompanySchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Keeps the existing dbo.companies table compatible with the Company master page.
/// The script only adds missing nullable columns and never creates a replacement table.
/// </summary>
public sealed class CompanySchemaService(HrmsDbContext db) : ICompanySchemaService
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

                IF COL_LENGTH(N'dbo.companies', N'registration_no') IS NULL
                BEGIN
                    ALTER TABLE dbo.companies ADD registration_no nvarchar(100) NULL;
                    IF COL_LENGTH(N'dbo.companies', N'company_registration_no') IS NOT NULL
                        EXEC(N'UPDATE dbo.companies SET registration_no = CONVERT(nvarchar(100), company_registration_no) WHERE registration_no IS NULL;');
                END;

                IF COL_LENGTH(N'dbo.companies', N'company_type') IS NULL
                    ALTER TABLE dbo.companies ADD company_type nvarchar(100) NULL;
                IF COL_LENGTH(N'dbo.companies', N'country') IS NULL
                    ALTER TABLE dbo.companies ADD country nvarchar(100) NULL;
                IF COL_LENGTH(N'dbo.companies', N'state') IS NULL
                    ALTER TABLE dbo.companies ADD state nvarchar(100) NULL;
                IF COL_LENGTH(N'dbo.companies', N'phone') IS NULL
                    ALTER TABLE dbo.companies ADD phone nvarchar(50) NULL;
                IF COL_LENGTH(N'dbo.companies', N'email') IS NULL
                    ALTER TABLE dbo.companies ADD email nvarchar(320) NULL;
                IF COL_LENGTH(N'dbo.companies', N'website') IS NULL
                    ALTER TABLE dbo.companies ADD website nvarchar(500) NULL;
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
