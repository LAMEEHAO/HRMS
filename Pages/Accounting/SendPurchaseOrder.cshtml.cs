using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;
using static HrmsLogin.Models.AccDocumentHistory;

namespace HrmsLogin.Pages.Accounting;

[Authorize]
public class SendPurchaseOrderModel : AccountingPageModel
{
    private static readonly AccDocTypeInfo PoInfo = AccDocTypes.Find("PO")!;

    public SendPurchaseOrderModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation) { }

    [BindProperty(SupportsGet = true)]
    public long? SupplierId { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? QuotationId { get; set; }

    [BindProperty]
    public CreateInput Input { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public List<AccContact> Suppliers { get; private set; } = new();
    public List<AccDocument> Quotations { get; private set; } = new();
    public AccDocument? Quotation { get; private set; }

    /// <summary>Quotations of this supplier that can still become a PO (not linked to a live PO).</summary>
    private IQueryable<AccDocument> OpenQuotations(long supplierId)
    {
        var allowed = AccountingWorkflow.FindConversion("SQ")?.FromStatuses.ToArray();
        var company = CompanyId;

        var query = Db.AccDocuments.Where(d =>
            d.CompanyId == company
            && d.DocType == "SQ"
            && d.ContactId == supplierId
            && !Db.AccDocuments.Any(p =>
                p.SourceDocumentId == d.Id && p.DocType == "PO" && p.Status != "Cancelled"
            )
        );

        return allowed is { Length: > 0 } ? query.Where(d => allowed.Contains(d.Status)) : query;
    }

    private async Task LoadAsync()
    {
        var company = CompanyId;
        Suppliers = await Db
            .AccContacts.AsNoTracking()
            .Where(c => c.CompanyId == company && c.IsSupplier && c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync();

        if (SupplierId.HasValue && Suppliers.Any(s => s.Id == SupplierId.Value))
        {
            Quotations = await OpenQuotations(SupplierId.Value)
                .AsNoTracking()
                .OrderByDescending(d => d.IssueDate)
                .ThenByDescending(d => d.Id)
                .ToListAsync();

            if (QuotationId.HasValue && Quotations.Any(q => q.Id == QuotationId.Value))
                Quotation = await Db
                    .AccDocuments.AsNoTracking()
                    .Include(d => d.Lines.OrderBy(l => l.LineNumber))
                    .FirstAsync(d => d.Id == QuotationId.Value);
        }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await ResolveAccessAsync(PoInfo.Slug) || !CanCreate)
            return Forbid();
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!await ResolveAccessAsync(PoInfo.Slug) || !CanCreate)
            return Forbid();

        IActionResult Back(string msg, bool ok = false)
        {
            IsSuccess = ok;
            Message = msg;
            return RedirectToPage(
                new { supplierId = Input.SupplierId, quotationId = Input.QuotationId }
            );
        }

        var supplier = await Db.AccContacts.FirstOrDefaultAsync(c =>
            c.Id == Input.SupplierId && c.CompanyId == CompanyId && c.IsSupplier && c.IsActive
        );
        if (supplier == null)
            return Back(Loc.T("Choose a supplier from the list."));

        var quotation = await OpenQuotations(supplier.Id)
            .Include(d => d.Lines)
            .FirstOrDefaultAsync(d => d.Id == Input.QuotationId);
        if (quotation == null)
            return Back(
                Loc.T("That quotation is no longer available. It may already be linked to a purchase order.")
            );

        if (Input.ExpectedDelivery.HasValue && Input.ExpectedDelivery.Value.Date < DateTime.Today)
            return Back(Loc.T("The expected delivery date cannot be in the past."));

        var chosen = new List<(AccDocumentLine Line, decimal Qty)>();
        foreach (var pick in Input.Lines.Where(l => l.Include))
        {
            var line = quotation.Lines.FirstOrDefault(l => l.Id == pick.LineId);
            if (line == null)
                return Back(Loc.T("A selected item does not belong to this quotation."));
            if (pick.Quantity <= 0m || pick.Quantity > line.Quantity)
                return Back(
                    Loc.T("“{0}”: quantity must be above 0 and at most the quoted {1}.", line.Description, line.Quantity.ToString("0.####"))
                );
            chosen.Add((line, Math.Round(pick.Quantity, 4, MidpointRounding.AwayFromZero)));
        }
        if (chosen.Count == 0)
            return Back(Loc.T("Select at least one item to order."));

        var conversion = AccountingWorkflow.FindConversion("SQ");
        var po = new AccDocument
        {
            CompanyId = CompanyId,
            DocType = "PO",
            ContactId = supplier.Id,
            Status = "Draft",
            IssueDate = DateTime.Today,
            DueDate = Input.ExpectedDelivery?.Date,
            ReferenceNo = Clean(Input.ReferenceNo, 100) ?? quotation.ReferenceNo ?? quotation.DocNo,
            Currency = quotation.Currency,
            SourceDocumentId = quotation.Id,
            Notes = Clean(Input.Notes, 1000),
            Terms = Clean(Input.Terms, 1000),
            CreatedBy = CurrentUserName,
            CreatedAt = DateTime.UtcNow,
        };

        var n = 0;
        foreach (var (line, qty) in chosen)
            po.Lines.Add(
                new AccDocumentLine
                {
                    LineNumber = ++n,
                    Description = line.Description,
                    Quantity = qty,
                    Unit = line.Unit,
                    UnitPrice = line.UnitPrice,
                    DiscountPercent = line.DiscountPercent,
                    TaxPercent = line.TaxPercent,
                    SourceLineId = line.Id,
                    ItemId = line.ItemId
                }
            );

        AccountingWorkflow.CalculateTotals(po);
        po.DocNo = await NextDocumentNumberAsync("PO", po.IssueDate);
        Db.AccDocuments.Add(po);

        var from = quotation.Status;
        quotation.Status = conversion?.SourceStatusAfter ?? "Converted";
        quotation.UpdatedBy = CurrentUserName;
        quotation.UpdatedAt = DateTime.UtcNow;

        AddHistory(quotation, $"Purchase order {po.DocNo} created", from, quotation.Status, null);
        AddHistory(po, $"Created from quotation {quotation.DocNo}", null, "Draft", null);

        try
        {
            await Db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Back(Loc.T("Someone else changed this quotation. Check it and try again."));
        }

        IsSuccess = true;
        Message =
            Loc.T("Purchase order {0} created. Issue it, then download the PDF or email it to the supplier.", po.DocNo);
        return RedirectToPage("./Document", new { id = po.Id });
    }

    public class CreateInput
    {
        public long SupplierId { get; set; }
        public long QuotationId { get; set; }
        public DateTime? ExpectedDelivery { get; set; }
        public string? ReferenceNo { get; set; }
        public string? Notes { get; set; }
        public string? Terms { get; set; }
        public List<LineChoice> Lines { get; set; } = new();
    }

    public class LineChoice
    {
        public long LineId { get; set; }
        public bool Include { get; set; }
        public decimal Quantity { get; set; }
    }
}
