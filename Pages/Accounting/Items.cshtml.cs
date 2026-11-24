using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Accounting;

[Authorize]
public class ItemsModel : AccountingPageModel
{
    public const int PageSize = 20;
    private const string Slug = "acc-items";
    private readonly AccStockService _stock;

    public ItemsModel(
        HrmsDbContext db,
        ICurrentCompanyContext companyContext,
        AccStockService stock,
        INavigationPermissionService? navigation = null
    )
        : base(db, companyContext, navigation) => _stock = stock;

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool ShowInactive { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true, Name = "edit")]
    public long? EditId { get; set; }

    [BindProperty(SupportsGet = true, Name = "mode")]
    public string? Mode { get; set; }

    [BindProperty(SupportsGet = true, Name = "item")]
    public long? SelectedId { get; set; }

    [BindProperty(SupportsGet = true, Name = "adjust")]
    public long? AdjustId { get; set; }

    public AccItem? AdjustItem { get; private set; }
    public decimal AdjustOnHand { get; private set; }

    [BindProperty]
    public ItemInput Input { get; set; } = new();

    [BindProperty]
    public AdjustInput Adjust { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    public List<string> Errors { get; private set; } = new();
    public List<AccItem> Items { get; private set; } = new();
    public Dictionary<long, decimal> OnHand { get; private set; } = new();
    public int Total { get; private set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
    public bool PanelOpen { get; private set; }

    public AccItem? Selected { get; private set; }
    public List<AccStockMovement> Movements { get; private set; } = new();

    public sealed record SerialRow(string SerialNo, DateTime? Date, string? DocNo, string? Party);

    public List<SerialRow> InStock { get; private set; } = new();
    public List<SerialRow> Sold { get; private set; } = new();
    public int DraftStockDocs { get; private set; }

    private async Task LoadAsync()
    {
        var q = Db.AccItems.AsNoTracking().Where(i => i.CompanyId == CompanyId);
        if (!ShowInactive)
            q = q.Where(i => i.IsActive);
        var term = Search?.Trim();
        if (!string.IsNullOrEmpty(term))
            q = q.Where(i => i.Code.Contains(term) || i.Name.Contains(term));

        Total = await q.CountAsync();
        PageNumber = Math.Clamp(PageNumber, 1, Pages);
        Items = await q.OrderBy(i => i.Code)
            .Skip((PageNumber - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync();

        var ids = Items.Select(i => i.Id).ToList();
        OnHand = await Db
            .AccStockMovements.AsNoTracking()
            .Where(m => m.CompanyId == CompanyId && ids.Contains(m.ItemId))
            .GroupBy(m => m.ItemId)
            .Select(g => new { g.Key, Q = g.Sum(m => m.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Q);

        if (SelectedId.HasValue)
        {
            Selected = await Db
                .AccItems.AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == SelectedId.Value && i.CompanyId == CompanyId);
            if (Selected != null)
            {
                OnHand[Selected.Id] =
                    await Db
                        .AccStockMovements.AsNoTracking()
                        .Where(m => m.CompanyId == CompanyId && m.ItemId == Selected.Id)
                        .SumAsync(m => (decimal?)m.Quantity)
                    ?? 0m;

                if (Selected.TracksSerial)
                {
                    InStock = await (
                        from s in Db.AccSerials.AsNoTracking()
                        where
                            s.CompanyId == CompanyId
                            && s.ItemId == Selected.Id
                            && s.Status == "InStock"
                        join l in Db.AccStockDocumentLines.AsNoTracking()
                            on s.ReceivedLineId equals (long?)l.Id
                            into rl
                        from l in rl.DefaultIfEmpty()
                        orderby s.SerialNo
                        select new SerialRow(
                            s.SerialNo,
                            s.ReceivedAt,
                            l == null ? null : l.StockDocument!.DocNo,
                            l == null ? null : l.StockDocument!.Contact!.Name
                        )
                    )
                        .Take(200)
                        .ToListAsync();

                    Sold = await (
                        from s in Db.AccSerials.AsNoTracking()
                        where
                            s.CompanyId == CompanyId
                            && s.ItemId == Selected.Id
                            && s.Status == "Sold"
                        join l in Db.AccStockDocumentLines.AsNoTracking()
                            on s.DeliveredLineId equals (long?)l.Id
                            into dl
                        from l in dl.DefaultIfEmpty()
                        orderby s.SoldAt descending
                        select new SerialRow(
                            s.SerialNo,
                            s.SoldAt,
                            l == null ? null : l.StockDocument!.DocNo,
                            l == null ? null : l.StockDocument!.Contact!.Name
                        )
                    )
                        .Take(200)
                        .ToListAsync();
                }
                Movements = await Db
                    .AccStockMovements.AsNoTracking()
                    .Where(m => m.ItemId == Selected.Id)
                    .OrderByDescending(m => m.Id)
                    .Take(30)
                    .ToListAsync();
            }
        }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await ResolveAccessAsync(Slug))
            return Forbid();
        await LoadAsync();

        if (EditId.HasValue && CanEdit)
        {
            var e = await Db
                .AccItems.AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == EditId && i.CompanyId == CompanyId);
            if (e != null)
            {
                Input = ItemInput.From(e);
                PanelOpen = true;
            }
        }
        else if (string.Equals(Mode, "add", StringComparison.OrdinalIgnoreCase) && CanCreate)
        {
            Input = new ItemInput { TracksStock = true };
            PanelOpen = true;
        }
        else if (AdjustId.HasValue && CanApprove)
        {
            await OpenAdjustPanelAsync(AdjustId.Value);
            if (AdjustItem != null)
                Adjust = new AdjustInput { ItemId = AdjustItem.Id, Date = DateTime.Today };
        }

        Adjust.Date = DateTime.Today;

        DraftStockDocs = await Db.AccStockDocuments.CountAsync(d =>
            d.CompanyId == CompanyId && d.Status == "Draft"
        );

        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!await ResolveAccessAsync(Slug))
            return Forbid();
        var creating = Input.Id == 0;
        if (creating ? !CanCreate : !CanEdit)
            return Forbid();

        var code = Input.Code?.Trim() ?? "";
        if (
            code.Length > 0
            && await Db.AccItems.AnyAsync(i =>
                i.CompanyId == CompanyId && i.Id != Input.Id && i.Code == code
            )
        )
            ModelState.AddModelError("Input.Code", Loc.T("The code '{0}' is already used.", code));
        if (Input.TracksSerial && !Input.TracksStock)
            ModelState.AddModelError(
                "Input.TracksSerial",
                Loc.T("Serial numbers need stock tracking to be on.")
            );

        AccItem? item = null;
        if (!creating)
        {
            item = await Db.AccItems.FirstOrDefaultAsync(i =>
                i.Id == Input.Id && i.CompanyId == CompanyId
            );
            if (item == null)
                return NotFound();
            if (
                (item.TracksSerial != Input.TracksSerial || item.TracksStock != Input.TracksStock)
                && await Db.AccStockMovements.AnyAsync(m => m.ItemId == item.Id)
            )
                ModelState.AddModelError(
                    "Input.TracksSerial",
                    Loc.T(
                        "This item already has stock history, so its tracking settings can no longer change."
                    )
                );
        }

        ModelState.Remove("Adjust.Reason");
        if (!ModelState.IsValid)
        {
            await LoadAsync();
            PanelOpen = true;
            return Page();
        }

        if (creating)
        {
            item = new AccItem { CompanyId = CompanyId, CreatedBy = CurrentUserName };
            Db.AccItems.Add(item);
        }
        else
        {
            item!.UpdatedBy = CurrentUserName;
            item.UpdatedAt = DateTime.UtcNow;
        }

        item!.Code = code;
        item.Name = Input.Name.Trim();
        item.Description = Clean(Input.Description, 500);
        item.Unit = Clean(Input.Unit, 20);
        item.DefaultCost = Input.DefaultCost;
        item.DefaultPrice = Input.DefaultPrice;
        item.TracksStock = Input.TracksStock;
        item.TracksSerial = Input.TracksSerial;
        item.ReorderLevel = Input.ReorderLevel;
        await Db.SaveChangesAsync();

        IsSuccess = true;
        Message = creating
            ? Loc.T("Item '{0}' added.", item.Code)
            : Loc.T("Item '{0}' updated.", item.Code);
        return RedirectToPage(
            new
            {
                Search,
                ShowInactive,
                PageNumber,
            }
        );
    }

    public async Task<IActionResult> OnPostToggleAsync(long id)
    {
        if (!await ResolveAccessAsync(Slug) || !CanEdit)
            return Forbid();
        var item = await Db.AccItems.FirstOrDefaultAsync(i =>
            i.Id == id && i.CompanyId == CompanyId
        );
        if (item == null)
            return NotFound();
        item.IsActive = !item.IsActive;
        item.UpdatedBy = CurrentUserName;
        item.UpdatedAt = DateTime.UtcNow;
        await Db.SaveChangesAsync();
        IsSuccess = true;
        Message = item.IsActive
            ? Loc.T("'{0}' reactivated.", item.Code)
            : Loc.T("'{0}' deactivated. Stock history is kept.", item.Code);
        return RedirectToPage(
            new
            {
                Search,
                ShowInactive,
                PageNumber,
            }
        );
    }

    // The way to enter opening stock or correct counts. Needs the approve right and a reason.
    public async Task<IActionResult> OnPostAdjustAsync()
    {
        if (!await ResolveAccessAsync(Slug) || !CanApprove)
            return Forbid();

        var errors = await _stock.AdjustAsync(
            CompanyId,
            Adjust.ItemId,
            Adjust.Direction == "In",
            Adjust.Quantity,
            Adjust.Serials,
            Adjust.Date,
            Adjust.Reason ?? "",
            CurrentUserName
        );

        if (errors.Count > 0)
        {
            Errors = errors;
            await LoadAsync();
            await OpenAdjustPanelAsync(Adjust.ItemId);
            DraftStockDocs = await Db.AccStockDocuments.CountAsync(d =>
                d.CompanyId == CompanyId && d.Status == "Draft"
            );
            return Page();
        }

        IsSuccess = true;
        Message = Loc.T("Stock adjustment recorded.");
        return RedirectToPage(new { item = Adjust.ItemId });
    }

    private async Task OpenAdjustPanelAsync(long itemId)
    {
        var item = await Db
            .AccItems.AsNoTracking()
            .FirstOrDefaultAsync(i =>
                i.Id == itemId && i.CompanyId == CompanyId && i.IsActive && i.TracksStock
            );
        if (item == null)
            return;

        AdjustItem = item;
        AdjustOnHand =
            await Db
                .AccStockMovements.AsNoTracking()
                .Where(m => m.CompanyId == CompanyId && m.ItemId == item.Id)
                .SumAsync(m => (decimal?)m.Quantity)
            ?? 0m;
    }

    public class ItemInput
    {
        public long Id { get; set; }

        [Required(ErrorMessage = "Code is required"), MaxLength(40)]
        public string Code { get; set; } = "";

        [Required(ErrorMessage = "Name is required"), MaxLength(200)]
        public string Name { get; set; } = "";

        [MaxLength(500)]
        public string? Description { get; set; }

        [MaxLength(20)]
        public string? Unit { get; set; }

        [Range(0, 1_000_000_000)]
        public decimal DefaultCost { get; set; }

        [Range(0, 1_000_000_000)]
        public decimal DefaultPrice { get; set; }
        public bool TracksStock { get; set; } = true;
        public bool TracksSerial { get; set; }

        [Range(0, 1_000_000_000)]
        public decimal? ReorderLevel { get; set; }

        public static ItemInput From(AccItem i) =>
            new()
            {
                Id = i.Id,
                Code = i.Code,
                Name = i.Name,
                Description = i.Description,
                Unit = i.Unit,
                DefaultCost = i.DefaultCost,
                DefaultPrice = i.DefaultPrice,
                TracksStock = i.TracksStock,
                TracksSerial = i.TracksSerial,
                ReorderLevel = i.ReorderLevel,
            };
    }

    public class AdjustInput
    {
        public long ItemId { get; set; }
        public string Direction { get; set; } = "In";
        public decimal Quantity { get; set; }
        public DateTime Date { get; set; } = DateTime.Today;
        public string? Serials { get; set; }
        public string? Reason { get; set; }
    }
}
