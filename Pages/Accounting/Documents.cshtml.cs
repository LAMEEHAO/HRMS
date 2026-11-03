using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Accounting;

/// <summary>The list of one kind of document: ?type=RFQ, PO, VBILL, SQUOTE, SORDER or SINV.</summary>
[Authorize]
public class DocumentsModel : AccountingPageModel
{
    public const int PageSize = 15;

    private static readonly string[] OpenPayable = ["Posted", "Issued", "PartiallyPaid"];
    private static readonly string[] Finished =
        ["Converted", "Billed", "Invoiced", "Rejected", "Cancelled", "Expired", "Paid"];

    public DocumentsModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation) { }

    [BindProperty(SupportsGet = true, Name = "type")]
    public string? TypeCode { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateTime? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public AccDocTypeInfo Info { get; private set; } = AccDocTypes.All[0];
    public List<AccDocument> Documents { get; private set; } = new();
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));

    // summary cards
    public int AllCount { get; private set; }
    public decimal ValueTotal { get; private set; }
    public decimal Outstanding { get; private set; }
    public int OverdueCount { get; private set; }
    public int OpenCount { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var info = AccDocTypes.Find(TypeCode);
        if (info == null)
            return NotFound();

        Info = info;

        if (!await ResolveAccessAsync(info.Slug))
            return Forbid();

        var company = CompanyId;
        var today = DateTime.Today;

        var all = Db.AccDocuments.AsNoTracking()
            .Where(d => d.CompanyId == company && d.DocType == info.Code);

        AllCount = await all.CountAsync();
        ValueTotal =
            await all.Where(d => d.Status != "Cancelled" && d.Status != "Rejected" && d.Status != "Draft")
                .SumAsync(d => (decimal?)d.Total) ?? 0m;

        if (info.IsPayable)
        {
            var open = all.Where(d => OpenPayable.Contains(d.Status));
            Outstanding = await open.SumAsync(d => (decimal?)(d.Total - d.AmountPaid)) ?? 0m;
            OverdueCount = await open.CountAsync(d =>
                d.DueDate != null && d.DueDate < today && d.Total - d.AmountPaid > 0m
            );
        }
        else
        {
            OpenCount = await all.CountAsync(d => !Finished.Contains(d.Status));
        }

        var query = all.Include(d => d.Contact).AsQueryable();

        if (!string.IsNullOrWhiteSpace(Status) && info.Statuses.Contains(Status))
            query = query.Where(d => d.Status == Status);

        if (From.HasValue)
            query = query.Where(d => d.IssueDate >= From.Value.Date);
        if (To.HasValue)
            query = query.Where(d => d.IssueDate <= To.Value.Date);

        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(d =>
                d.DocNo.Contains(term)
                || (d.ReferenceNo != null && d.ReferenceNo.Contains(term))
                || (d.Contact != null && d.Contact.Name.Contains(term))
            );

        Total = await query.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);

        Documents = await query
            .OrderByDescending(d => d.IssueDate)
            .ThenByDescending(d => d.Id)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();

        return Page();
    }
}
