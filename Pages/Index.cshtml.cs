using System.Security.Claims;
using HQHRMS.Data;
using HQHRMS.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Pages;

public class IndexModel : PageModel
{
    private readonly HrmsDbContext _db;
    public IndexModel(HrmsDbContext db) => _db = db;

    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = "";
    public IReadOnlyList<NavModule> Modules { get; set; } = [];
    public bool DbOk { get; set; }
    public string DbLabel { get; set; } = "";

    public async Task OnGetAsync()
    {
        Role = User.FindFirstValue(ClaimTypes.Role) ?? "";
        DisplayName = User.FindFirstValue("FullName") ?? User.Identity?.Name ?? "";
        Modules = NavCatalog.ForRole(Role).ToList();
        try
        {
            DbOk = await _db.Database.CanConnectAsync();
            var sites = await _db.Sites.CountAsync();
            DbLabel = DbOk
                ? $"Connected to ORIGINAL-235-77\\SQL19 · HRMS · {sites} sites"
                : "SQL Server unreachable";
        }
        catch
        {
            DbOk = false;
            DbLabel = "SQL Server unreachable";
        }
        ViewData["Title"] = "Dashboard";
        ViewData["DbOk"] = DbOk;
        ViewData["DbLabel"] = DbLabel;
    }
}
