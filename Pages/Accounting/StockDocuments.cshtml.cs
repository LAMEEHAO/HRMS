using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Accounting;

[Authorize]
public class StockDocumentsModel : AccountingPageModel
{
    public const int PageSize = 15;

    public StockDocumentsModel(
        HrmsDbContext db,
        ICurrentCompanyContext c,
        INavigationPermissionService? n = null
    )
        : base(db, c, n) { }

    [BindProperty(SupportsGet = true)]
    public string? Kind { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public bool IsDo => Kind != "GRN";
    public string Plural => IsDo ? "Delivery orders" : "Goods received notes";
    public List<AccStockDocument> Documents { get; private set; } = new();
    public Dictionary<long, string> SourceNos { get; private set; } = new();
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));

    public async Task<IActionResult> OnGetAsync()
    {
        Kind = IsDo ? "DO" : "GRN";
        if (!await ResolveAccessAsync(IsDo ? "acc-delivery-orders" : "acc-goods-received"))
            return Forbid();

        var q = Db
            .AccStockDocuments.AsNoTracking()
            .Include(d => d.Contact)
            .Where(d => d.CompanyId == CompanyId && d.Kind == Kind);
        if (!string.IsNullOrWhiteSpace(Status))
            q = q.Where(d => d.Status == Status);
        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            q = q.Where(d =>
                d.DocNo.Contains(term) || (d.Contact != null && d.Contact.Name.Contains(term))
            );

        Total = await q.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);
        Documents = await q.OrderByDescending(d => d.DocDate)
            .ThenByDescending(d => d.Id)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();

        var ids = Documents.Select(d => d.SourceDocumentId).Distinct().ToList();
        SourceNos = await Db
            .AccDocuments.AsNoTracking()
            .Where(d => ids.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.DocNo);
        return Page();
    }
}
