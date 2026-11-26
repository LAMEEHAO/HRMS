using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;
using static HrmsLogin.Models.AccDocumentHistory;

namespace HrmsLogin.Pages.Accounting;

/// <summary>
/// One accounting document: create or edit it, move it through its statuses, turn it into the next
/// document (RFQ to PO, PO to purchase invoice, quotation to customer PO, customer PO to invoice),
/// and record payments against bills and invoices.
/// </summary>
[Authorize]
public class DocumentModel : AccountingPageModel
{
    public static readonly string[] PaymentMethods =
    [
        "Bank transfer",
        "Cheque",
        "Cash",
        "Card",
        "Online banking",
        "Other",
    ];

    private readonly AccFileStore _files;
    private readonly IAccEmailService _mail;
    private readonly ILogger<DocumentModel> _log;
    private readonly AccStockService _stock;

    [BindProperty(SupportsGet = true, Name = "id")]
    public long? Id { get; set; }

    [BindProperty(SupportsGet = true, Name = "type")]
    public string? TypeCode { get; set; }

    [BindProperty]
    public DocumentInput Input { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public AccDocTypeInfo Info { get; private set; } = AccDocTypes.All[0];
    public AccDocument? Doc { get; private set; }
    public bool IsNew => Doc == null;
    public bool Editable { get; private set; }
    public List<AccContact> Contacts { get; private set; } = new();
    public AccDocument? Source { get; private set; }
    public List<AccDocument> Derived { get; private set; } = new();
    public List<AccTransition> Transitions { get; private set; } = new();
    public string? StockBlockedBy { get; private set; }

    /// <summary>The "create the next document" step, when this document is ready for it.</summary>
    public AccConversion? Conversion { get; private set; }

    public AccDocTypeInfo? ConversionTarget { get; private set; }
    public bool ConversionAllowed { get; private set; }

    public List<ItemOption> ItemOptions { get; private set; } = new();

    public sealed record ItemOption(long Id, string Code, string Name, string? Unit, decimal Price);

    public List<AccStockDocument> StockDocs { get; private set; } = new();
    public string? StockKind { get; private set; }
    public bool CanCreateStockDoc { get; private set; }

    public bool CanRecordPayment =>
        Doc != null
        && Info.IsPayable
        && CanEdit
        && Doc.Status is "Posted" or "Issued" or "PartiallyPaid";

    public string ListPage =>
        Info.Code is AccDocTypes.Rfq or AccDocTypes.SupplierQuote
            ? "./SupplierQuotations"
            : "./Documents";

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

    public DocumentModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        AccFileStore files,
        IAccEmailService mail,
        ILogger<DocumentModel> log,
        AccStockService stock,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation)
    {
        _files = files;
        _mail = mail;
        _log = log;
        _stock = stock;
    }

    // =========================================================
    // LOAD
    // =========================================================

    private async Task<IActionResult?> PrepareAsync()
    {
        if (Id.HasValue)
        {
            Doc = await Db
                .AccDocuments.Include(d => d.Contact)
                .Include(d => d.Lines.OrderBy(l => l.LineNumber))
                .Include(d => d.Payments.OrderBy(p => p.PaymentDate).ThenBy(p => p.Id))
                .Include(d =>
                    d.History.OrderByDescending(h => h.ActionAt).ThenByDescending(h => h.Id)
                )
                .Include(d => d.Files)
                .AsSplitQuery()
                .FirstOrDefaultAsync(d => d.Id == Id.Value && d.CompanyId == CompanyId);

            if (Doc == null)
                return NotFound();

            TypeCode = Doc.DocType;
        }

        var info = AccDocTypes.Find(TypeCode);
        if (info == null)
            return NotFound();

        Info = info;

        if (!await ResolveAccessAsync(info.Slug))
            return Forbid();

        if (Doc == null && !CanCreate)
            return Forbid();

        return null;
    }

