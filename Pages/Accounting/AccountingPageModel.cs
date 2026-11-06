using System.Data;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static HrmsLogin.Models.AccDocumentHistory;

namespace HrmsLogin.Pages.Accounting;

/// <summary>
/// Shared by the Accounting pages. Works out what the signed-in user may do on one module slug,
/// using the same module rights as the sidebar (Access Right Setup).
/// </summary>
public abstract class AccountingPageModel : PageModel
{
    protected readonly HrmsDbContext Db;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly INavigationPermissionService? _navigation;

    protected AccountingPageModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation
    )
    {
        Db = db;
        _companyContext = companyContext;
        _navigation = navigation;
    }

    public bool CanCreate { get; private set; }
    public bool CanEdit { get; private set; }
    public bool CanDelete { get; private set; }

    /// <summary>Issue purchase orders; post bills; issue invoices.</summary>
    public bool CanApprove { get; private set; }

    protected long CompanyId => _companyContext.RequireCompanyId();

    protected string CurrentUserName =>
        User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    /// <summary>What the signed-in user may do on one module.</summary>
    protected sealed record Rights(bool Create, bool Edit, bool Delete, bool Approve);

    /// <summary>The user's rights on a module slug, or null when they cannot open it.</summary>
    protected async Task<Rights?> GetRightsAsync(string moduleSlug)
    {
        if (_navigation?.IsDatabaseDriven != true)
        {
            var admin = User.IsInRole("HR_MANAGER") || User.IsInRole("SYSTEM_DEVELOPER");
            return admin ? new Rights(true, true, true, true) : null;
        }

        var access = await _navigation.GetModuleAccessAsync(
            User,
            moduleSlug,
            HttpContext.RequestAborted
        );

        if (access == null)
            return null;

        var system = access.IsSystemAccount;
        return new Rights(
            system || access.CanCreate,
            system || access.CanEdit,
            system || access.CanDelete,
            system || access.CanApprove
        );
    }

    /// <summary>Sets CanCreate / CanEdit / ... for this page. False when the user may not open it.</summary>
    protected async Task<bool> ResolveAccessAsync(string moduleSlug)
    {
        var rights = await GetRightsAsync(moduleSlug);
        if (rights == null)
            return false;

        CanCreate = rights.Create;
        CanEdit = rights.Edit;
        CanDelete = rights.Delete;
        CanApprove = rights.Approve;
        return true;
    }

    protected static string? Clean(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var t = value.Trim();
        return t.Length > maxLength ? t[..maxLength] : t;
    }

    protected void AddHistory(
        AccDocument doc,
        string action,
        string? from,
        string? to,
        string? note
    ) =>
        doc.History.Add(
            new AccDocumentHistory
            {
                ActionAt = DateTime.UtcNow,
                ActionBy = CurrentUserName,
                Action = action.Length > 60 ? action[..60] : action,
                FromStatus = from,
                ToStatus = to,
                Note = note,
            }
        );

    protected async Task<string> NextDocumentNumberAsync(string docType, DateTime date)
    {
        var docNo = new SqlParameter("@DocNo", SqlDbType.NVarChar, 40)
        {
            Direction = ParameterDirection.Output,
        };
        await Db.Database.ExecuteSqlRawAsync(
            "EXEC dbo.usp_Acc_NextDocumentNumber @CompanyId, @DocType, @DocDate, @DocNo OUTPUT",
            new SqlParameter("@CompanyId", CompanyId),
            new SqlParameter("@DocType", docType),
            new SqlParameter("@DocDate", SqlDbType.Date) { Value = date.Date },
            docNo
        );
        return (string)docNo.Value;
    }
}
