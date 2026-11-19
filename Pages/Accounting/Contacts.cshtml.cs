using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Accounting;

/// <summary>Suppliers (?kind=supplier) and customers (?kind=customer).</summary>
[Authorize]
public class ContactsModel : AccountingPageModel
{
    public const int PageSize = 15;
    private readonly AccContactImportService _import;

    public ContactsModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        AccContactImportService import,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation)
    {
        _import = import;
    }

    public ContactImportResult? ImportResult { get; private set; }

    [BindProperty(SupportsGet = true, Name = "kind")]
    public string? KindQuery { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool ShowInactive { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    /// <summary>Id of the contact being edited (?edit=12) or 0 to add (?mode=add).</summary>
    [BindProperty(SupportsGet = true, Name = "edit")]
    public long? EditId { get; set; }

    [BindProperty(SupportsGet = true, Name = "mode")]
    public string? Mode { get; set; }

    [BindProperty]
    public ContactInput Input { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public bool IsSupplierList =>
        !string.Equals(KindQuery, "customer", StringComparison.OrdinalIgnoreCase);

    public string KindLabel => IsSupplierList ? Loc.T("Supplier") : Loc.T("Customer");
    public string KindLabelPlural => IsSupplierList ? Loc.T("Suppliers") : Loc.T("Customers");
    public string ModuleSlug => IsSupplierList ? "acc-suppliers" : "acc-customers";
    public string KindQueryValue => IsSupplierList ? "supplier" : "customer";

    public List<AccContact> Contacts { get; private set; } = new();
    public int Total { get; private set; }
    public int ActiveCount { get; private set; }
    public int InactiveCount { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public bool PanelOpen { get; private set; }

    /// <summary>All money still owed to suppliers / by customers (every contact, not just this page).</summary>
    public decimal TotalOpen { get; private set; }

    /// <summary>Open balance per contact (payable documents that are posted but not fully paid).</summary>
    public Dictionary<long, decimal> OpenBalances { get; private set; } = new();

    private IQueryable<AccContact> Scope() =>
        Db
            .AccContacts.AsNoTracking()
            .Where(c => c.CompanyId == CompanyId && (IsSupplierList ? c.IsSupplier : c.IsCustomer));

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await ResolveAccessAsync(ModuleSlug))
            return Forbid();

        await LoadAsync();

        if (EditId.HasValue)
        {
            var existing = await Db
                .AccContacts.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == EditId.Value && c.CompanyId == CompanyId);

            if (existing != null && CanEdit)
            {
                Input = ContactInput.From(existing);
                PanelOpen = true;
            }
        }
        else if (string.Equals(Mode, "add", StringComparison.OrdinalIgnoreCase) && CanCreate)
        {
            Input = new ContactInput { PaymentTermsDays = 30 };
            PanelOpen = true;
        }

        return Page();
    }

    private async Task LoadAsync()
    {
        var all = Scope();
        ActiveCount = await all.CountAsync(c => c.IsActive);
        InactiveCount = await all.CountAsync(c => !c.IsActive);

        var query = all;
        if (!ShowInactive)
            query = query.Where(c => c.IsActive);

        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            query = query.Where(c =>
                c.Name.Contains(term)
                || (c.Code != null && c.Code.Contains(term))
                || (c.ContactPerson != null && c.ContactPerson.Contains(term))
                || (c.Email != null && c.Email.Contains(term))
            );

        Total = await query.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);

        Contacts = await query
            .OrderBy(c => c.Name)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();

        // Money still owed to a supplier / by a customer.
        var billType = IsSupplierList ? AccDocTypes.VendorBill : AccDocTypes.SalesInvoice;
        var ids = Contacts.Select(c => c.Id).ToList();
        var open = await Db
            .AccDocuments.AsNoTracking()
            .Where(d =>
                d.CompanyId == CompanyId
                && d.DocType == billType
                && ids.Contains(d.ContactId)
                && (d.Status == "Posted" || d.Status == "Issued" || d.Status == "PartiallyPaid")
            )
            .GroupBy(d => d.ContactId)
            .Select(g => new { g.Key, Balance = g.Sum(d => d.Total - d.AmountPaid) })
            .ToListAsync();

        OpenBalances = open.ToDictionary(x => x.Key, x => x.Balance);

        TotalOpen =
            await Db
                .AccDocuments.AsNoTracking()
                .Where(d =>
                    d.CompanyId == CompanyId
                    && d.DocType == billType
                    && (d.Status == "Posted" || d.Status == "Issued" || d.Status == "PartiallyPaid")
                )
                .SumAsync(d => (decimal?)(d.Total - d.AmountPaid))
            ?? 0m;
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!await ResolveAccessAsync(ModuleSlug))
            return Forbid();

        var creating = Input.Id == 0;
        if (creating ? !CanCreate : !CanEdit)
            return Forbid();

        var name = Input.Name?.Trim() ?? string.Empty;
        var code = string.IsNullOrWhiteSpace(Input.Code) ? null : Input.Code.Trim();

        if (code != null)
        {
            var codeTaken = await Db.AccContacts.AnyAsync(c =>
                c.CompanyId == CompanyId && c.Id != Input.Id && c.Code == code
            );
            if (codeTaken)
                ModelState.AddModelError("Input.Code", Loc.T("The code '{0}' is already used.", code));
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync();
            PanelOpen = true;
            return Page();
        }

        AccContact contact;
        if (creating)
        {
            contact = new AccContact
            {
                CompanyId = CompanyId,
                CreatedBy = CurrentUserName,
                CreatedAt = DateTime.UtcNow,
                // A new supplier is a supplier; a new customer is a customer. It can be both.
                IsSupplier = IsSupplierList,
                IsCustomer = !IsSupplierList,
            };
            Db.AccContacts.Add(contact);
        }
        else
        {
            var existing = await Db.AccContacts.FirstOrDefaultAsync(c =>
                c.Id == Input.Id && c.CompanyId == CompanyId
            );
            if (existing == null)
                return NotFound();

            contact = existing;
            contact.UpdatedBy = CurrentUserName;
            contact.UpdatedAt = DateTime.UtcNow;
        }

        contact.Code = code;
        contact.Name = name;
        contact.ContactPerson = Clean(Input.ContactPerson);
        contact.Email = Clean(Input.Email);
        contact.Phone = Clean(Input.Phone);
        contact.Address = Clean(Input.Address);
        contact.TaxNo = Clean(Input.TaxNo);
        contact.PaymentTermsDays = Input.PaymentTermsDays;

        // "Also a customer / supplier" lets one company appear on both sides.
        if (IsSupplierList)
            contact.IsCustomer = Input.AlsoOtherSide;
        else
            contact.IsSupplier = Input.AlsoOtherSide;

        await Db.SaveChangesAsync();

        IsSuccess = true;
        Message = creating
            ? (IsSupplierList ? Loc.T("Supplier '{0}' added.", name) : Loc.T("Customer '{0}' added.", name))
            : (IsSupplierList ? Loc.T("Supplier '{0}' updated.", name) : Loc.T("Customer '{0}' updated.", name));

        return RedirectToPage(
            new
            {
                kind = KindQueryValue,
                Search,
                ShowInactive,
                PageNumber,
            }
        );
    }

    public async Task<IActionResult> OnPostToggleAsync(long id)
    {
        if (!await ResolveAccessAsync(ModuleSlug))
            return Forbid();
        if (!CanEdit)
            return Forbid();

        var contact = await Db.AccContacts.FirstOrDefaultAsync(c =>
            c.Id == id && c.CompanyId == CompanyId
        );
        if (contact == null)
            return NotFound();

        contact.IsActive = !contact.IsActive;
        contact.UpdatedBy = CurrentUserName;
        contact.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();

        IsSuccess = true;
        Message = contact.IsActive
            ? Loc.T("'{0}' reactivated.", contact.Name)
            : Loc.T("'{0}' deactivated. Existing documents are kept.", contact.Name);

        return RedirectToPage(
            new
            {
                kind = KindQueryValue,
                Search,
                ShowInactive,
                PageNumber,
            }
        );
    }

    public async Task<IActionResult> OnGetTemplateAsync()
    {
        if (!await ResolveAccessAsync(ModuleSlug))
            return Forbid();
        if (!CanCreate)
            return Forbid();

        return File(
            AccContactImportService.BuildTemplate(IsSupplierList),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"{KindQueryValue}-import-template.xlsx"
        );
    }

    public async Task<IActionResult> OnPostImportAsync(
        Microsoft.AspNetCore.Http.IFormFile? file,
        bool checkOnly
    )
    {
        if (!await ResolveAccessAsync(ModuleSlug))
            return Forbid();
        if (!CanCreate || !CanEdit)
            return Forbid(); // an import can also update existing rows

        string? error = null;
        if (file == null || file.Length == 0)
            error = Loc.T("Choose an Excel (.xlsx) file.");
        else if (file.Length > 5 * 1024 * 1024)
            error = Loc.T("The file is larger than 5 MB.");
        else if (
            !string.Equals(
                Path.GetExtension(file.FileName),
                ".xlsx",
                StringComparison.OrdinalIgnoreCase
            )
        )
            error = Loc.T("Only .xlsx files are accepted. Save older .xls files as .xlsx first.");

        if (error != null)
        {
            IsSuccess = false;
            Message = error;
            return RedirectToPage(new { kind = KindQueryValue });
        }

        try
        {
            using var ms = new MemoryStream();
            await file!.CopyToAsync(ms);
            var b = ms.ToArray();
            if (b.Length < 4 || b[0] != 0x50 || b[1] != 0x4B)
                throw new InvalidDataException();

            ms.Position = 0;
            ImportResult = await _import.ImportAsync(
                ms,
                CompanyId,
                IsSupplierList,
                CurrentUserName,
                checkOnly
            );
        }
        catch (Exception)
        {
            IsSuccess = false;
            Message =
                Loc.T("That file could not be read. Make sure it is a normal .xlsx workbook and try again.");
            return RedirectToPage(new { kind = KindQueryValue });
        }

        await LoadAsync();
        return Page();
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public class ContactInput
    {
        public long Id { get; set; }

        [MaxLength(30)]
        public string? Code { get; set; }

        [Required(ErrorMessage = "Name is required")]
        [MaxLength(200)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(150)]
        public string? ContactPerson { get; set; }

        [EmailAddress(ErrorMessage = "Enter a valid email address")]
        [MaxLength(200)]
        public string? Email { get; set; }

        [MaxLength(50)]
        public string? Phone { get; set; }

        [MaxLength(500)]
        public string? Address { get; set; }

        [MaxLength(50)]
        public string? TaxNo { get; set; }

        [Range(0, 365, ErrorMessage = "Payment terms must be 0 to 365 days")]
        public int PaymentTermsDays { get; set; } = 30;

        /// <summary>Also appears on the other side (a supplier that is also a customer).</summary>
        public bool AlsoOtherSide { get; set; }

        public static ContactInput From(AccContact c) =>
            new()
            {
                Id = c.Id,
                Code = c.Code,
                Name = c.Name,
                ContactPerson = c.ContactPerson,
                Email = c.Email,
                Phone = c.Phone,
                Address = c.Address,
                TaxNo = c.TaxNo,
                PaymentTermsDays = c.PaymentTermsDays,
                AlsoOtherSide = c.IsSupplier && c.IsCustomer,
            };
    }
}
