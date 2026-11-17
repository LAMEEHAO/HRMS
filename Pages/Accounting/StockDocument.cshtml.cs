using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Accounting;

[Authorize]
public class StockDocumentModel : AccountingPageModel
{
    private readonly AccStockService _stock;

    public StockDocumentModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        AccStockService stock,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation) => _stock = stock;

    [BindProperty(SupportsGet = true, Name = "id")]
    public long? Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Kind { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? SourceId { get; set; }

    [BindProperty]
    public FormInput Input { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public List<string> Errors { get; private set; } = new();
    public AccStockDocument? Doc { get; private set; }
    public AccDocument? Source { get; private set; }
    public List<AccItem> Items { get; private set; } = new();
    public Dictionary<long, AccItem> ItemMap { get; private set; } = new();
    public Dictionary<long, decimal> OnHand { get; private set; } = new();
    public List<Row> Rows { get; private set; } = new();
    public bool Editable { get; private set; }

    public bool IsDo => Kind == "DO";
    public string Label => IsDo ? "Delivery order" : "Goods received note";
    public string SourceLabel => IsDo ? "invoice" : "supplier bill";
    private string Slug => IsDo ? "acc-delivery-orders" : "acc-goods-received";

    private static readonly string[] DoSourceOk = { "Issued", "PartiallyPaid", "Paid" };
    private static readonly string[] GrnSourceOk = { "Posted", "PartiallyPaid", "Paid" };

    // ------------------------------------------------------------ load
    private async Task<IActionResult?> PrepareAsync()
    {
        if (Id.HasValue)
        {
            Doc = await Db
                .AccStockDocuments.Include(d => d.Lines.OrderBy(l => l.LineNumber))
                .Include(d => d.Contact)
                .FirstOrDefaultAsync(d => d.Id == Id.Value && d.CompanyId == CompanyId);
            if (Doc == null)
                return NotFound();
            Kind = Doc.Kind;
            SourceId = Doc.SourceDocumentId;
        }

        if (Kind is not ("DO" or "GRN"))
            return NotFound();
        if (!await ResolveAccessAsync(Slug))
            return Forbid();
        if (Doc == null && !CanCreate)
            return Forbid();

        var type = IsDo ? "SINV" : "VBILL";
        Source = await Db
            .AccDocuments.Include(d => d.Contact)
            .Include(d => d.Lines.OrderBy(l => l.LineNumber))
            .FirstOrDefaultAsync(d =>
                d.Id == SourceId && d.CompanyId == CompanyId && d.DocType == type
            );
        if (Source == null)
            return NotFound();

        if (Doc == null && !(IsDo ? DoSourceOk : GrnSourceOk).Contains(Source.Status))
        {
            IsSuccess = false;
            Message = IsDo
                ? Loc.T("Issue the invoice before creating a delivery order.")
                : Loc.T("Post the supplier bill before recording goods received.");
            return RedirectToPage("./Document", new { id = Source.Id });
        }
        return null;
    }

    private async Task BuildViewAsync()
    {
        Items = await Db
            .AccItems.AsNoTracking()
            .Where(i => i.CompanyId == CompanyId && i.IsActive && i.TracksStock)
            .OrderBy(i => i.Code)
            .ToListAsync();

        OnHand = await Db
            .AccStockMovements.AsNoTracking()
            .Where(m => m.CompanyId == CompanyId)
            .GroupBy(m => m.ItemId)
            .Select(g => new { g.Key, Q = g.Sum(m => m.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Q);

        var lineItemIds = Doc?.Lines.Select(l => l.ItemId).ToList() ?? new List<long>();
        ItemMap = await Db
            .AccItems.AsNoTracking()
            .Where(i => i.CompanyId == CompanyId && lineItemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id);

        Editable = Doc == null ? CanCreate : CanEdit && Doc.Status == "Draft";

        var srcIds = Source!.Lines.Select(l => l.Id).ToList();
        var excludeId = Doc?.Id ?? 0;
        var kind = Kind;
        var used = await Db
            .AccStockDocumentLines.AsNoTracking()
            .Where(x =>
                x.SourceLineId != null
                && srcIds.Contains(x.SourceLineId.Value)
                && x.StockDocument!.Kind == kind
                && x.StockDocument.Status != "Cancelled"
                && x.StockDocumentId != excludeId
            )
            .GroupBy(x => x.SourceLineId!.Value)
            .Select(g => new { g.Key, Q = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Q);

        Rows = new();
        foreach (var s in Source.Lines)
        {
            used.TryGetValue(s.Id, out var other);
            var remaining = Math.Max(0m, s.Quantity - other);
            var posted = Input.Lines.FirstOrDefault(l => l.SourceLineId == s.Id);
            var saved = Doc?.Lines.FirstOrDefault(l => l.SourceLineId == s.Id);

            Rows.Add(
                new Row
                {
                    SourceLineId = s.Id,
                    Description = s.Description,
                    Unit = s.Unit,
                    SourceQty = s.Quantity,
                    OtherQty = other,
                    Remaining = remaining,
                    ItemId = posted?.ItemId ?? saved?.ItemId ?? s.ItemId ?? 0,
                    Quantity =
                        posted?.Quantity ?? saved?.Quantity ?? (Doc == null ? remaining : 0m),
                    SerialText = posted?.SerialText ?? saved?.SerialText,
                }
            );
        }
    }

    private void FillInput() =>
        Input = new FormInput
        {
            DocDate = Doc?.DocDate ?? DateTime.Today,
            DeliveryAddress =
                Doc != null ? Doc.DeliveryAddress : (IsDo ? Source?.Contact?.Address : null),
            Notes = Doc?.Notes,
            RowVersion = Doc?.RowVersion == null ? null : Convert.ToBase64String(Doc.RowVersion),
        };

    public async Task<IActionResult> OnGetAsync()
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        FillInput();
        await BuildViewAsync();
        return Page();
    }

    // ------------------------------------------------------------ save draft
    public async Task<IActionResult> OnPostSaveAsync()
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        var creating = Doc == null;
        if (!creating && (!CanEdit || Doc!.Status != "Draft"))
            return Forbid();

        await BuildViewAsync(); // loads items and quantities already used elsewhere

        var errors = new List<string>();
        if (Input.DocDate.Year < 2000 || Input.DocDate.Year > 2100)
            errors.Add(Loc.T("Enter a valid date."));

        var picks = new List<(AccDocumentLine Src, FormLine In, Row Row)>();
        foreach (var l in Input.Lines)
        {
            var src = Source!.Lines.FirstOrDefault(x => x.Id == l.SourceLineId);
            var row = Rows.FirstOrDefault(x => x.SourceLineId == l.SourceLineId);
            if (src == null || row == null)
            {
                errors.Add(Loc.T("A line does not belong to the source document."));
                continue;
            }
            if (l.Quantity <= 0m)
                continue;

            if (l.Quantity > row.Remaining)
                errors.Add(
                    IsDo
                        ? Loc.T("“{0}”: {1} is more than the {2} still to deliver.", src.Description, l.Quantity.ToString("0.####"), row.Remaining.ToString("0.####"))
                        : Loc.T("“{0}”: {1} is more than the {2} still to receive.", src.Description, l.Quantity.ToString("0.####"), row.Remaining.ToString("0.####"))
                );
            if (!Items.Any(i => i.Id == l.ItemId))
                errors.Add(Loc.T("“{0}”: choose the stock item.", src.Description));
            picks.Add((src, l, row));
        }
        if (picks.Count == 0 && errors.Count == 0)
            errors.Add(Loc.T("Enter a quantity on at least one line."));

        if (errors.Count > 0)
        {
            Errors = errors;
            return Page();
        }

        AccStockDocument doc;
        if (creating)
        {
            doc = new AccStockDocument
            {
                CompanyId = CompanyId,
                Kind = Kind!,
                ContactId = Source!.ContactId,
                SourceDocumentId = Source.Id,
                Status = "Draft",
                CreatedBy = CurrentUserName,
            };
            Db.AccStockDocuments.Add(doc);
        }
        else
        {
            doc = Doc!;
            doc.UpdatedBy = CurrentUserName;
            doc.UpdatedAt = DateTime.UtcNow;
            if (!string.IsNullOrEmpty(Input.RowVersion))
                try
                {
                    Db.Entry(doc).Property(d => d.RowVersion).OriginalValue =
                        Convert.FromBase64String(Input.RowVersion);
                }
                catch (FormatException) { }
            Db.AccStockDocumentLines.RemoveRange(doc.Lines.ToList());
            doc.Lines.Clear();
        }

        doc.DocDate = Input.DocDate.Date;
        doc.DeliveryAddress = IsDo ? Clean(Input.DeliveryAddress, 500) : null;
        doc.Notes = Clean(Input.Notes, 1000);

        var n = 0;
        foreach (var (src, l, _) in picks)
        {
            var item = Items.First(i => i.Id == l.ItemId);
            doc.Lines.Add(
                new AccStockDocumentLine
                {
                    LineNumber = ++n,
                    ItemId = item.Id,
                    SourceLineId = src.Id,
                    Description = src.Description,
                    Quantity = Math.Round(l.Quantity, 4),
                    Unit = src.Unit ?? item.Unit,
                    SerialText = item.TracksSerial ? Clean(l.SerialText, 8000) : null,
                }
            );
        }

        if (creating)
            doc.DocNo = await NextDocumentNumberAsync(Kind!, doc.DocDate);

        try
        {
            await Db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            IsSuccess = false;
            Message = Loc.T("Someone else changed this document. Reload it and try again.");
            return RedirectToPage(new { id = doc.Id });
        }

        IsSuccess = true;
        Message = creating
            ? Loc.T("{0} {1} saved as a draft. Check it, then confirm to move stock.", Loc.T(Label), doc.DocNo)
            : Loc.T("{0} saved.", doc.DocNo);
        return RedirectToPage(new { id = doc.Id });
    }

    // ------------------------------------------------------------ confirm (moves stock)
    public async Task<IActionResult> OnPostConfirmAsync()
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();
        if (!CanEdit)
            return Forbid();

        var errors = await _stock.PostAsync(CompanyId, Doc.Id, CurrentUserName);
        if (errors.Count > 0)
        {
            Errors = errors;
            r = await PrepareAsync();
            if (r != null)
                return r; // the service cleared tracked entities
            FillInput();
            await BuildViewAsync();
            return Page();
        }

        IsSuccess = true;
        Message = IsDo
            ? Loc.T("{0} delivered. Stock and serial numbers updated.", Doc.DocNo)
            : Loc.T("{0} received. Stock and serial numbers updated.", Doc.DocNo);
        return RedirectToPage(new { id = Doc.Id });
    }

    public async Task<IActionResult> OnPostCancelAsync(string? reason)
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();
        if (!CanApprove)
            return Forbid();

        IActionResult Back(string m, bool ok)
        {
            IsSuccess = ok;
            Message = m;
            return RedirectToPage(new { id = Doc!.Id });
        }

        if (!IsDo)
            return Back(
                Loc.T("A posted goods received note cannot be cancelled. Use a stock adjustment on the Items page to correct it."),
                false
            );
        if (string.IsNullOrWhiteSpace(reason))
            return Back(Loc.T("Enter a reason for cancelling."), false);

        var errors = await _stock.CancelDeliveryAsync(
            CompanyId,
            Doc.Id,
            reason.Trim(),
            CurrentUserName
        );
        return errors.Count > 0
            ? Back(string.Join(" ", errors), false)
            : Back(
                Loc.T("Delivery order cancelled. The stock and serial numbers are back in stock."),
                true
            );
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();
        if (!CanDelete)
            return Forbid();
        if (Doc.Status != "Draft")
        {
            IsSuccess = false;
            Message = Loc.T("Only a draft can be deleted.");
            return RedirectToPage(new { id = Doc.Id });
        }

        var sourceId = Doc.SourceDocumentId;
        Db.AccStockDocuments.Remove(Doc);
        await Db.SaveChangesAsync();
        IsSuccess = true;
        Message = Loc.T("Draft deleted.");
        return RedirectToPage("./Document", new { id = sourceId });
    }

    // ------------------------------------------------------------ PDF
    public async Task<IActionResult> OnGetPdfAsync()
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();
        await BuildViewAsync();

        var company = await Db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == CompanyId);
        QuestPDF.Settings.License = LicenseType.Community;
        var title = IsDo ? "DELIVERY ORDER" : "GOODS RECEIVED NOTE";
        var doc = Doc;

        var bytes = Document
            .Create(c =>
                c.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(36);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily(HrmsLogin.Services.PdfFonts.Families));

                    page.Header()
                        .Row(row =>
                        {
                            row.RelativeItem()
                                .Column(col =>
                                {
                                    col.Item().Text(company?.CompanyName ?? "").Bold().FontSize(14);
                                    if (!string.IsNullOrWhiteSpace(company?.Address))
                                        col.Item().Text(company!.Address!).FontSize(8);
                                });
                            row.ConstantItem(200)
                                .Column(col =>
                                {
                                    col.Item().AlignRight().Text(title).Bold().FontSize(15);
                                    col.Item().AlignRight().Text(doc.DocNo).Bold();
                                    if (doc.Status == "Draft")
                                        col.Item()
                                            .AlignRight()
                                            .Text("DRAFT")
                                            .Bold()
                                            .FontColor(Colors.Red.Darken2);
                                    if (doc.Status == "Cancelled")
                                        col.Item()
                                            .AlignRight()
                                            .Text("CANCELLED")
                                            .Bold()
                                            .FontColor(Colors.Red.Darken2);
                                });
                        });

                    page.Content()
                        .PaddingTop(12)
                        .Column(col =>
                        {
                            col.Item()
                                .Row(row =>
                                {
                                    row.RelativeItem()
                                        .Column(x =>
                                        {
                                            x.Item()
                                                .Text(IsDo ? "DELIVER TO" : "RECEIVED FROM")
                                                .FontSize(7)
                                                .FontColor(Colors.Grey.Darken1);
                                            x.Item().Text(doc.Contact?.Name ?? "").Bold();
                                            var addr = IsDo
                                                ? doc.DeliveryAddress
                                                : doc.Contact?.Address;
                                            if (!string.IsNullOrWhiteSpace(addr))
                                                x.Item().Text(addr!);
                                            if (
                                                !string.IsNullOrWhiteSpace(
                                                    doc.Contact?.ContactPerson
                                                )
                                            )
                                                x.Item()
                                                    .Text("Attn: " + doc.Contact!.ContactPerson);
                                        });
                                    row.ConstantItem(200)
                                        .Column(x =>
                                        {
                                            x.Item().Text($"Date: {doc.DocDate:dd MMM yyyy}");
                                            x.Item()
                                                .Text(
                                                    $"{(IsDo ? "Invoice" : "Bill")}: {Source!.DocNo}"
                                                );
                                            if (!string.IsNullOrWhiteSpace(Source.ReferenceNo))
                                                x.Item().Text($"Ref: {Source.ReferenceNo}");
                                        });
                                });

                            col.Item()
                                .PaddingTop(12)
                                .Table(t =>
                                {
                                    t.ColumnsDefinition(cd =>
                                    {
                                        cd.ConstantColumn(22);
                                        cd.RelativeColumn(3);
                                        cd.ConstantColumn(60);
                                        cd.RelativeColumn(3);
                                    });
                                    IContainer H(IContainer x) =>
                                        x.Background(Colors.Grey.Lighten3).Border(0.5f).Padding(4);
                                    IContainer B(IContainer x) => x.Border(0.5f).Padding(4);
                                    t.Header(h =>
                                    {
                                        h.Cell().Element(H).Text("#").Bold();
                                        h.Cell().Element(H).Text("Item").Bold();
                                        h.Cell().Element(H).AlignRight().Text("Qty").Bold();
                                        h.Cell().Element(H).Text("Serial numbers").Bold();
                                    });
                                    foreach (var l in doc.Lines.OrderBy(x => x.LineNumber))
                                    {
                                        ItemMap.TryGetValue(l.ItemId, out var it);
                                        t.Cell().Element(B).Text(l.LineNumber.ToString());
                                        t.Cell()
                                            .Element(B)
                                            .Column(x =>
                                            {
                                                x.Item().Text(it?.Code ?? "").Bold();
                                                x.Item().Text(l.Description);
                                            });
                                        t.Cell()
                                            .Element(B)
                                            .AlignRight()
                                            .Text($"{l.Quantity:0.####} {l.Unit}");
                                        t.Cell()
                                            .Element(B)
                                            .Text(
                                                string.Join(
                                                    ", ",
                                                    AccStockService.ParseSerials(l.SerialText)
                                                )
                                            );
                                    }
                                });

                            if (!string.IsNullOrWhiteSpace(doc.Notes))
                            {
                                col.Item().PaddingTop(10).Text("Notes").Bold();
                                col.Item().Text(doc.Notes);
                            }

                            col.Item()
                                .PaddingTop(50)
                                .Row(row =>
                                {
                                    foreach (
                                        var who in IsDo
                                            ? new[]
                                            {
                                                "Delivered by",
                                                "Received by (name, signature, date)",
                                            }
                                            : new[] { "Checked by", "Received by" }
                                    )
                                        row.RelativeItem()
                                            .PaddingRight(20)
                                            .BorderTop(0.5f)
                                            .PaddingTop(3)
                                            .Text(who)
                                            .FontSize(8);
                                });
                        });

                    page.Footer()
                        .AlignCenter()
                        .Text(t =>
                        {
                            t.Span($"{doc.DocNo} · Page ");
                            t.CurrentPageNumber();
                            t.Span(" of ");
                            t.TotalPages();
                        });
                })
            )
            .GeneratePdf();

        return File(bytes, "application/pdf", $"{doc.DocNo}.pdf");
    }

    // ------------------------------------------------------------ form types
    public class Row
    {
        public long SourceLineId { get; set; }
        public string Description { get; set; } = "";
        public string? Unit { get; set; }
        public decimal SourceQty { get; set; }
        public decimal OtherQty { get; set; }
        public decimal Remaining { get; set; }
        public long ItemId { get; set; }
        public decimal Quantity { get; set; }
        public string? SerialText { get; set; }
    }

    public class FormInput
    {
        public DateTime DocDate { get; set; } = DateTime.Today;
        public string? DeliveryAddress { get; set; }
        public string? Notes { get; set; }
        public string? RowVersion { get; set; }
        public List<FormLine> Lines { get; set; } = new();
    }

    public class FormLine
    {
        public long SourceLineId { get; set; }
        public long ItemId { get; set; }
        public decimal Quantity { get; set; }
        public string? SerialText { get; set; }
    }
}