    private async Task BuildViewAsync()
    {
        var company = CompanyId;
        var supplierSide = Info.ContactIsSupplier;
        var currentContactId = Doc?.ContactId ?? Input.ContactId;

        Contacts = await Db
            .AccContacts.AsNoTracking()
            .Where(c =>
                c.CompanyId == company
                && (supplierSide ? c.IsSupplier : c.IsCustomer)
                && (c.IsActive || c.Id == currentContactId)
            )
            .OrderBy(c => c.Name)
            .ToListAsync();

        var purchase = Info.Side == "Purchase";
        ItemOptions = await Db
            .AccItems.AsNoTracking()
            .Where(i => i.CompanyId == company && i.IsActive && i.TracksStock)
            .OrderBy(i => i.Code)
            .Select(i => new ItemOption(
                i.Id,
                i.Code,
                i.Name,
                i.Unit,
                purchase ? i.DefaultCost : i.DefaultPrice
            ))
            .ToListAsync();

        Editable = Doc == null ? CanCreate : CanEdit && AccountingWorkflow.IsEditable(Doc);

        if (Doc == null)
            return;
        StockKind = StockKindFor(Doc.DocType);
        if (StockKind != null)
        {
            StockDocs = await Db
                .AccStockDocuments.AsNoTracking()
                .Where(d => d.CompanyId == company && d.SourceDocumentId == Doc.Id)
                .OrderBy(d => d.Id)
                .ToListAsync();

            StockBlockedBy = await StockBlockerAsync(Doc, StockKind);

            var rights = await GetRightsAsync(
                StockKind == "DO" ? "acc-delivery-orders" : "acc-goods-received"
            );
            CanCreateStockDoc =
                rights is { Create: true }
                && StockStatusOk(Doc.DocType, Doc.Status)
                && StockBlockedBy == null;
        }
        Transitions = AccountingWorkflow.AvailableTransitions(Doc).ToList();

        var conversion = AccountingWorkflow.FindConversion(Doc.DocType);
        if (conversion != null && conversion.FromStatuses.Contains(Doc.Status))
        {
            Conversion = conversion;
            ConversionTarget = AccDocTypes.Find(conversion.ToType);

            if (ConversionTarget != null)
            {
                var rights = await GetRightsAsync(ConversionTarget.Slug);
                ConversionAllowed = rights is { Create: true };
            }
        }

        if (Doc.SourceDocumentId.HasValue)
        {
            Source = await Db
                .AccDocuments.AsNoTracking()
                .FirstOrDefaultAsync(d =>
                    d.Id == Doc.SourceDocumentId.Value && d.CompanyId == company
                );
        }

        Derived = await Db
            .AccDocuments.AsNoTracking()
            .Where(d => d.SourceDocumentId == Doc.Id && d.CompanyId == company)
            .OrderBy(d => d.Id)
            .ToListAsync();
    }

    private void FillInputFromDocument()
    {
        if (Doc == null)
        {
            Input = new DocumentInput
            {
                IssueDate = DateTime.Today,
                Currency = "MYR",
                Lines = new List<LineInput> { new() },
            };
            return;
        }

        Input = new DocumentInput
        {
            ContactId = Doc.ContactId,
            IssueDate = Doc.IssueDate,
            DueDate = Doc.DueDate,
            ReferenceNo = Doc.ReferenceNo,
            Currency = Doc.Currency,
            Notes = Doc.Notes,
            Terms = Doc.Terms,
            RowVersion = Doc.RowVersion == null ? null : Convert.ToBase64String(Doc.RowVersion),
            Lines = Doc
                .Lines.OrderBy(l => l.LineNumber)
                .Select(l => new LineInput
                {
                    Description = l.Description,
                    Quantity = l.Quantity,
                    Unit = l.Unit,
                    UnitPrice = l.UnitPrice,
                    DiscountPercent = l.DiscountPercent,
                    TaxPercent = l.TaxPercent,
                    SourceLineId = l.SourceLineId,
                    ItemId = l.ItemId,
                })
                .ToList(),
        };

        if (Input.Lines.Count == 0)
            Input.Lines.Add(new LineInput());
    }

    public async Task<IActionResult> OnGetAsync()
    {
        var result = await PrepareAsync();
        if (result != null)
            return result;

        FillInputFromDocument();
        await BuildViewAsync();
        return Page();
    }

    // =========================================================
    // AUTOMATED GRN & DO
    // =========================================================

    private async Task<string> AutoStockAsync(AccDocument doc)
    {
        var kind = doc.DocType == "SINV" ? "DO" : "GRN";
        var noun = kind == "DO" ? "delivery order" : "goods received note";
        var verb = kind == "DO" ? "deducted" : "added";

        var rights = await GetRightsAsync(
            kind == "DO" ? "acc-delivery-orders" : "acc-goods-received"
        );
        if (rights is not { Create: true })
            return $" Stock was not updated: you cannot create a {noun}. Someone with access must do it.";

        var blocker = await StockBlockerAsync(doc, kind);
        if (blocker != null)
            return $" Stock was already handled on {blocker}, so no new {noun} was created.";

        var ids = doc
            .Lines.Where(l => l.ItemId != null)
            .Select(l => l.ItemId!.Value)
            .Distinct()
            .ToList();
        var items = await Db
            .AccItems.AsNoTracking()
            .Where(i =>
                i.CompanyId == CompanyId && ids.Contains(i.Id) && i.IsActive && i.TracksStock
            )
            .ToDictionaryAsync(i => i.Id);

        var lines = doc
            .Lines.Where(l => l.ItemId != null && items.ContainsKey(l.ItemId.Value))
            .OrderBy(l => l.LineNumber)
            .ToList();

        if (lines.Count == 0)
            return $" Stock was not updated because no line is linked to a stock item. Pick the item on each line, or create the {noun} by hand.";

        var sd = new AccStockDocument
        {
            CompanyId = CompanyId,
            Kind = kind,
            ContactId = doc.ContactId,
            SourceDocumentId = doc.Id,
            DocDate = DateTime.Today,
            DeliveryAddress = kind == "DO" ? doc.Contact?.Address : null,
            Status = "Draft",
            Notes = $"Created automatically from {doc.DocNo}",
            CreatedBy = CurrentUserName,
        };

        var n = 0;
        foreach (var l in lines)
            sd.Lines.Add(
                new AccStockDocumentLine
                {
                    LineNumber = ++n,
                    ItemId = l.ItemId!.Value,
                    SourceLineId = l.Id,
                    Description = l.Description,
                    Quantity = l.Quantity,
                    Unit = l.Unit ?? items[l.ItemId.Value].Unit,
                }
            );

        sd.DocNo = await NextDocumentNumberAsync(kind, sd.DocDate);
        Db.AccStockDocuments.Add(sd);
        await Db.SaveChangesAsync();

        var skipped = doc.Lines.Count - lines.Count;
        var skipNote =
            skipped > 0 ? $" {skipped} line(s) have no stock item and were left out." : "";

        if (lines.Any(l => items[l.ItemId!.Value].TracksSerial))
            return $" Draft {noun} {sd.DocNo} created. Open it, enter the serial numbers and confirm to have stock {verb}.{skipNote}";

        var errors = await _stock.PostAsync(CompanyId, sd.Id, CurrentUserName);
        return errors.Count == 0
            ? $" {char.ToUpper(noun[0])}{noun[1..]} {sd.DocNo} confirmed: stock {verb}.{skipNote}"
            : $" Draft {noun} {sd.DocNo} created but stock was NOT updated: {string.Join(" ", errors)}";
    }

