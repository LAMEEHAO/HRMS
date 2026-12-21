using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public sealed class RewardAssignmentModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;
    private readonly ApprovalFlowService _approvals;

    public sealed record SalaryInfo(decimal Salary, DateOnly From);

    public sealed record GradeMismatch(
        long EmployeeId,
        string EmployeeNo,
        string EmployeeName,
        string GradeName,
        decimal Salary,
        decimal Minimum,
        decimal Maximum
    )
    {
        public bool IsBelow => Salary < Minimum;
    }

    public sealed record GradeBandInfo(string GradeName, decimal? Minimum, decimal? Maximum);

    public List<GradeMismatch> GradeMismatches { get; private set; } = new();

    // Every active employee's grade and allowed range (used by the Assign Salary panel).
    public Dictionary<long, GradeBandInfo> EmployeeGradeBands { get; private set; } = new();
    public Dictionary<long, SalaryInfo> CurrentSalaries { get; private set; } = new();

    public sealed record SalaryChangeRow(
        long EmployeeId,
        string EmployeeNo,
        string EmployeeName,
        decimal? Previous,
        decimal NewSalary,
        DateOnly EffectiveFrom,
        DateTimeOffset ChangedAt,
        string ChangedBy,
        string? Reason
    );

    public List<SalaryChangeRow> SalaryChanges { get; private set; } = new();

    [BindProperty(SupportsGet = true, Name = "salaryYear")]
    public int? SalaryYear { get; set; }

    [BindProperty(SupportsGet = true, Name = "salaryEmployee")]
    public long? SalaryEmployeeId { get; set; }

    [BindProperty(SupportsGet = true, Name = "openSalary")]
    public bool OpenSalary { get; set; }

    [BindProperty(SupportsGet = true, Name = "employeeId")]
    public long? PrefillEmployeeId { get; set; }

    [BindProperty(SupportsGet = true, Name = "effectiveDate")]
    public DateOnly? PrefillEffectiveDate { get; set; }

    [BindProperty(SupportsGet = true, Name = "reason")]
    public string? PrefillReason { get; set; }

    [BindProperty(SupportsGet = true, Name = "popup")]
    public string? PopupParam { get; set; }

    [BindProperty(SupportsGet = true, Name = "salarySaved")]
    public string? SalarySavedParam { get; set; }

    public bool InPopup => PopupParam == "1" || string.Equals(PopupParam, "true", StringComparison.OrdinalIgnoreCase);
    public bool SalarySavedInPopup => InPopup && SalarySavedParam == "1";

    public List<int> SalaryYears { get; private set; } = new();
    public List<EmployeeOption> SalaryEmployees { get; private set; } = new();
    public int SalaryChangesTotal { get; private set; }
    public bool HasSalaryFilter => SalaryYear.HasValue || SalaryEmployeeId.HasValue;
    public string SalaryFilterSummary { get; private set; } = "";

    public RewardAssignmentModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        IHrmsAuditWriter audit,
        INavigationPermissionService navigation,
        ApprovalFlowService approvals
    )
    {
        _navigation = navigation;
        _approvals = approvals;
        _context = context;
        _companyContext = companyContext;
        _audit = audit;
    }

    public List<EmployeeBonus> Bonuses { get; private set; } = new();

    public List<EmployeeOption> Employees { get; private set; } = new();

    [BindProperty]
    public BonusInput Input { get; set; } = new();

    public sealed class EmployeeOption
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string EmployeeNo { get; init; } = "";
    }

    public sealed class BonusInput
    {
        [Required]
        public long EmployeeId { get; set; }

        [Required, RegularExpression(@"^\d{4}-(0[1-9]|1[0-2])$")]
        public string PayPeriod { get; set; } = DateTime.Today.ToString("yyyy-MM");

        [Required, StringLength(100)]
        public string BonusType { get; set; } = "Year-End Bonus";

        [Range(typeof(decimal), "0.01", "999999999.99")]
        public decimal Amount { get; set; }

        [StringLength(500)]
        public string? Reason { get; set; }
    }

    // The named roles, or the rights given on the Bonus module in Access Right Setup.
    private bool _canManage;
    private bool _canApprove;

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        var ct = HttpContext.RequestAborted;
        _canApprove = await PayrollPageAccess.HasAsync(
            _navigation,
            User,
            "bonus",
            a => a.CanApprove,
            ct,
            "SUPER_ADMIN",
            "HR_MANAGER"
        );
        _canManage =
            _canApprove
            || await PayrollPageAccess.HasAsync(
                _navigation,
                User,
                "bonus",
                a => a.CanEdit || a.CanCreate,
                ct,
                "SYSTEM_DEVELOPER"
            );
        await next();
    }

    // Public so the page can hide actions the signed-in user has no right to (the handlers still
    // enforce the same checks on every POST).
    public bool CanManageBonuses => _canManage;

    public bool CanApproveBonuses => _canApprove;

    private string CurrentActor =>
        User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "System";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanManageBonuses)
            return Forbid();

        await LoadPageAsync();
        if (OpenSalary && CanAssignSalary)
        {
            if (PrefillEmployeeId.HasValue && Employees.Any(e => e.Id == PrefillEmployeeId.Value))
                Salary.EmployeeId = PrefillEmployeeId.Value;
            Salary.EffectiveDate = PrefillEffectiveDate ?? DateOnly.FromDateTime(DateTime.Today);
            if (!string.IsNullOrWhiteSpace(PrefillReason))
            {
                var clean = PrefillReason.Trim();
                Salary.Reason = clean.Length > 500 ? clean[..500] : clean;
            }
        }
        else if (Salary.EffectiveDate == default)
        {
            Salary.EffectiveDate = DateOnly.FromDateTime(DateTime.Today);
        }
        return Page();
    }

    private async Task LoadPageAsync()
    {
        var companyId = _companyContext.RequireCompanyId();

        Employees = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.IsActive)
            .OrderBy(e => e.FullName)
            .Select(e => new EmployeeOption
            {
                Id = e.Id,
                Name = e.FullName,
                EmployeeNo = e.EmployeeNo,
            })
            .ToListAsync();

        Bonuses = await _context
            .EmployeeBonuses.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.PayPeriod)
            .ThenBy(x => x.EmployeeId)
            .ToListAsync();

        await LoadGradeMismatchesAsync(companyId);

        if (CanAssignSalary)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var ids = Employees.Select(e => e.Id).ToList();
            var rows = await _context
                .Set<EmployeeSalaryHistory>()
                .AsNoTracking()
                .Where(h =>
                    ids.Contains(h.EmployeeId)
                    && h.EffectiveFrom <= today
                    && (h.EffectiveTo == null || h.EffectiveTo >= today)
                )
                .ToListAsync();
            CurrentSalaries = rows.GroupBy(h => h.EmployeeId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var r = g.OrderByDescending(h => h.EffectiveFrom).First();
                        return new SalaryInfo(r.BasicSalary, r.EffectiveFrom);
                    }
                );
            var all = await _context
                .Set<EmployeeSalaryHistory>()
                .AsNoTracking()
                .Where(h => ids.Contains(h.EmployeeId))
                .ToListAsync();

            var creatorIds = all.Where(h => h.CreatedBy.HasValue)
                .Select(h => h.CreatedBy!.Value)
                .Distinct()
                .ToList();
            var creators = await _context
                .Users.AsNoTracking()
                .Where(u => creatorIds.Contains(u.Id))
                .Select(u => new
                {
                    u.Id,
                    u.Email,
                    u.EmployeeId,
                })
                .ToListAsync();
            var empIds = creators
                .Where(c => c.EmployeeId.HasValue)
                .Select(c => c.EmployeeId!.Value)
                .ToList();
            var empNames = await _context
                .Employees.AsNoTracking()
                .Where(e => empIds.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.FullName);
            string Who(long? id)
            {
                if (id == null)
                    return "System";
                var u = creators.FirstOrDefault(c => c.Id == id.Value);
                if (u == null)
                    return $"User {id}";
                return
                    u.EmployeeId.HasValue
                    && empNames.TryGetValue(u.EmployeeId.Value, out var n)
                    && !string.IsNullOrWhiteSpace(n)
                    ? n
                    : u.Email;
            }

            var people = Employees.ToDictionary(e => e.Id);
            var rowsOut = new List<SalaryChangeRow>();

            foreach (var g in all.GroupBy(h => h.EmployeeId))
            {
                var ordered = g.OrderBy(h => h.EffectiveFrom).ToList();

                for (var i = 1; i < ordered.Count; i++)
                {
                    var previous = ordered[i - 1];
                    var current = ordered[i];

                    // Only show changes from an existing, positive salary.
                    // Initial salary assignments are excluded.
                    if (previous.BasicSalary <= 0)
                        continue;

                    people.TryGetValue(current.EmployeeId, out var p);

                    rowsOut.Add(
                        new SalaryChangeRow(
                            current.EmployeeId,
                            p?.EmployeeNo ?? "",
                            p?.Name ?? $"Employee {current.EmployeeId}",
                            previous.BasicSalary,
                            current.BasicSalary,
                            current.EffectiveFrom,
                            current.CreatedAt,
                            Who(current.CreatedBy),
                            current.Remarks
                        )
                    );
                }
            }

            var allChanges = rowsOut.OrderByDescending(r => r.ChangedAt).ToList();

            SalaryChangesTotal = allChanges.Count;
            SalaryYears = allChanges
                .Select(r => r.EffectiveFrom.Year)
                .Distinct()
                .OrderByDescending(y => y)
                .ToList();
            SalaryEmployees = allChanges
                .Select(r => r.EmployeeId)
                .Distinct()
                .Where(people.ContainsKey)
                .Select(id => people[id])
                .OrderBy(p => p.Name)
                .ToList();

            IEnumerable<SalaryChangeRow> filtered = allChanges;
            if (SalaryYear is int year)
                filtered = filtered.Where(r => r.EffectiveFrom.Year == year);
            if (SalaryEmployeeId is long employeeId)
                filtered = filtered.Where(r => r.EmployeeId == employeeId);

            SalaryChanges = filtered.ToList();
            var parts = new List<string>();
            if (SalaryEmployeeId is long fe)
            {
                people.TryGetValue(fe, out var fp);
                parts.Add(
                    Loc.T(
                        "Employee: {0}",
                        fp != null ? $"{fp.EmployeeNo} - {fp.Name}" : fe.ToString()
                    )
                );
            }
            if (SalaryYear is int fy)
                parts.Add(Loc.T("Effective year: {0}", fy));
            SalaryFilterSummary =
                parts.Count == 0 ? Loc.T("All salary changes") : string.Join("  |  ", parts);
        }
    }

    public async Task<IActionResult> OnGetSalaryHistoryPdfAsync()
    {
        if (!CanAssignSalary)
            return Forbid();

        await LoadPageAsync(); // applies the same salaryYear / salaryEmployee filters as the page

        var companyId = _companyContext.RequireCompanyId();
        var companyName =
            await _context
                .Companies.AsNoTracking()
                .Where(c => c.Id == companyId)
                .Select(c => c.CompanyName)
                .FirstOrDefaultAsync()
            ?? "";

        var rows = SalaryChanges;
        var printedBy = CurrentActor;

        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        var pdf = Document
            .Create(document =>
            {
                document.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(30);
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily(PdfFonts.Families));

                    page.Header()
                        .Column(col =>
                        {
                            col.Item().Text(companyName).Bold().FontSize(14);
                            col.Item()
                                .Text(Loc.T("Salary Change History"))
                                .FontSize(11)
                                .FontColor(Colors.Grey.Darken2);
                            col.Item()
                                .PaddingTop(4)
                                .Text(
                                    $"{SalaryFilterSummary}  |  {Loc.T("{0} record(s)", rows.Count)}"
                                )
                                .FontSize(8)
                                .FontColor(Colors.Grey.Darken1);
                            col.Item().Height(8);
                        });

                    page.Content()
                        .Column(col =>
                        {
                            if (rows.Count == 0)
                            {
                                col.Item().Text(Loc.T("No salary changes match these filters."));
                                return;
                            }

                            col.Item()
                                .Table(table =>
                                {
                                    table.ColumnsDefinition(c =>
                                    {
                                        c.RelativeColumn(3); // Employee
                                        c.ConstantColumn(75); // Previous
                                        c.ConstantColumn(75); // New
                                        c.ConstantColumn(75); // Effective from
                                        c.RelativeColumn(2); // Changed by
                                        c.ConstantColumn(95); // Changed on
                                        c.RelativeColumn(3); // Reason
                                    });

                                    table.Header(h =>
                                    {
                                        h.Cell().Element(HeaderCell).Text(Loc.T("Employee")).Bold();
                                        h.Cell()
                                            .Element(HeaderCell)
                                            .AlignRight()
                                            .Text(Loc.T("Previous (RM)"))
                                            .Bold();
                                        h.Cell()
                                            .Element(HeaderCell)
                                            .AlignRight()
                                            .Text(Loc.T("New (RM)"))
                                            .Bold();
                                        h.Cell()
                                            .Element(HeaderCell)
                                            .Text(Loc.T("Effective from"))
                                            .Bold();
                                        h.Cell()
                                            .Element(HeaderCell)
                                            .Text(Loc.T("Changed by"))
                                            .Bold();
                                        h.Cell()
                                            .Element(HeaderCell)
                                            .Text(Loc.T("Changed on"))
                                            .Bold();
                                        h.Cell().Element(HeaderCell).Text(Loc.T("Reason")).Bold();
                                    });

                                    foreach (var r in rows)
                                    {
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .Column(c =>
                                            {
                                                c.Item().Text(r.EmployeeName).Bold();
                                                c.Item()
                                                    .Text(r.EmployeeNo)
                                                    .FontSize(7)
                                                    .FontColor(Colors.Grey.Darken1);
                                            });
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .AlignRight()
                                            .Text(r.Previous?.ToString("N2") ?? "-");
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .AlignRight()
                                            .Text(r.NewSalary.ToString("N2"))
                                            .Bold();
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .Text(r.EffectiveFrom.ToString("dd MMM yyyy"));
                                        table.Cell().Element(BodyCell).Text(r.ChangedBy);
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .Text(
                                                r.ChangedAt.ToLocalTime()
                                                    .ToString("dd MMM yyyy, HH:mm")
                                            );
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .Text(
                                                string.IsNullOrWhiteSpace(r.Reason) ? "-" : r.Reason
                                            );
                                    }
                                });
                        });

                    page.Footer()
                        .Row(row =>
                        {
                            row.RelativeItem()
                                .Text(
                                    Loc.T(
                                        "Printed {0} by {1}. Confidential: contains salary information.",
                                        DateTime.Now.ToString("dd MMM yyyy HH:mm"),
                                        printedBy
                                    )
                                )
                                .FontSize(7)
                                .FontColor(Colors.Grey.Darken1);
                            row.AutoItem()
                                .Text(t =>
                                {
                                    t.DefaultTextStyle(x => x.FontSize(8));
                                    t.Span(Loc.T("Page") + " ");
                                    t.CurrentPageNumber();
                                    t.Span(" " + Loc.T("of") + " ");
                                    t.TotalPages();
                                });
                        });
                });
            })
            .GeneratePdf();

        return File(pdf, "application/pdf", $"SALARY_CHANGES_{DateTime.Today:yyyyMMdd}.pdf");
    }

    // Flags active employees whose current basic salary is outside the min/max set for their job grade.
    private async Task LoadGradeMismatchesAsync(long companyId)
    {
        GradeMismatches = new();
        EmployeeGradeBands = new();
        var today = DateOnly.FromDateTime(DateTime.Today);

        var staff = await _context
            .Employees.AsNoTracking()
            .Where(e =>
                e.CompanyId == companyId && e.IsActive && e.DeletedAt == null && e.JobGradeId > 0
            )
            .Select(e => new
            {
                e.Id,
                EmployeeNo = e.EmployeeNo ?? "",
                FullName = e.FullName ?? $"Employee {e.Id}",
                e.JobGradeId,
            })
            .ToListAsync();
        if (staff.Count == 0)
            return;

        var gradeIds = staff.Select(s => s.JobGradeId).Distinct().ToList();

        var gradeNames = await _context
            .Set<JobGrade>()
            .AsNoTracking()
            .Where(g => gradeIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.GradeName);

        var bands = (
            await _context
                .Set<CompanyJobGrade>()
                .AsNoTracking()
                .Where(g =>
                    g.CompanyId == companyId
                    && g.IsActive
                    && g.DeletedAt == null
                    && gradeIds.Contains(g.JobGradeId)
                )
                .ToListAsync()
        ).ToDictionary(g => g.JobGradeId);

        var staffIds = staff.Select(s => s.Id).ToList();
        var salaries = (
            await _context
                .Set<EmployeeSalaryHistory>()
                .AsNoTracking()
                .Where(h =>
                    staffIds.Contains(h.EmployeeId)
                    && h.EffectiveFrom <= today
                    && (h.EffectiveTo == null || h.EffectiveTo >= today)
                )
                .ToListAsync()
        )
            .GroupBy(h => h.EmployeeId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(h => h.EffectiveFrom).First().BasicSalary
            );

        foreach (var s in staff)
        {
            gradeNames.TryGetValue(s.JobGradeId, out var gradeName);
            bands.TryGetValue(s.JobGradeId, out var band);

            EmployeeGradeBands[s.Id] = new GradeBandInfo(
                gradeName ?? "",
                band?.MinimumSalary,
                band?.MaximumSalary
            );

            if (band is null)
                continue; // grade has no salary band for this company
            if (!salaries.TryGetValue(s.Id, out var salary) || salary <= 0)
                continue; // no salary on record yet

            if (salary < band.MinimumSalary || salary > band.MaximumSalary)
            {
                GradeMismatches.Add(
                    new GradeMismatch(
                        s.Id,
                        s.EmployeeNo,
                        s.FullName,
                        gradeName ?? "",
                        salary,
                        band.MinimumSalary,
                        band.MaximumSalary
                    )
                );
            }
        }

        GradeMismatches = GradeMismatches.OrderBy(m => m.EmployeeName).ToList();
    }

    private static IContainer HeaderCell(IContainer c) =>
        c.Background(Colors.Grey.Lighten3)
            .BorderBottom(0.5f)
            .BorderColor(Colors.Grey.Medium)
            .Padding(4);

    private static IContainer BodyCell(IContainer c) =>
        c.BorderBottom(0.25f).BorderColor(Colors.Grey.Lighten1).Padding(4);

    public async Task<IActionResult> OnPostAssignSalaryAsync()
    {
        if (!CanAssignSalary)
            return Forbid();

        var companyId = _companyContext.RequireCompanyId();
        var effective = Salary.EffectiveDate;
        var newSalary = decimal.Round(Salary.NewSalary, 2);

        string? Fail(string m)
        {
            TempData["Error"] = Loc.T(m);
            return m;
        }

        IActionResult Back(bool saved = false) =>
            InPopup
                ? RedirectToPage(new
                {
                    popup = "1",
                    openSalary = true,
                    employeeId = Salary.EmployeeId > 0 ? Salary.EmployeeId : (long?)null,
                    effectiveDate = effective != default ? effective.ToString("yyyy-MM-dd") : null,
                    reason = string.IsNullOrWhiteSpace(Salary.Reason) ? null : Salary.Reason.Trim(),
                    salarySaved = saved ? "1" : null
                })
                : RedirectToPage();

        if (
            Salary.EmployeeId <= 0
            || newSalary <= 0
            || newSalary > 999999999.99m
            || effective == default
        )
        {
            Fail("Choose an employee, a salary above zero and an effective date.");
            return Back();
        }

        var employee = await _context
            .Employees.AsNoTracking()
            .Where(e =>
                e.Id == Salary.EmployeeId
                && e.CompanyId == companyId
                && e.IsActive
                && e.DeletedAt == null
            )
            .Select(e => new
            {
                e.Id,
                e.FullName,
                e.JobGradeId,
            })
            .FirstOrDefaultAsync();
        if (employee == null)
            return NotFound();

        if (await IsOwnRecordAsync(employee.Id))
        {
            Fail("You cannot change your own salary.");
            return Back();
        }

        // The new salary must sit inside the min/max set for the employee's job grade.
        if (employee.JobGradeId > 0)
        {
            var band = await _context
                .Set<CompanyJobGrade>()
                .AsNoTracking()
                .FirstOrDefaultAsync(g =>
                    g.CompanyId == companyId
                    && g.JobGradeId == employee.JobGradeId
                    && g.IsActive
                    && g.DeletedAt == null
                );

            if (band != null && (newSalary < band.MinimumSalary || newSalary > band.MaximumSalary))
            {
                ModelState.AddModelError(
                    "Salary.NewSalary",
                    Loc.T(
                        "Salary must be within the job grade range of RM {0} – RM {1}.",
                        band.MinimumSalary.ToString("N2"),
                        band.MaximumSalary.ToString("N2")
                    )
                );
                await LoadPageAsync();
                return Page(); // not a redirect, so the panel and the typed values stay
            }
        }

        // Payroll already approved or paid for that month or later would not match the new salary.
        var period = effective.ToString("yyyy-MM");
        if (
            await _context.PayrollRuns.AnyAsync(r =>
                r.CompanyId == companyId
                && string.Compare(r.PayPeriod, period) >= 0
                && r.Status != "Calculated"
            )
        )
        {
            Fail(
                "Payroll for that month or later is already approved or paid. Choose a later effective date."
            );
            return Back();
        }

        var history = _context.Set<EmployeeSalaryHistory>();
        var rows = await history.Where(h => h.EmployeeId == employee.Id).ToListAsync();

        if (rows.Any(h => h.EffectiveFrom >= effective))
        {
            Fail("A salary already starts on or after that date. Choose a later date.");
            return Back();
        }

        var current = rows.Where(h =>
                h.EffectiveFrom < effective && (h.EffectiveTo == null || h.EffectiveTo >= effective)
            )
            .OrderByDescending(h => h.EffectiveFrom)
            .FirstOrDefault();
        if (current != null && current.BasicSalary == newSalary)
        {
            Fail("That is already the employee's salary on that date.");
            return Back();
        }

        var template = current ?? rows.OrderByDescending(h => h.EffectiveFrom).FirstOrDefault();
        if (template == null)
        {
            Fail(
                "This employee has no salary record to copy the salary type from. Add their first salary on the employee profile."
            );
            return Back();
        }

        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId);

        var oldSalary = current?.BasicSalary;
        if (current != null)
            current.EffectiveTo = effective.AddDays(-1);

        history.Add(
            new EmployeeSalaryHistory
            {
                EmployeeId = employee.Id,
                BasicSalary = newSalary,
                EffectiveFrom = effective,
                EffectiveTo = null,
                SalaryTypeId = template.SalaryTypeId,
                CurrencyCode = template.CurrencyCode,
                ApprovedBy = actorId == 0 ? null : actorId,
                ApprovedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = actorId == 0 ? null : actorId,
                Remarks = string.IsNullOrWhiteSpace(Salary.Reason)
                    ? null
                    : Salary.Reason.Trim()[..Math.Min(500, Salary.Reason.Trim().Length)],
            }
        );

        _audit.RecordChanges(
            "EmployeeSalary",
            AuditAction.Update,
            employee.Id,
            $"Assigned new basic salary for {employee.FullName} effective {effective:yyyy-MM-dd}."
                + (
                    string.IsNullOrWhiteSpace(Salary.Reason)
                        ? ""
                        : $" Reason: {Salary.Reason.Trim()}"
                ),
            "Employee Salary",
            new List<AuditChange>
            {
                new()
                {
                    Field = "Basic salary",
                    OldValue = oldSalary,
                    NewValue = newSalary,
                },
                new()
                {
                    Field = "Effective from",
                    OldValue = null,
                    NewValue = effective.ToString("yyyy-MM-dd"),
                },
            }
        );
        await _context.SaveChangesAsync();

        TempData["Success"] = Loc.T(
            "New salary assigned. Payroll uses it from the effective date."
        );
        return Back(saved: true);
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (!CanManageBonuses)
            return Forbid();

        if (!ModelState.IsValid)
        {
            await LoadPageAsync();
            return Page();
        }

        var companyId = _companyContext.RequireCompanyId();

        var setup = await PayrollSettings.LoadAsync(_context, companyId);
        if (setup is null || !setup.BonusEnabled)
        {
            TempData["Error"] = Loc.T("Bonus processing is disabled or Payroll Setup is missing.");
            return RedirectToPage();
        }

        var employeeExists = await _context.Employees.AnyAsync(e =>
            e.Id == Input.EmployeeId && e.CompanyId == companyId && e.IsActive
        );
        if (!employeeExists)
            return NotFound();

        // Nobody may assign a bonus to themselves.
        if (await IsOwnRecordAsync(Input.EmployeeId))
        {
            TempData["Error"] = Loc.T("You cannot assign a bonus to yourself.");
            return RedirectToPage();
        }

        var bonus = new EmployeeBonus
        {
            CompanyId = companyId,
            EmployeeId = Input.EmployeeId,
            PayPeriod = Input.PayPeriod,
            BonusType = string.IsNullOrWhiteSpace(Input.BonusType)
                ? "Year-End Bonus"
                : Input.BonusType.Trim(),
            Amount = decimal.Round(Input.Amount, 2),
            Reason = string.IsNullOrWhiteSpace(Input.Reason) ? null : Input.Reason.Trim(),
            CreatedBy = CurrentActor,
            CreatedAt = DateTime.UtcNow,
        };

        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId))
            return Forbid();

        var saved = await _context
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                _context.ChangeTracker.Clear();
                await using var transaction = await _context.Database.BeginTransactionAsync(
                    HttpContext.RequestAborted
                );
                bonus.Id = 0;
                bonus.RowVersion = null;
                if (!setup.BonusRequireApproval)
                {
                    bonus.ApprovedBy = CurrentActor;
                    bonus.ApprovedAt = DateTime.UtcNow;
                }
                _context.EmployeeBonuses.Add(bonus);
                await _context.SaveChangesAsync(HttpContext.RequestAborted);

                if (
                    setup.BonusRequireApproval
                    && await _approvals.StartAsync(
                        new ApprovalStartInput(
                            companyId,
                            ApprovalProcess.Bonus,
                            bonus.Id,
                            actorId,
                            bonus.EmployeeId,
                            bonus.BonusType,
                            bonus.Amount,
                            $"Bonus for {bonus.PayPeriod}"
                        ),
                        HttpContext.RequestAborted
                    )
                        is null
                )
                    return false;

                _audit.RecordChanges(
                    "EmployeeBonus",
                    AuditAction.Create,
                    bonus.Id,
                    $"Assigned bonus for payroll period {bonus.PayPeriod}.",
                    bonus.PayPeriod,
                    new List<AuditChange>
                    {
                        new()
                        {
                            Field = nameof(EmployeeBonus.EmployeeId),
                            OldValue = null,
                            NewValue = bonus.EmployeeId,
                        },
                        new()
                        {
                            Field = nameof(EmployeeBonus.PayPeriod),
                            OldValue = null,
                            NewValue = bonus.PayPeriod,
                        },
                        new()
                        {
                            Field = nameof(EmployeeBonus.Amount),
                            OldValue = null,
                            NewValue = bonus.Amount,
                        },
                    }
                );
                await _context.SaveChangesAsync(HttpContext.RequestAborted);
                await transaction.CommitAsync(HttpContext.RequestAborted);
                return true;
            });

        if (!saved)
            TempData["Error"] = Loc.T("Bonus could not be assigned.");
        else
            TempData["Success"] = Loc.T(
                "Bonus assigned. It will be included in the next payroll run."
            );
        return RedirectToPage();
    }

    public bool CanAssignSalary => _canApprove; // HR-level only; change if you want a different right

    [BindProperty]
    public SalaryChangeInput Salary { get; set; } = new();

    // No DataAnnotations on purpose: they would make Create's ModelState.IsValid fail
    // whenever this form's fields are absent. It is validated manually below.
    public sealed class SalaryChangeInput
    {
        public long EmployeeId { get; set; }
        public decimal NewSalary { get; set; }
        public DateOnly EffectiveDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public string? Reason { get; set; }
    }

    private async Task<bool> IsOwnRecordAsync(long employeeId)
    {
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);
        var mine = await _context
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
        return mine.HasValue && mine.Value == employeeId;
    }
}
