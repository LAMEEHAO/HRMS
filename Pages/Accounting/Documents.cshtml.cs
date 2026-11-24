using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static HrmsLogin.Models.AccDocumentHistory;

namespace HrmsLogin.Pages.Accounting;

/// <summary>The list of one kind of document: ?type=RFQ, PO, VBILL, SQUOTE, SORDER or SINV.</summary>
[Authorize]
public class DocumentsModel : AccountingPageModel
{
    public const int PageSize = 15;

    private static readonly string[] OpenPayable = ["Posted", "Issued", "PartiallyPaid"];
    private static readonly string[] Finished =
    [
        "Converted",
        "Billed",
        "Invoiced",
        "Rejected",
        "Cancelled",
        "Expired",
        "Paid",
    ];
    private readonly AccFileStore _files;

    public DocumentsModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        AccFileStore files,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation)
    {
        _files = files;
    }

    public Dictionary<long, List<AccDocument>> Linked { get; private set; } = new();
    public AccDocTypeInfo? LinkTarget { get; private set; }
    public List<AccContact> ImportContacts { get; private set; } = new();
    public bool CanImportPdf => Info.Code is "VBILL" or "SORDER";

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

    protected static string? StockKindFor(string docType) =>
        docType switch
        {
            "SINV" or "SORDER" => "DO",
            "VBILL" or "PO" => "GRN",
            _ => null,
        };

    protected static bool StockStatusOk(string docType, string status) =>
        docType switch
        {
            "SINV" => status is "Issued" or "PartiallyPaid" or "Paid",
            "SORDER" => status is "Confirmed" or "Invoiced",
            "VBILL" => status is "Posted" or "PartiallyPaid" or "Paid",
            "PO" => status is "Issued" or "Received" or "Billed",
            _ => false,
        };

    /// <summary>The number of a stock document on the previous or next document of the same goods, if any.</summary>
    protected async Task<string?> StockBlockerAsync(AccDocument source, string kind)
    {
        var related = new List<long>();
        if (source.SourceDocumentId.HasValue)
            related.Add(source.SourceDocumentId.Value);
        related.AddRange(
            await Db
                .AccDocuments.AsNoTracking()
                .Where(d => d.CompanyId == CompanyId && d.SourceDocumentId == source.Id)
                .Select(d => d.Id)
                .ToListAsync()
        );
        if (related.Count == 0)
            return null;

        return await Db
            .AccStockDocuments.AsNoTracking()
            .Where(s =>
                s.CompanyId == CompanyId
                && s.Kind == kind
                && s.Status != "Cancelled"
                && related.Contains(s.SourceDocumentId)
            )
            .Select(s => s.DocNo)
            .FirstOrDefaultAsync();
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var info = AccDocTypes.Find(TypeCode);
        if (info == null)
            return NotFound();

        Info = info;

        if (info.Code is AccDocTypes.Rfq or AccDocTypes.SupplierQuote)
            return RedirectToPage("./SupplierQuotations");

        if (!await ResolveAccessAsync(info.Slug))
            return Forbid();

        var company = CompanyId;
        var today = DateTime.Today;

        var all = Db
            .AccDocuments.AsNoTracking()
            .Where(d => d.CompanyId == company && d.DocType == info.Code);

        AllCount = await all.CountAsync();
        ValueTotal =
            await all.Where(d =>
                    d.Status != "Cancelled" && d.Status != "Rejected" && d.Status != "Draft"
                )
                .SumAsync(d => (decimal?)d.Total)
            ?? 0m;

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

        var conversion = AccountingWorkflow.FindConversion(info.Code);
        LinkTarget = conversion == null ? null : AccDocTypes.Find(conversion.ToType);
        if (LinkTarget != null && Documents.Count > 0)
        {
            var ids = Documents.Select(d => d.Id).ToList();
            var derived = await Db
                .AccDocuments.AsNoTracking()
                .Where(d =>
                    d.CompanyId == company
                    && d.SourceDocumentId != null
                    && ids.Contains(d.SourceDocumentId.Value)
                    && d.DocType == LinkTarget.Code
                    && d.Status != "Cancelled"
                )
                .OrderBy(d => d.Id)
                .ToListAsync();
            Linked = derived
                .GroupBy(d => d.SourceDocumentId!.Value)
                .ToDictionary(g => g.Key, g => g.ToList());
        }

        if (CanImportPdf && CanCreate)
        {
            var supplierSide = info.ContactIsSupplier;
            ImportContacts = await Db
                .AccContacts.AsNoTracking()
                .Where(c =>
                    c.CompanyId == company
                    && c.IsActive
                    && (supplierSide ? c.IsSupplier : c.IsCustomer)
                )
                .OrderBy(c => c.Name)
                .ToListAsync();
        }
        return Page();
    }

    public async Task<IActionResult> OnPostImportPdfAsync(
        long importContactId,
        IFormFile? importFile
    )
    {
        var info = AccDocTypes.Find(TypeCode);

        // guard: allow SQ, VBILL, SORDER
        if (info == null || info.Code is not ("SQ" or "VBILL" or "SORDER"))
            return NotFound();
        Info = info;
        if (!await ResolveAccessAsync(info.Slug))
            return Forbid();
        if (!CanCreate)
            return Forbid();

        IActionResult Back(string msg, bool ok)
        {
            IsSuccess = ok;
            Message = msg;
            return info.Code == "SQ"
                ? RedirectToPage("./SupplierQuotations")
                : RedirectToPage(new { type = info.Code });
        }

        var contact = await Db.AccContacts.FirstOrDefaultAsync(c =>
            c.Id == importContactId
            && c.CompanyId == CompanyId
            && c.IsActive
            && (info.ContactIsSupplier ? c.IsSupplier : c.IsCustomer)
        );
        if (contact == null)
            return Back(
                info.ContactIsSupplier
                    ? Loc.T("Choose a supplier from the list.")
                    : Loc.T("Choose a customer from the list."),
                false
            );

        var (bytes, error) = await AccFileStore.ReadPdfAsync(importFile);
        if (bytes == null)
            return Back(error!, false);

        var extracted = AccPdfReader.Read(bytes);
        var today = DateTime.Today;
        var issue = extracted.Date ?? today;
        DateTime? due = extracted.DueDate is { } d && d >= issue ? d : null;
        if (due == null && info.IsPayable)
            due = issue.AddDays(contact.PaymentTermsDays);

        var doc = new AccDocument
        {
            CompanyId = CompanyId,
            DocType = info.Code,
            ContactId = contact.Id,
            Status = "Draft",
            IssueDate = issue,
            DueDate = due,
            ReferenceNo = Clean(extracted.Number, 100),
            Currency = "MYR",
            Notes = Clean(
                $"Imported from PDF “{importFile!.FileName}”. Check every figure against the original.",
                1000
            ),
            CreatedBy = CurrentUserName,
            CreatedAt = DateTime.UtcNow,
        };

        var n = 0;
        foreach (var l in extracted.Lines.Take(200))
        {
            if (l.UnitPrice > 1_000_000_000m || l.Quantity > 1_000_000m)
                continue;
            doc.Lines.Add(
                new AccDocumentLine
                {
                    LineNumber = ++n,
                    Description = l.Description.Length > 500 ? l.Description[..500] : l.Description,
                    Quantity = l.Quantity,
                    Unit = Clean(l.Unit, 20),
                    UnitPrice = l.UnitPrice,
                    DiscountPercent = l.DiscountPercent,
                    TaxPercent = l.TaxPercent,
                }
            );
        }

        AccountingWorkflow.CalculateTotals(doc);
        doc.DocNo = await NextDocumentNumberAsync(info.Code, doc.IssueDate);

        var stored = await _files.SaveAsync(CompanyId, bytes);
        doc.Files.Add(
            new AccDocumentFile
            {
                CompanyId = CompanyId,
                FileName = Path.GetFileName(importFile.FileName),
                StoredName = stored,
                SizeBytes = bytes.Length,
                UploadedBy = CurrentUserName,
            }
        );
        AddHistory(doc, "Imported from PDF", null, "Draft", null);
        Db.AccDocuments.Add(doc);

        try
        {
            await Db.SaveChangesAsync();
        }
        catch
        {
            _files.Delete(CompanyId, stored);
            throw;
        }

        Message =
            !extracted.HasText
                ? Loc.T(
                    "{0} created with the PDF attached, but no text could be read (it may be a scan). Enter the details by hand.",
                    doc.DocNo
                )
            : n == 0
                ? Loc.T(
                    "{0} created with the PDF attached, but no item rows were recognised. Use “Show what was read” to see the layout, or enter the lines by hand.",
                    doc.DocNo
                )
            : Loc.T(
                "{0} created from the PDF: {1} line(s) found. Review every field before using it.",
                doc.DocNo,
                n
            );

        string? duplicateNote = null;
        if (info.Code == "SQ" && !string.IsNullOrWhiteSpace(extracted.Number))
        {
            var dup = await Db
                .AccDocuments.AsNoTracking()
                .Where(d =>
                    d.CompanyId == CompanyId
                    && d.DocType == "SQ"
                    && d.ContactId == contact.Id
                    && d.Id != doc.Id
                    && d.Status != "Cancelled"
                    && d.ReferenceNo == extracted.Number
                )
                .Select(d => d.DocNo)
                .FirstOrDefaultAsync();
            if (dup != null)
                duplicateNote =
                    " "
                    + Loc.T(
                        "Note: this supplier already has a quotation numbered {0} ({1}).",
                        extracted.Number,
                        dup
                    );
        }

        Message +=
            (
                info.Code == "SQ"
                    ? " "
                        + Loc.T(
                            "Confirm it once it is correct so it can be used for a purchase order."
                        )
                    : ""
            ) + duplicateNote;

        return RedirectToPage("./Document", new { id = doc.Id });
    }
}