    // =========================================================
    // SAVE (create or edit)
    // =========================================================

    public async Task<IActionResult> OnPostSaveAsync()
    {
        var result = await PrepareAsync();
        if (result != null)
            return result;

        var creating = Doc == null;
        if (!creating)
        {
            if (!CanEdit)
                return Forbid();
            if (!AccountingWorkflow.IsEditable(Doc!))
                return Fail(Loc.T("This document can no longer be edited."), Doc!.Id);
        }

        var supplierSide = Info.ContactIsSupplier;
        var contact = await Db.AccContacts.FirstOrDefaultAsync(c =>
            c.Id == Input.ContactId
            && c.CompanyId == CompanyId
            && (supplierSide ? c.IsSupplier : c.IsCustomer)
        );

        if (contact == null)
            ModelState.AddModelError(
                "Input.ContactId",
                Info.ContactIsSupplier ? Loc.T("Choose a supplier from the list.") : Loc.T("Choose a customer from the list.")
            );
        else if (!contact.IsActive && (creating || Doc!.ContactId != contact.Id))
            ModelState.AddModelError(
                "Input.ContactId",
                Info.ContactIsSupplier
                    ? Loc.T("{0} is inactive. Reactivate it or choose another supplier.", contact.Name)
                    : Loc.T("{0} is inactive. Reactivate it or choose another customer.", contact.Name)
            );

        if (Input.IssueDate.Year < 2000 || Input.IssueDate.Year > 2100)
            ModelState.AddModelError(
                "Input.IssueDate",
                Loc.T("Enter a valid {0}.", Loc.T(Info.DateLabel).ToLower())
            );

        if (Input.DueDate.HasValue && Input.DueDate.Value.Date < Input.IssueDate.Date)
            ModelState.AddModelError(
                "Input.DueDate",
                Loc.T("{0} cannot be earlier than the {1}.", Loc.T(Info.DueLabel), Loc.T(Info.DateLabel).ToLower())
            );

        var currency = (Input.Currency ?? "MYR").Trim().ToUpperInvariant();
        if (!Regex.IsMatch(currency, "^[A-Z]{3}$"))
            ModelState.AddModelError(
                "Input.Currency",
                Loc.T("Use a 3-letter currency code, for example MYR.")
            );

        var lines = BuildLines();

        var postedItemIds = lines
            .Where(l => l.ItemId != null)
            .Select(l => l.ItemId!.Value)
            .Distinct()
            .ToList();
        if (postedItemIds.Count > 0)
        {
            var valid = (
                await Db
                    .AccItems.AsNoTracking()
                    .Where(i => i.CompanyId == CompanyId && postedItemIds.Contains(i.Id))
                    .Select(i => i.Id)
                    .ToListAsync()
            ).ToHashSet();
            foreach (var l in lines.Where(l => l.ItemId != null && !valid.Contains(l.ItemId.Value)))
                l.ItemId = null;
        }

        await ValidateSourceLinesAsync(lines, creating ? 0 : Doc!.Id);

        if (!ModelState.IsValid)
        {
            await BuildViewAsync();
            return Page();
        }

        var now = DateTime.UtcNow;
        AccDocument doc;
        string historyAction;

        if (creating)
        {
            doc = new AccDocument
            {
                CompanyId = CompanyId,
                DocType = Info.Code,
                Status = "Draft",
                CreatedBy = CurrentUserName,
                CreatedAt = now,
            };
            Db.AccDocuments.Add(doc);
            historyAction = "Created";
        }
        else
        {
            doc = Doc!;
            doc.UpdatedBy = CurrentUserName;
            doc.UpdatedAt = now;
            historyAction = "Edited";

            if (!string.IsNullOrEmpty(Input.RowVersion))
            {
                try
                {
                    // Detects someone else saving the same document first.
                    Db.Entry(doc).Property(d => d.RowVersion).OriginalValue =
                        Convert.FromBase64String(Input.RowVersion);
                }
                catch (FormatException) { }
            }

            // The lines are replaced as a whole.
            Db.AccDocumentLines.RemoveRange(doc.Lines.ToList());
            doc.Lines.Clear();
        }

        doc.ContactId = contact!.Id;
        doc.IssueDate = Input.IssueDate.Date;
        doc.DueDate = Input.DueDate?.Date;
        doc.ReferenceNo = Clean(Input.ReferenceNo, 100);
        doc.Currency = currency;
        doc.Notes = Clean(Input.Notes, 1000);
        doc.Terms = Clean(Input.Terms, 1000);

        // Bills and invoices fall due after the contact's payment terms unless a date is given.
        if (Info.IsPayable && !doc.DueDate.HasValue)
            doc.DueDate = doc.IssueDate.AddDays(contact.PaymentTermsDays);

        foreach (var line in lines)
            doc.Lines.Add(line);

        AccountingWorkflow.CalculateTotals(doc);

        if (creating)
            doc.DocNo = await NextDocumentNumberAsync(Info.Code, doc.IssueDate);

        AddHistory(doc, historyAction, null, doc.Status, null);

        try
        {
            await Db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Fail(
                Loc.T("Someone else changed this document while you were editing. Reload it and try again."),
                doc.Id
            );
        }

        IsSuccess = true;
        Message = creating ? Loc.T("{0} {1} created.", Loc.T(Info.Label), doc.DocNo) : Loc.T("{0} saved.", doc.DocNo);
        return RedirectToPage(new { id = doc.Id });
    }

