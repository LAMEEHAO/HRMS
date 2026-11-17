using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Accounting;

[Authorize]
public class GenerateInvoiceModel : AccountingPageModel
{
    private static readonly AccDocTypeInfo InvInfo = AccDocTypes.Find("SINV")!;

    public GenerateInvoiceModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation) { }

    [BindProperty(SupportsGet = true)]
    public long? CustomerId { get; set; }

    [BindProperty(SupportsGet = true)]
    public long? OrderId { get; set; }

    [BindProperty]
    public CreateInput Input { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public List<AccContact> Customers { get; private set; } = new();
    public AccContact? Customer { get; private set; }
    public List<(AccDocument Order, decimal Remaining)> Orders { get; private set; } = new();
    public AccDocument? Order { get; private set; }
    public Dictionary<long, decimal> Invoiced { get; private set; } = new();

    private async Task<Dictionary<long, decimal>> InvoicedAsync(List<long> poLineIds) =>
        await Db
            .AccDocumentLines.AsNoTracking()
            .Where(l =>
                l.SourceLineId != null
                && poLineIds.Contains(l.SourceLineId.Value)
                && Db.AccDocuments.Any(d =>
                    d.Id == l.DocumentId && d.DocType == "SINV" && d.Status != "Cancelled"
                )
            )
            .GroupBy(l => l.SourceLineId!.Value)
            .Select(g => new { g.Key, Q = g.Sum(x => x.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Q);

    private async Task LoadAsync()
    {
        var company = CompanyId;
        Customers = await Db
            .AccContacts.AsNoTracking()
            .Where(c => c.CompanyId == company && c.IsCustomer && c.IsActive)
            .OrderBy(c => c.Name)
            .ToListAsync();

        Customer = CustomerId.HasValue
            ? Customers.FirstOrDefault(c => c.Id == CustomerId.Value)
            : null;
        if (Customer == null)
            return;

        var allowed = AccountingWorkflow.FindConversion("SORDER")?.FromStatuses.ToArray();
        var query = Db
            .AccDocuments.AsNoTracking()
            .Include(d => d.Lines)
            .Where(d =>
                d.CompanyId == company && d.DocType == "SORDER" && d.ContactId == Customer.Id
            );
        if (allowed is { Length: > 0 })
            query = query.Where(d => allowed.Contains(d.Status));
        var orders = await query.OrderByDescending(d => d.IssueDate).Take(200).ToListAsync();

        Invoiced = await InvoicedAsync(orders.SelectMany(o => o.Lines.Select(l => l.Id)).ToList());

        Orders = orders
            .Select(o =>
                (o, o.Lines.Sum(l => Math.Max(0m, l.Quantity - Invoiced.GetValueOrDefault(l.Id))))
            )
            .Where(x => x.Item2 > 0m) // only POs that still have something to invoice
            .ToList();

        if (OrderId.HasValue)
            Order = Orders.Select(x => x.Order).FirstOrDefault(o => o.Id == OrderId.Value);
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await ResolveAccessAsync(InvInfo.Slug) || !CanCreate)
            return Forbid();
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!await ResolveAccessAsync(InvInfo.Slug) || !CanCreate)
            return Forbid();

        IActionResult Back(string msg)
        {
            IsSuccess = false;
            Message = msg;
            return RedirectToPage(new { customerId = Input.CustomerId, orderId = Input.OrderId });
        }

        var customer = await Db.AccContacts.FirstOrDefaultAsync(c =>
            c.Id == Input.CustomerId && c.CompanyId == CompanyId && c.IsCustomer && c.IsActive
        );
        if (customer == null)
            return Back(Loc.T("Choose a customer from the list."));

        var order = await Db
            .AccDocuments.Include(d => d.Lines)
            .FirstOrDefaultAsync(d =>
                d.Id == Input.OrderId
                && d.CompanyId == CompanyId
                && d.DocType == "SORDER"
                && d.ContactId == customer.Id
            );
        if (order == null)
            return Back(Loc.T("Choose one of this customer's POs."));

        var conversion = AccountingWorkflow.FindConversion("SORDER");
        if (conversion != null && !conversion.FromStatuses.Contains(order.Status))
            return Back(Loc.T("This PO is not ready to be invoiced. Confirm it first."));

        var invoiced = await InvoicedAsync(order.Lines.Select(l => l.Id).ToList());

        var chosen = new List<(AccDocumentLine Line, decimal Qty)>();
        foreach (var pick in Input.Lines.Where(l => l.Include))
        {
            var line = order.Lines.FirstOrDefault(l => l.Id == pick.LineId);
            if (line == null)
                return Back(Loc.T("A selected item does not belong to this PO."));

            var remaining = line.Quantity - invoiced.GetValueOrDefault(line.Id);
            if (pick.Quantity <= 0m || pick.Quantity > remaining)
                return Back(
                    Loc.T("“{0}”: quantity must be above 0 and at most the {1} not yet invoiced.", line.Description, remaining.ToString("0.####"))
                );
            chosen.Add((line, Math.Round(pick.Quantity, 4, MidpointRounding.AwayFromZero)));
        }
        if (chosen.Count == 0)
            return Back(Loc.T("Select at least one item to invoice."));

        var today = DateTime.Today;
        var invoice = new AccDocument
        {
            CompanyId = CompanyId,
            DocType = "SINV",
            ContactId = customer.Id,
            Status = "Draft",
            IssueDate = today,
            DueDate = Input.DueDate?.Date ?? today.AddDays(customer.PaymentTermsDays),
            ReferenceNo = order.ReferenceNo ?? order.DocNo,
            Currency = order.Currency,
            SourceDocumentId = order.Id,
            Notes = Clean(Input.Notes, 1000),
            Terms = Clean(Input.Terms, 1000),
            CreatedBy = CurrentUserName,
            CreatedAt = DateTime.UtcNow,
        };
        if (invoice.DueDate < invoice.IssueDate)
            return Back(Loc.T("The due date cannot be before today."));

        var n = 0;
        foreach (var (line, qty) in chosen)
            invoice.Lines.Add(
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
                    ItemId = line.ItemId,
                }
            );

        AccountingWorkflow.CalculateTotals(invoice);
        invoice.DocNo = await NextDocumentNumberAsync("SINV", invoice.IssueDate);
        Db.AccDocuments.Add(invoice);

        // Touching the PO means two people invoicing the same PO at once cannot both succeed.
        var fully = order.Lines.All(l =>
        {
            var take = chosen.Where(c => c.Line.Id == l.Id).Sum(c => c.Qty);
            return invoiced.GetValueOrDefault(l.Id) + take >= l.Quantity;
        });
        var from = order.Status;
        if (fully && conversion != null)
            order.Status = conversion.SourceStatusAfter;
        order.UpdatedBy = CurrentUserName;
        order.UpdatedAt = DateTime.UtcNow;

        AddHistory(
            order,
            $"Invoice {invoice.DocNo} created",
            from,
            order.Status,
            fully ? "Fully invoiced" : "Partly invoiced"
        );
        AddHistory(invoice, $"Created from customer PO {order.DocNo}", null, "Draft", null);

        try
        {
            await Db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Back(Loc.T("Someone else changed this PO at the same time. Check it and try again."));
        }

        IsSuccess = true;
        Message =
            Loc.T("Invoice {0} created. Review it, issue it, then download the PDF or email it.", invoice.DocNo);
        return RedirectToPage("./Document", new { id = invoice.Id });
    }

    public class CreateInput
    {
        public long CustomerId { get; set; }
        public long OrderId { get; set; }
        public DateTime? DueDate { get; set; }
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
