using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Accounting;

[Authorize]
public class SupplierQuotationsModel : AccountingPageModel
{
    public const int PageSize = 10;

    public SupplierQuotationsModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation) { }

    [BindProperty(SupportsGet = true)]
    public string? RfqSearch { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? RfqStatus { get; set; }

    [BindProperty(SupportsGet = true)]
    public int RfqPage { get; set; } = 1;

    [BindProperty(SupportsGet = true)]
    public string? SqSearch { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SqStatus { get; set; }

    [BindProperty(SupportsGet = true)]
    public int SqPage { get; set; } = 1;

    [BindProperty(SupportsGet = true)]
    public string Tab { get; set; } = "rfq";

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public AccDocTypeInfo RfqInfo { get; } = AccDocTypes.Find(AccDocTypes.Rfq)!;
    public AccDocTypeInfo SqInfo { get; } = AccDocTypes.Find(AccDocTypes.SupplierQuote)!;

    public List<AccDocument> Rfqs { get; private set; } = new();
    public List<AccDocument> Sqs { get; private set; } = new();
    public int RfqTotal { get; private set; }
    public int SqTotal { get; private set; }
    public int RfqPages => Math.Max(1, (int)Math.Ceiling(RfqTotal / (double)PageSize));
    public int SqPages => Math.Max(1, (int)Math.Ceiling(SqTotal / (double)PageSize));

    public Dictionary<long, List<AccDocument>> RfqLinked { get; private set; } = new(); // RFQ -> quotations
    public Dictionary<long, List<AccDocument>> SqLinked { get; private set; } = new(); // quotation -> POs
    public List<AccContact> Suppliers { get; private set; } = new();

    public int RfqWaiting { get; private set; }
    public int SqToConfirm { get; private set; }
    public int SqReady { get; private set; }
    public int SqUsed { get; private set; }

    private async Task<(List<AccDocument> Rows, int Total, int Page)> LoadAsync(
        string type,
        AccDocTypeInfo info,
        string? search,
        string? status,
        int page
    )
    {
        var q = Db
            .AccDocuments.AsNoTracking()
            .Include(d => d.Contact)
            .Where(d => d.CompanyId == CompanyId && d.DocType == type);

        if (!string.IsNullOrWhiteSpace(status) && info.Statuses.Contains(status))
            q = q.Where(d => d.Status == status);

        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
            q = q.Where(d =>
                d.DocNo.Contains(term)
                || (d.ReferenceNo != null && d.ReferenceNo.Contains(term))
                || (d.Contact != null && d.Contact.Name.Contains(term))
            );

        var total = await q.CountAsync();
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, pages);

        var rows = await q.OrderByDescending(d => d.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();
        return (rows, total, page);
    }

    private async Task<Dictionary<long, List<AccDocument>>> LinkedAsync(
        List<AccDocument> docs,
        string childType
    )
    {
        if (docs.Count == 0)
            return new();
        var ids = docs.Select(d => d.Id).ToList();
        var company = CompanyId;

        var derived = await Db
            .AccDocuments.AsNoTracking()
            .Where(d =>
                d.CompanyId == company
                && d.DocType == childType
                && d.SourceDocumentId != null
                && ids.Contains(d.SourceDocumentId.Value)
                && d.Status != "Cancelled"
            )
            .OrderBy(d => d.Id)
            .ToListAsync();

        return derived
            .GroupBy(d => d.SourceDocumentId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
    }

    public async Task<IActionResult> OnGetAsync()
    {
        Tab = string.Equals(Tab, "sq", StringComparison.OrdinalIgnoreCase) ? "sq" : "rfq";
        
        if (!await ResolveAccessAsync(RfqInfo.Slug))
            return Forbid();

        var company = CompanyId;

        (Rfqs, RfqTotal, RfqPage) = await LoadAsync(
            AccDocTypes.Rfq,
            RfqInfo,
            RfqSearch,
            RfqStatus,
            RfqPage
        );
        (Sqs, SqTotal, SqPage) = await LoadAsync(
            AccDocTypes.SupplierQuote,
            SqInfo,
            SqSearch,
            SqStatus,
            SqPage
        );

        RfqLinked = await LinkedAsync(Rfqs, AccDocTypes.SupplierQuote);
        SqLinked = await LinkedAsync(Sqs, AccDocTypes.PurchaseOrder);

        var all = Db.AccDocuments.AsNoTracking().Where(d => d.CompanyId == company);
        RfqWaiting = await all.CountAsync(d => d.DocType == "RFQ" && d.Status == "Sent");
        SqToConfirm = await all.CountAsync(d => d.DocType == "SQ" && d.Status == "Draft");
        SqReady = await all.CountAsync(d => d.DocType == "SQ" && d.Status == "Received");
        SqUsed = await all.CountAsync(d => d.DocType == "SQ" && d.Status == "Converted");

        if (CanCreate)
            Suppliers = await Db
                .AccContacts.AsNoTracking()
                .Where(c => c.CompanyId == company && c.IsActive && c.IsSupplier)
                .OrderBy(c => c.Name)
                .ToListAsync();

        return Page();
    }
}