    private List<AccDocumentLine> BuildLines()
    {
        var result = new List<AccDocumentLine>();
        var number = 0;
        var inputs = Input.Lines ?? new List<LineInput>();

        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var description = input.Description?.Trim() ?? string.Empty;
            var label = Loc.T("Line {0}", i + 1);

            // A row left empty is simply ignored.
            if (description.Length == 0 && input.UnitPrice == 0m)
                continue;

            if (description.Length == 0)
            {
                ModelState.AddModelError("Input.Lines", Loc.T("{0}: enter a description.", label));
                continue;
            }

            if (description.Length > 500)
                ModelState.AddModelError(
                    "Input.Lines",
                    Loc.T("{0}: the description is too long (500 characters at most).", label)
                );

            if (input.Quantity <= 0m || input.Quantity > 1_000_000m)
                ModelState.AddModelError(
                    "Input.Lines",
                    Loc.T("{0}: quantity must be more than 0 and at most 1,000,000.", label)
                );

            if (input.UnitPrice < 0m || input.UnitPrice > 1_000_000_000m)
                ModelState.AddModelError(
                    "Input.Lines",
                    Loc.T("{0}: unit price must be between 0 and 1,000,000,000.", label)
                );

            if (input.DiscountPercent < 0m || input.DiscountPercent > 100m)
                ModelState.AddModelError(
                    "Input.Lines",
                    Loc.T("{0}: discount must be between 0 and 100%.", label)
                );

            if (input.TaxPercent < 0m || input.TaxPercent > 100m)
                ModelState.AddModelError(
                    "Input.Lines",
                    Loc.T("{0}: tax must be between 0 and 100%.", label)
                );

            result.Add(
                new AccDocumentLine
                {
                    LineNumber = ++number,
                    Description = description.Length > 500 ? description[..500] : description,
                    Quantity = Math.Round(input.Quantity, 4, MidpointRounding.AwayFromZero),
                    Unit = Clean(input.Unit, 20),
                    UnitPrice = Math.Round(input.UnitPrice, 4, MidpointRounding.AwayFromZero),
                    DiscountPercent = Math.Round(
                        input.DiscountPercent,
                        2,
                        MidpointRounding.AwayFromZero
                    ),
                    SourceLineId = input.SourceLineId,
                    ItemId = input.ItemId,
                    TaxPercent = Math.Round(input.TaxPercent, 2, MidpointRounding.AwayFromZero),
                }
            );
        }

        if (result.Count == 0 && ModelState.IsValid)
            ModelState.AddModelError("Input.Lines", Loc.T("Add at least one line."));

        return result;
    }

    // =========================================================
    // STATUS CHANGES
    // =========================================================

    public async Task<IActionResult> OnPostTransitionAsync(string action, string? note)
    {
        var result = await PrepareAsync();
        if (result != null)
            return result;
        if (Doc == null)
            return NotFound();

        var transition = AccountingWorkflow.FindTransition(Doc.DocType, action);
        if (
            transition == null
            || !AccountingWorkflow.AvailableTransitions(Doc).Any(t => t.Action == transition.Action)
        )
            return Fail(Loc.T("That action is not available for the document's current status."), Doc.Id);

        if (transition.NeedsApprove ? !CanApprove : !CanEdit)
            return Forbid();

        var needsPrice = Info.IsPayable || Doc.DocType == AccDocTypes.SupplierQuote;
        if (
            transition.Action is "issue" or "post" or "confirm"
            && (Doc.Lines.Count == 0 || (needsPrice && Doc.Total <= 0m))
        )
            return Fail(
                needsPrice
                    ? Loc.T("Add at least one priced line first. The total must be more than zero.")
                    : Loc.T("Add at least one line before issuing."),
                Doc.Id
            );

        var from = Doc.Status;
        Doc.Status = transition.To;
        Doc.UpdatedBy = CurrentUserName;
        Doc.UpdatedAt = DateTime.UtcNow;
        AddHistory(Doc, transition.Label, from, transition.To, Clean(note, 500));

        if (transition.Action == "cancel")
            await ReleaseSourceAsync(Doc);

        if (!await TrySaveAsync())
            return Fail(Loc.T("Someone else changed this document. Reload it and try again."), Doc.Id);

        IsSuccess = true;
        Message =
            Loc.T("{0}: {1} done. Status is now {2}.", Doc.DocNo, Loc.T(transition.Label).ToLower(), Loc.T(AccountingWorkflow.StatusLabel(Doc.Status)));
        return RedirectToPage(new { id = Doc.Id });
        
        if (Doc.DocType == AccDocTypes.PurchaseOrder && transition.Action == "receive")
            Message += " To add the goods to stock, use “Record goods received” in the panel.";
        if (Doc.DocType == AccDocTypes.SalesOrder && transition.Action == "confirm")
            Message +=
                " To deliver goods and take them out of stock, use “Create delivery order” in the panel.";

        var docId = Doc.Id;

        if (
            (Doc.DocType == "SINV" && transition.Action == "issue")
            || (Doc.DocType == "VBILL" && transition.Action == "post")
        )
        {
            try
            {
                Message += await AutoStockAsync(Doc);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Automatic stock document failed for {DocNo}", Doc.DocNo);
                Message +=
                    " The document is saved, but its stock document could not be created automatically. Create it from the stock panel.";
            }
        }

        return RedirectToPage(new { id = docId });
    }

    // =========================================================
    // CREATE THE NEXT DOCUMENT IN THE CHAIN
    // =========================================================

    public async Task<IActionResult> OnPostConvertAsync(string? reference)
    {
        var result = await PrepareAsync();
        if (result != null)
            return result;
        if (Doc == null)
            return NotFound();

        var conversion = AccountingWorkflow.FindConversion(Doc.DocType);
        if (conversion == null || !conversion.FromStatuses.Contains(Doc.Status))
            return Fail(Loc.T("This document is not ready to be converted."), Doc.Id);

        var target = AccDocTypes.Find(conversion.ToType)!;
        var targetRights = await GetRightsAsync(target.Slug);
        if (targetRights is not { Create: true })
            return Fail(
                Loc.T("You do not have permission to create a {0}.", Loc.T(target.Label).ToLower()),
                Doc.Id
            );

        var enteredReference = Clean(reference, 100);
        if (conversion.ReferencePrompt != null && enteredReference == null)
            return Fail(Loc.T("Enter the {0}.", Loc.T(conversion.ReferencePrompt).ToLower()), Doc.Id);

        // The next document can only be raised once.
        var alreadyConverted = await Db.AccDocuments.AnyAsync(d =>
            d.SourceDocumentId == Doc.Id
            && d.CompanyId == CompanyId
            && d.DocType == target.Code
            && d.Status != "Cancelled"
        );
        if (alreadyConverted)
            return Fail(Loc.T("A document has already been created from this one."), Doc.Id);

        var contact = Doc.Contact ?? await Db.AccContacts.FirstAsync(c => c.Id == Doc.ContactId);
        var today = DateTime.Today;

        var next = new AccDocument
        {
            CompanyId = CompanyId,
            DocType = target.Code,
            ContactId = Doc.ContactId,
            Status = "Draft",
            IssueDate = today,
            DueDate = target.IsPayable ? today.AddDays(contact.PaymentTermsDays) : null,
            ReferenceNo =
                enteredReference ?? (Doc.DocType == AccDocTypes.Rfq ? null : Doc.ReferenceNo),
            Currency = Doc.Currency,
            SourceDocumentId = Doc.Id,
            Notes = Doc.Notes,
            Terms = Doc.Terms,
            CreatedBy = CurrentUserName,
            CreatedAt = DateTime.UtcNow,
        };

        foreach (var line in Doc.Lines.OrderBy(l => l.LineNumber))
        {
            next.Lines.Add(
                new AccDocumentLine
                {
                    LineNumber = line.LineNumber,
                    Description = line.Description,
                    Quantity = line.Quantity,
                    Unit = line.Unit,
                    UnitPrice = line.UnitPrice,
                    DiscountPercent = line.DiscountPercent,
                    TaxPercent = line.TaxPercent,
                    ItemId = line.ItemId,
                }
            );
        }

        AccountingWorkflow.CalculateTotals(next);
        next.DocNo = await NextDocumentNumberAsync(target.Code, next.IssueDate);
        Db.AccDocuments.Add(next);

        var from = Doc.Status;
        Doc.Status = conversion.SourceStatusAfter;
        Doc.UpdatedBy = CurrentUserName;
        Doc.UpdatedAt = DateTime.UtcNow;

        AddHistory(Doc, $"{conversion.ButtonLabel}: {next.DocNo}", from, Doc.Status, null);
        AddHistory(next, $"Created from {Info.Label.ToLower()} {Doc.DocNo}", null, "Draft", null);

        if (!await TrySaveAsync())
            return Fail(Loc.T("Someone else changed this document. Reload it and try again."), Doc.Id);

        IsSuccess = true;
        Message =
            Loc.T("{0} {1} created from {2}. Review it, then issue it.", Loc.T(target.Label), next.DocNo, Doc.DocNo);
        return RedirectToPage(new { id = next.Id });
    }

    // =========================================================
    // PAYMENTS (purchase invoices and sales invoices)
    // =========================================================

    public async Task<IActionResult> OnPostAddPaymentAsync(
        decimal amount,
        DateTime paymentDate,
        string? method,
        string? reference,
        string? notes
    )
    {
        var result = await PrepareAsync();
        if (result != null)
            return result;
        if (Doc == null)
            return NotFound();
        if (!CanEdit)
            return Forbid();

        if (!Info.IsPayable || Doc.Status is not ("Posted" or "Issued" or "PartiallyPaid"))
            return Fail(
                Loc.T("Payments can only be recorded against a posted bill or an issued invoice."),
                Doc.Id
            );

        amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero);

        if (amount <= 0m)
            return Fail(Loc.T("Enter a payment amount above zero."), Doc.Id);

        if (amount > Doc.Balance)
            return Fail(
                Loc.T("The payment is more than the balance of {0} {1}.", Doc.Currency, Doc.Balance.ToString("N2")),
                Doc.Id
            );

        if (paymentDate.Year < 2000 || paymentDate.Year > 2100)
            return Fail(Loc.T("Enter a valid payment date."), Doc.Id);

        var payMethod = Clean(method, 30) ?? "Bank transfer";

        Doc.Payments.Add(
            new AccPayment
            {
                CompanyId = CompanyId,
                PaymentDate = paymentDate.Date,
                Amount = amount,
                Method = payMethod,
                Reference = Clean(reference, 100),
                Notes = Clean(notes, 300),
                CreatedBy = CurrentUserName,
                CreatedAt = DateTime.UtcNow,
            }
        );

        var from = Doc.Status;
        Doc.AmountPaid += amount;
        Doc.Status = AccountingWorkflow.StatusForPayment(Info, Doc.Total, Doc.AmountPaid);
        Doc.UpdatedBy = CurrentUserName;
        Doc.UpdatedAt = DateTime.UtcNow;
        AddHistory(
            Doc,
            $"Payment recorded: {Doc.Currency} {amount:N2} ({payMethod})",
            from,
            Doc.Status,
            Clean(reference, 100)
        );

        if (!await TrySaveAsync())
            return Fail(Loc.T("Someone else changed this document. Reload it and try again."), Doc.Id);

        IsSuccess = true;
        Message =
            Doc.Status == "Paid"
                ? Loc.T("Payment recorded. {0} is now fully paid.", Doc.DocNo)
                : Loc.T("Payment of {0} {1} recorded. Balance {0} {2}.", Doc.Currency, amount.ToString("N2"), Doc.Balance.ToString("N2"));
        return RedirectToPage(new { id = Doc.Id });
    }

    public async Task<IActionResult> OnPostDeletePaymentAsync(long paymentId)
    {
        var result = await PrepareAsync();
        if (result != null)
            return result;
        if (Doc == null)
            return NotFound();
        if (!CanDelete)
            return Forbid();

        var payment = Doc.Payments.FirstOrDefault(p => p.Id == paymentId);
        if (payment == null || Doc.Status == "Cancelled")
            return Fail(Loc.T("That payment could not be removed."), Doc.Id);

        var from = Doc.Status;
        Doc.AmountPaid = Math.Max(0m, Doc.AmountPaid - payment.Amount);
        Db.AccPayments.Remove(payment);
        Doc.Payments.Remove(payment);
        Doc.Status = AccountingWorkflow.StatusForPayment(Info, Doc.Total, Doc.AmountPaid);
        Doc.UpdatedBy = CurrentUserName;
        Doc.UpdatedAt = DateTime.UtcNow;
        AddHistory(
            Doc,
            $"Payment removed: {Doc.Currency} {payment.Amount:N2}",
            from,
            Doc.Status,
            null
        );

        if (!await TrySaveAsync())
            return Fail(Loc.T("Someone else changed this document. Reload it and try again."), Doc.Id);

        IsSuccess = true;
        Message = Loc.T("Payment removed.");
        return RedirectToPage(new { id = Doc.Id });
    }

    // =========================================================
    // DELETE (drafts only)
    // =========================================================

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        var result = await PrepareAsync();
        if (result != null)
            return result;
        if (Doc == null)
            return NotFound();
        if (!CanDelete)
            return Forbid();

        if (Doc.Status != "Draft")
            return Fail(Loc.T("Only a draft can be deleted. Cancel the document instead."), Doc.Id);

        var hasChildren = await Db.AccDocuments.AnyAsync(d => d.SourceDocumentId == Doc.Id);
        if (hasChildren)
            return Fail(
                Loc.T("Other documents were created from this one, so it cannot be deleted."),
                Doc.Id
            );

        var number = Doc.DocNo;

        await ReleaseSourceAsync(Doc);
        Db.AccDocuments.Remove(Doc);
        await Db.SaveChangesAsync();

        IsSuccess = true;
        Message = Loc.T("{0} deleted.", number);
        return RedirectToPage(ListPage, new { type = Info.Code });
    }

    // =========================================================
    // CANCEL POs FREES QUOTATION, CANCEL QUOTATION FREES RFQ
    // =========================================================

    private async Task ReleaseSourceAsync(AccDocument child)
    {
        if (child.SourceDocumentId == null)
            return;

        var (parentType, usedStatus, backStatus) = child.DocType switch
        {
            AccDocTypes.PurchaseOrder => (AccDocTypes.SupplierQuote, "Converted", "Received"),
            AccDocTypes.SupplierQuote => (AccDocTypes.Rfq, "Quoted", "Sent"),
            _ => ((string?)null, "", ""),
        };
        if (parentType == null)
            return;

        var parent = await Db.AccDocuments.FirstOrDefaultAsync(d =>
            d.Id == child.SourceDocumentId && d.CompanyId == CompanyId && d.DocType == parentType
        );
        if (parent == null || parent.Status != usedStatus)
            return;

        var stillLinked = await Db.AccDocuments.AnyAsync(d =>
            d.SourceDocumentId == parent.Id
            && d.DocType == child.DocType
            && d.Id != child.Id
            && d.Status != "Cancelled"
        );
        if (stillLinked)
            return;

        parent.Status = backStatus;
        parent.UpdatedBy = CurrentUserName;
        parent.UpdatedAt = DateTime.UtcNow;
        AddHistory(parent, $"{child.DocNo} gone: available again", usedStatus, backStatus, null);
    }

    // =========================================================
    // HELPERS
    // =========================================================

    private IActionResult Fail(string message, long? id)
    {
        IsSuccess = false;
        Message = message;
        return id.HasValue
            ? RedirectToPage(new { id })
            : RedirectToPage(ListPage, new { type = Info.Code });
    }

    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await Db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    /// <summary>Next number such as PO-2026-00007, handed out by a locking stored procedure.</summary>
    // =========================================================
    // POSTED FORM
    // =========================================================
    public async Task<IActionResult> OnGetPdfAsync()
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();

        var company = await Db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == CompanyId);
        var bytes = AccDocumentPdf.Build(Doc, Info, Doc.Contact, company);
        return File(bytes, "application/pdf", SafeName(Doc.DocNo) + ".pdf");
    }

    public async Task<IActionResult> OnPostEmailAsync(string? to, string? subject, string? body)
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();
        if (!CanEdit)
            return Forbid();

        if (Doc.DocType == AccDocTypes.SupplierQuote)
            return Fail(
                Loc.T("A supplier quotation is a received document and cannot be emailed."),
                Doc.Id
            );
        // A draft has not been approved or issued yet, so it must not leave the building.
        if (Doc.Status == "Cancelled" || (Doc.Status == "Draft" && Doc.DocType != AccDocTypes.Rfq))
            return Fail(
                Loc.T("Issue the document before emailing it. A draft or cancelled document cannot be sent."),
                Doc.Id
            );

        if (!System.Net.Mail.MailAddress.TryCreate(to?.Trim(), out var address))
            return Fail(Loc.T("Enter a valid email address."), Doc.Id);

        var cleanSubject = (subject ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        if (cleanSubject.Length == 0)
            cleanSubject = $"{Loc.T(Info.Label)} {Doc.DocNo}";
        if (cleanSubject.Length > 200)
            cleanSubject = cleanSubject[..200];

        var company = await Db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == CompanyId);
        var pdf = AccDocumentPdf.Build(Doc, Info, Doc.Contact, company);

        try
        {
            await _mail.SendAsync(
                address.Address,
                cleanSubject,
                Clean(body, 4000) ?? Loc.T("Please find attached {0} {1}.", Loc.T(Info.Label).ToLower(), Doc.DocNo),
                pdf,
                SafeName(Doc.DocNo) + ".pdf",
                CompanyId
            );
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not email document {DocNo}", Doc.DocNo);
            return Fail(
                Loc.T("The email could not be sent. Check the mail settings and try again."),
                Doc.Id
            );
        }

        var before = Doc.Status;
        if (Doc.DocType == AccDocTypes.Rfq && Doc.Status == "Draft")
            Doc.Status = "Sent";
        Doc.UpdatedBy = CurrentUserName;
        Doc.UpdatedAt = DateTime.UtcNow;
        AddHistory(Doc, "Emailed", before, Doc.Status, $"To {address.Address}");
        await Db.SaveChangesAsync();

        IsSuccess = true;
        Message = Loc.T("{0} emailed to {1}.", Doc.DocNo, address.Address);
        return RedirectToPage(new { id = Doc.Id });
    }

    public async Task<IActionResult> OnPostUploadFileAsync(
        Microsoft.AspNetCore.Http.IFormFile? upload
    )
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();
        if (!CanEdit)
            return Forbid();

        var (bytes, error) = await AccFileStore.ReadPdfAsync(upload);
        if (bytes == null)
            return Fail(error!, Doc.Id);

        var stored = await _files.SaveAsync(CompanyId, bytes);
        Doc.Files.Add(
            new AccDocumentFile
            {
                CompanyId = CompanyId,
                FileName = Path.GetFileName(upload!.FileName),
                StoredName = stored,
                SizeBytes = bytes.Length,
                UploadedBy = CurrentUserName,
            }
        );
        AddHistory(Doc, "File attached", Doc.Status, Doc.Status, Clean(upload.FileName, 200));

        try
        {
            await Db.SaveChangesAsync();
        }
        catch
        {
            _files.Delete(CompanyId, stored);
            throw;
        }

        IsSuccess = true;
        Message = Loc.T("PDF attached.");
        return RedirectToPage(new { id = Doc.Id });
    }

    public async Task<IActionResult> OnGetFileAsync(long fileId)
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        var file = Doc?.Files.FirstOrDefault(f => f.Id == fileId);
        if (file == null)
            return NotFound();

        var path = _files.PathOf(CompanyId, file.StoredName);
        return System.IO.File.Exists(path)
            ? PhysicalFile(path, "application/pdf", file.FileName)
            : Fail(Loc.T("The stored file is missing."), Doc!.Id);
    }

    // A line may only point at a line of the document this one was created from, and the
    // quantities taken from it (across all non-cancelled documents of this type) cannot pass its quantity.
    private async Task ValidateSourceLinesAsync(List<AccDocumentLine> lines, long selfId)
    {
        var linked = lines.Where(l => l.SourceLineId != null).ToList();
        if (linked.Count == 0)
            return;

        var sourceDocId = Doc?.SourceDocumentId;
        var ids = linked.Select(l => l.SourceLineId!.Value).ToList();

        var src = await Db
            .AccDocumentLines.AsNoTracking()
            .Where(l => ids.Contains(l.Id) && l.DocumentId == sourceDocId)
            .ToDictionaryAsync(l => l.Id);

        var taken = await Db
            .AccDocumentLines.AsNoTracking()
            .Where(l =>
                l.SourceLineId != null
                && ids.Contains(l.SourceLineId.Value)
                && Db.AccDocuments.Any(d =>
                    d.Id == l.DocumentId
                    && d.DocType == Info.Code
                    && d.Status != "Cancelled"
                    && d.Id != selfId
                )
            )
            .GroupBy(l => l.SourceLineId!.Value)
            .Select(g => new { g.Key, Q = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Q);

        foreach (var l in linked)
        {
            if (!src.TryGetValue(l.SourceLineId!.Value, out var s))
            {
                l.SourceLineId = null;
                continue;
            }
            taken.TryGetValue(s.Id, out var others);
            if (others + l.Quantity > s.Quantity)
                ModelState.AddModelError(
                    "Input.Lines",
                    Loc.T("“{0}”: {1} here plus {2} already on other documents is more than the {3} on the source.", l.Description, l.Quantity.ToString("0.####"), others.ToString("0.####"), s.Quantity.ToString("0.####"))
                );
        }
    }

    public async Task<IActionResult> OnPostDeleteFileAsync(long fileId)
    {
        var r = await PrepareAsync();
        if (r != null)
            return r;
        if (Doc == null)
            return NotFound();
        if (!CanDelete)
            return Forbid();

        var file = Doc.Files.FirstOrDefault(f => f.Id == fileId);
        if (file == null)
            return Fail(Loc.T("That file could not be found."), Doc.Id);

        Db.AccDocumentFiles.Remove(file);
        Doc.Files.Remove(file);
        AddHistory(Doc, "File removed", Doc.Status, Doc.Status, Clean(file.FileName, 200));
        await Db.SaveChangesAsync();
        _files.Delete(CompanyId, file.StoredName);

        IsSuccess = true;
        Message = Loc.T("File removed.");
        return RedirectToPage(new { id = Doc.Id });
    }

    private static string SafeName(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s, @"[^\w\-]", "_");

    public class DocumentInput
    {
        public long ContactId { get; set; }
        public DateTime IssueDate { get; set; } = DateTime.Today;
        public DateTime? DueDate { get; set; }
        public string? ReferenceNo { get; set; }
        public string? Currency { get; set; } = "MYR";
        public string? Notes { get; set; }
        public string? Terms { get; set; }

        /// <summary>The row version the form was loaded with, to catch two people editing at once.</summary>
        public string? RowVersion { get; set; }

        public List<LineInput> Lines { get; set; } = new();
    }

    public class LineInput
    {
        public string? Description { get; set; }
        public decimal Quantity { get; set; } = 1m;
        public string? Unit { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal DiscountPercent { get; set; }
        public decimal TaxPercent { get; set; }
        public long? SourceLineId { get; set; }
        public long? ItemId { get; set; }
    }
}
