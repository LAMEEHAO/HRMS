using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class PayslipModel : PageModel
{
    // =========================================================
    // DB CONTEXT
    // =========================================================

    private readonly HrmsDbContext _context;
    private readonly IWebHostEnvironment _environment;
    private readonly IDataProtectionProvider _protection;
    private readonly INavigationPermissionService _navigation;

    public bool CanViewAmounts { get; private set; }
    public bool CanDownload { get; private set; }

    public PayslipModel(HrmsDbContext context, IWebHostEnvironment environment, IDataProtectionProvider protection,
        INavigationPermissionService navigation)
    {
        _context = context;
        _environment = environment;
        _protection = protection;
        _navigation = navigation;
    }

    private IQueryable<PayrollRun> CompanyPayrollRuns
    {
        get
        {
            var companyId = User.GetCompanyId();
            return _context.PayrollRuns.Where(run => run.CompanyId == companyId);
        }
    }

    private IQueryable<PayrollRun> AvailablePayrollRuns => CompanyPayrollRuns.Where(run =>
        run.Status == "Approved" || run.Status == "Paid" ||
        run.Status == "Bank File Sent" || run.Status == "Bank File Generated");

    private Task<ModuleAccess?> GetAccessAsync(CancellationToken ct) =>
        _navigation.GetModuleAccessAsync(User, "my-payslip", ct);

    private async Task<byte[]?> LoadLogoAsync(string? logoUrl)
    {
        if (string.IsNullOrWhiteSpace(logoUrl) || User.GetCompanyId() is not { } companyId) return null;
        try
        {
            return (await CandidateFormLogo.LoadAsync(_context, _protection, companyId,
                logoUrl, _environment.WebRootPath, HttpContext.RequestAborted))?.Bytes;
        }
        catch (EmployeeRuleException)
        {
            return null; // A missing or disallowed logo should not prevent PDF generation.
        }
    }

    // =========================================================
    // EMPLOYEE INFORMATION
    // =========================================================

    public string EmployeeName { get; set; } = "";
    public string EmployeeId { get; set; } = "";
    public string JobTitle { get; set; } = "";

    // =========================================================
    // KPI INFORMATION
    // =========================================================

    public decimal LatestNetPay { get; set; }
    public string LatestMonth { get; set; } = "";
    public string LatestPayDate { get; set; } = "";

    public decimal YtdGross { get; set; }
    public decimal YtdEpf { get; set; }

    // =========================================================
    // PAYSLIP HISTORY
    // =========================================================

    public List<PayslipHistory> PayslipHistories { get; set; } = new();

    private async Task<Employee?> GetCurrentEmployeeAsync()
    {
        if (User.GetCompanyId() is not { } companyId ||
            !long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return null;

        return await (from user in _context.Users
            join employee in _context.Employees on user.EmployeeId equals (long?)employee.Id
            where user.Id == userId && user.IsActive && user.DeletedAt == null
                && employee.CompanyId == companyId && employee.DeletedAt == null
            select employee).FirstOrDefaultAsync();
    }

    private static long GetPayrollEmployeeId(Employee employee)
    {
        return employee.Id;
    }

    // =========================================================
    // GET PAYSLIP PAGE
    // =========================================================

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var access = await GetAccessAsync(ct);
        if (access is null) return Forbid();
        CanViewAmounts = access.CanViewSensitive;
        CanDownload = CanViewAmounts && access.CanExport;

        // ---------------------------------------------------------
        // GET CURRENT USER
        // ---------------------------------------------------------

        // ---------------------------------------------------------
        // DISPLAY USER INFORMATION
        // ---------------------------------------------------------
        var employee = await GetCurrentEmployeeAsync();

        if (employee == null)
            return Page();

        EmployeeName = employee.FullName ?? "";
        EmployeeId = employee.EmployeeNo ?? "";
        JobTitle = "";
        var payrollEmployeeId = GetPayrollEmployeeId(employee);

        // =========================================================
        // GET LATEST FINALIZED PAYROLL FOR THIS EMPLOYEE
        // =========================================================

        var latestPayslip = await _context
            .Payslips.Where(x => x.EmployeeID == payrollEmployeeId)
            .Join(
                AvailablePayrollRuns,
                payslip => payslip.PayrollRunID,
                payroll => payroll.PayrollRunID,
                (payslip, payroll) => new { Payslip = payslip, Payroll = payroll }
            )
            .OrderByDescending(x => x.Payroll.PayDate)
            .ThenBy(x => x.Payslip.PayslipID)
            .FirstOrDefaultAsync();

        // ---------------------------------------------------------
        // LATEST PAYSLIP KPI
        // ---------------------------------------------------------

        if (latestPayslip != null)
        {
            LatestNetPay = latestPayslip.Payslip.NetPay;

            LatestMonth = latestPayslip.Payroll.PayPeriod;

            LatestPayDate = latestPayslip.Payroll.PayDate?.ToString("dd MMM yyyy") ?? "";
        }

        // =========================================================
        // GET EMPLOYEE PAYSLIP HISTORY
        // =========================================================

        var payslips = await _context
            .Payslips.Where(x => x.EmployeeID == payrollEmployeeId)
            .Join(
                AvailablePayrollRuns,
                payslip => payslip.PayrollRunID,
                payroll => payroll.PayrollRunID,
                (payslip, payroll) => new { Payslip = payslip, Payroll = payroll }
            )
            .OrderByDescending(x => x.Payroll.PayDate)
            .ThenBy(x => x.Payslip.PayslipID)
            .ToListAsync();

        // =========================================================
        // YEAR-TO-DATE KPI TOTALS
        // Calculate from PayrollItems so payslip generation is
        // not required for a payroll run to count toward YTD.
        // =========================================================

        int currentYear = DateTime.Today.Year;

        var ytdPayrollItems = await _context
            .PayrollItems.Join(
                CompanyPayrollRuns,
                item => item.PayrollRunId,
                run => run.PayrollRunID,
                (item, run) => new { Item = item, Run = run }
            )
            .Where(x =>
                x.Item.EmployeeId == payrollEmployeeId && !x.Item.IsExcluded
                && x.Run.PayDate.HasValue
                && x.Run.PayDate.Value.Year == currentYear
                && (
                    x.Run.Status == "Approved"
                    || x.Run.Status == "Paid"
                    || x.Run.Status == "Bank File Sent" || x.Run.Status == "Bank File Generated"
                )
            )
            .Select(x => new { x.Item.GrossSalary, x.Item.EpfEmployee })
            .ToListAsync();

        YtdGross = ytdPayrollItems.Sum(x => x.GrossSalary);
        YtdEpf = ytdPayrollItems.Sum(x => x.EpfEmployee);

        // =========================================================
        // CONVERT DATABASE RECORDS
        // =========================================================

        PayslipHistories = payslips
            .DistinctBy(x => x.Payslip.PayrollRunID)
            .Select(x => new PayslipHistory
            {
                Id = x.Payslip.PayslipID,

                Month = x.Payroll.PayPeriod,

                Year = x.Payroll.PayDate?.Year ?? DateTime.Today.Year,

                Gross = x.Payslip.GrossPay,

                Deductions = x.Payslip.TotalDeductions,

                NetPay = x.Payslip.NetPay,

                Status = x.Payroll.Status ?? "",
            })
            .ToList();
        return Page();
    }

    // =========================================================
    // GENERATE PAYSLIP
    // =========================================================

    public async Task<IActionResult> OnPostGeneratePayslipAsync(CancellationToken ct)
    {
        if ((await GetAccessAsync(ct))?.CanViewSensitive != true) return Forbid();

        var employee = await GetCurrentEmployeeAsync();
        if (employee is null)
        {
            TempData["Error"] = Loc.T("Your employee record could not be found.");
            return RedirectToPage();
        }

        var payrollRunId = await AvailablePayrollRuns.AsNoTracking()
            .Where(run => _context.PayrollItems.Any(item => item.PayrollRunId == run.PayrollRunID &&
                item.EmployeeId == employee.Id && !item.IsExcluded))
            .OrderByDescending(run => run.PayDate)
            .ThenByDescending(run => run.PayrollRunID)
            .Select(run => (int?)run.PayrollRunID)
            .FirstOrDefaultAsync(ct);
        if (payrollRunId is null)
        {
            TempData["Error"] = Loc.T("There is currently no approved payroll available for payslip generation.");
            return RedirectToPage();
        }

        return await PayslipWriteLock.RunAsync<IActionResult>(_context, payrollRunId.Value, async token =>
        {
            var payroll = await AvailablePayrollRuns.AsNoTracking()
                .FirstOrDefaultAsync(run => run.PayrollRunID == payrollRunId.Value, token);
            if (payroll is null)
            {
                TempData["Error"] = Loc.T("There is currently no approved payroll available for payslip generation.");
                return RedirectToPage();
            }

            var payrollItem = await _context.PayrollItems.AsNoTracking().FirstOrDefaultAsync(item =>
                item.PayrollRunId == payroll.PayrollRunID && item.EmployeeId == employee.Id && !item.IsExcluded, token);
            if (payrollItem is null)
            {
                TempData["Error"] = Loc.T("Payroll information for your employee record could not be found.");
                return RedirectToPage();
            }

            if (await _context.Payslips.AnyAsync(slip =>
                slip.PayrollRunID == payroll.PayrollRunID && slip.EmployeeID == employee.Id, token))
            {
                TempData["Info"] = Loc.T("Your payslip for {0} has already been generated.", payroll.PayPeriod);
                return RedirectToPage();
            }

            _context.Payslips.Add(new Payslip
            {
                PayrollRunID = payroll.PayrollRunID,
                EmployeeID = employee.Id,
                BasicSalary = payrollItem.BasicSalary,
                Allowances = payrollItem.Allowance,
                Overtime = payrollItem.Overtime,
                Bonus = payrollItem.Bonus,
                UnpaidLeaveDays = payrollItem.UnpaidLeaveDays,
                UnpaidLeaveDeduction = payrollItem.UnpaidLeaveDeduction,
                GrossPay = payrollItem.GrossSalary,
                EPF_Deduction = payrollItem.EpfEmployee,
                SOCSO_Deduction = payrollItem.SocsoEmployee,
                EIS_Deduction = payrollItem.EisEmployee,
                PCB_Deduction = payrollItem.Pcb,
                TotalDeductions = payrollItem.TotalDeductions,
                NetPay = payrollItem.NetSalary,
            });

            await _context.SaveChangesAsync(token);
            TempData["Success"] = Loc.T("Payslip for {0} has been generated successfully.", payroll.PayPeriod);
            return RedirectToPage();
        }, ct) ?? StatusCode(StatusCodes.Status409Conflict);
    }

    // =========================================================
    // VIEW PAYSLIP DETAILS
    // =========================================================

    public async Task<IActionResult> OnGetDetailsAsync(int id, CancellationToken ct)
    {
        if ((await GetAccessAsync(ct))?.CanViewSensitive != true) return Forbid();
        var employee = await GetCurrentEmployeeAsync();

        if (employee == null)
            return NotFound();

        var payslip = await BuildPayslipDetailsAsync(id, GetPayrollEmployeeId(employee));

        if (payslip == null)
            return NotFound();

        return new JsonResult(payslip);
    }

    // =========================================================
    // DOWNLOAD PDF
    // =========================================================

    public async Task<IActionResult> OnGetDownloadPdfAsync(int id, CancellationToken ct)
    {
        if (await GetAccessAsync(ct) is not { CanViewSensitive: true, CanExport: true }) return Forbid();
        var employee = await GetCurrentEmployeeAsync();

        if (employee == null)
            return NotFound();

        var payslip = await BuildPayslipDetailsAsync(id, GetPayrollEmployeeId(employee));

        if (payslip == null)
            return NotFound();
        QuestPDF.Settings.License = LicenseType.Community;
        var companyName = string.IsNullOrWhiteSpace(payslip.CompanyName)
            ? Loc.T("Company")
            : payslip.CompanyName;

        var logo = await LoadLogoAsync(payslip.LogoUrl);

        // =====================================================
        // CREATE PDF
        // =====================================================

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);

                page.Margin(40);

                // Fallback fonts render Chinese labels when the host has a CJK font installed.
                page.DefaultTextStyle(x =>
                    x.FontSize(10)
                        .FontFamily(
                            "Arial",
                            "Noto Sans CJK SC",
                            "Noto Sans SC",
                            "Microsoft YaHei",
                            "SimSun"
                        )
                );

                // =================================================
                // HEADER
                // =================================================

                page.Header()
                    .Row(row =>
                    {
                        if (logo != null)
                            row.ConstantItem(80).Height(55).Image(logo).FitArea();

                        row.RelativeItem()
                            .PaddingLeft(logo != null ? 12 : 0)
                            .AlignMiddle()
                            .Column(column =>
                            {
                                column.Item().Text(companyName).Bold().FontSize(18);
                                column
                                    .Item()
                                    .Text(Loc.T("Payslip — {0} {1}", payslip.Month, payslip.Year))
                                    .FontSize(12)
                                    .FontColor("#64748B");
                            });
                    });
                // =================================================
                // CONTENT
                // =================================================

                page.Content()
                    .PaddingTop(25)
                    .Column(column =>
                    {
                        // =================================================
                        // EMPLOYEE INFORMATION
                        // =================================================

                        column.Item().Text(Loc.T("Employee Information")).Bold().FontSize(13);

                        column
                            .Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.ConstantColumn(120);
                                    columns.RelativeColumn();
                                });

                                table.Cell().Text(Loc.T("Employee")).Bold();
                                table.Cell().Text($"{payslip.EmployeeName} ({payslip.EmployeeId})");

                                table.Cell().Text(Loc.T("Department")).Bold();
                                table.Cell().Text(payslip.Department);

                                table.Cell().Text(Loc.T("Position")).Bold();
                                table.Cell().Text($"{payslip.Position}");

                                table.Cell().Text(Loc.T("Bank Name")).Bold();
                                table.Cell().Text(payslip.BankName);

                                table.Cell().Text(Loc.T("Bank Account Number")).Bold();
                                table.Cell().Text(payslip.BankAccountNumber);
                            });

                        // =================================================
                        // EARNINGS
                        // =================================================

                        column.Item().PaddingTop(25).LineHorizontal(1);

                        column.Item().PaddingTop(20).Text(Loc.T("Earnings")).Bold().FontSize(13);

                        column
                            .Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell().Text(Loc.T("Basic Salary"));

                                table.Cell().AlignRight().Text($"RM {payslip.BasicSalary:N2}");
                                var splitAllowance =
                                    payslip.TaxableAllowance + payslip.NonTaxableAllowance > 0m;
                                if (splitAllowance)
                                {
                                    if (payslip.TaxableAllowance > 0m)
                                    {
                                        table.Cell().Text("Allowances — taxable");
                                        table
                                            .Cell()
                                            .AlignRight()
                                            .Text($"RM {payslip.TaxableAllowance:N2}");
                                    }
                                    if (payslip.NonTaxableAllowance > 0m)
                                    {
                                        table.Cell().Text("Allowances — non-taxable");
                                        table
                                            .Cell()
                                            .AlignRight()
                                            .Text($"RM {payslip.NonTaxableAllowance:N2}");
                                    }
                                }
                                else
                                {
                                    table.Cell().Text("Fixed Allowance");
                                    table
                                        .Cell()
                                        .AlignRight()
                                        .Text($"RM {payslip.FixedAllowance:N2}");
                                }

                                if (payslip.Overtime > 0m)
                                {
                                    table.Cell().Text(Loc.T("Overtime"));
                                    table.Cell().AlignRight().Text($"RM {payslip.Overtime:N2}");
                                }

                                if (payslip.Bonus > 0m)
                                {
                                    table.Cell().Text(Loc.T("Bonus"));

                                    table.Cell().AlignRight().Text($"RM {payslip.Bonus:N2}");
                                }

                                var otherAllowances = payslip.FixedAllowance - payslip.TaxableAllowance - payslip.NonTaxableAllowance;
                                if (splitAllowance && otherAllowances > 0m)
                                {
                                    table.Cell().Text(Loc.T("Adjustments"));
                                    table.Cell().AlignRight().Text($"RM {otherAllowances:N2}");
                                }

                                table.Cell().PaddingTop(8).Text(Loc.T("Gross Pay")).Bold();

                                table
                                    .Cell()
                                    .PaddingTop(8)
                                    .AlignRight()
                                    .Text($"RM {payslip.GrossPay:N2}")
                                    .Bold();
                            });

                        // =================================================
                        // DEDUCTIONS
                        // =================================================

                        column
                            .Item()
                            .PaddingTop(25)
                            .Text(Loc.T("Deductions"))
                            .Bold()
                            .FontSize(13);

                        column
                            .Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell().Text(Loc.T("EPF — Employee"));

                                table.Cell().AlignRight().Text($"RM {payslip.EpfEmployee:N2}");

                                table.Cell().Text(Loc.T("SOCSO — Employee"));

                                table.Cell().AlignRight().Text($"RM {payslip.SocsoEmployee:N2}");

                                table.Cell().Text(Loc.T("EIS — Employee"));

                                table.Cell().AlignRight().Text($"RM {payslip.EisEmployee:N2}");

                                table.Cell().Text(Loc.T("PCB (Income Tax)"));

                                table.Cell().AlignRight().Text($"RM {payslip.Pcb:N2}");

                                if (payslip.UnpaidLeaveDeduction > 0m)
                                {
                                    table
                                        .Cell()
                                        .Text(
                                            Loc.T(
                                                "Unpaid Leave ({0} day(s))",
                                                payslip.UnpaidLeaveDays.ToString("0.##")
                                            )
                                        );

                                    table
                                        .Cell()
                                        .AlignRight()
                                        .Text($"RM {payslip.UnpaidLeaveDeduction:N2}");
                                }

                                if (payslip.TaxableDeductions + payslip.NonTaxableDeductions > 0m)
                                {
                                    if (payslip.TaxableDeductions > 0m)
                                    {
                                        table.Cell().Text("Other deductions — taxable");
                                        table
                                            .Cell()
                                            .AlignRight()
                                            .Text($"RM {payslip.TaxableDeductions:N2}");
                                    }
                                    if (payslip.NonTaxableDeductions > 0m)
                                    {
                                        table.Cell().Text("Other deductions — non-taxable");
                                        table
                                            .Cell()
                                            .AlignRight()
                                            .Text($"RM {payslip.NonTaxableDeductions:N2}");
                                    }
                                }
                                else if (payslip.OtherDeductions > 0m)
                                {
                                    table.Cell().Text(Loc.T("Other Deductions"));

                                    table
                                        .Cell()
                                        .AlignRight()
                                        .Text($"RM {payslip.OtherDeductions:N2}");
                                }

                                var deductionBreakdown = payslip.TaxableDeductions + payslip.NonTaxableDeductions;
                                var otherAdjustments = payslip.OtherDeductions - deductionBreakdown;
                                if (deductionBreakdown > 0m && otherAdjustments > 0m)
                                {
                                    table.Cell().Text(Loc.T("Adjustments"));
                                    table.Cell().AlignRight().Text($"RM {otherAdjustments:N2}");
                                }

                                table.Cell().PaddingTop(8).Text(Loc.T("Total Deductions")).Bold();

                                table
                                    .Cell()
                                    .PaddingTop(8)
                                    .AlignRight()
                                    .Text($"RM {payslip.TotalDeductions:N2}")
                                    .Bold();
                            });

                        // =================================================
                        // NET PAY
                        // =================================================

                        column
                            .Item()
                            .PaddingTop(25)
                            .Background("#DCFCE7")
                            .Padding(15)
                            .Row(row =>
                            {
                                row.RelativeItem().Text(Loc.T("Net Pay")).Bold().FontSize(14);

                                row.ConstantItem(150)
                                    .AlignRight()
                                    .Text($"RM {payslip.NetPay:N2}")
                                    .Bold()
                                    .FontSize(16);
                            });
                        column
                            .Item()
                            .PaddingTop(4)
                            .Text($"Net pay before PCB: RM {payslip.NetPay + payslip.Pcb:N2}")
                            .FontSize(8)
                            .FontColor("#64748B");

                        // PCB
                        if (payslip.TaxablePay > 0m)
                            column
                                .Item()
                                .PaddingTop(6)
                                .Text(
                                    $"Taxable pay used for PCB this month: RM {payslip.TaxablePay:N2}"
                                )
                                .FontSize(8)
                                .FontColor("#64748B");

                        // =================================================
                        // EMPLOYER CONTRIBUTIONS
                        // =================================================

                        column
                            .Item()
                            .PaddingTop(25)
                            .Text(Loc.T("Employer Contributions"))
                            .Bold()
                            .FontSize(13);

                        column
                            .Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell().Text(Loc.T("EPF — Employer"));

                                table.Cell().AlignRight().Text($"RM {payslip.EpfEmployer:N2}");

                                table.Cell().Text(Loc.T("SOCSO — Employer"));

                                table.Cell().AlignRight().Text($"RM {payslip.SocsoEmployer:N2}");

                                table.Cell().Text(Loc.T("EIS — Employer"));

                                table.Cell().AlignRight().Text($"RM {payslip.EisEmployer:N2}");
                            });

                        // =================================================
                        // YEAR TO DATE
                        // =================================================

                        column
                            .Item()
                            .PaddingTop(25)
                            .Text(Loc.T("Year to Date ({0})", payslip.Year))
                            .Bold()
                            .FontSize(13);

                        column
                            .Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell().Text(Loc.T("Gross"));

                                table.Cell().AlignRight().Text($"RM {payslip.YtdGross:N2}");

                                table.Cell().Text(Loc.T("EPF (Employee)"));

                                table.Cell().AlignRight().Text($"RM {payslip.YtdEpf:N2}");

                                table.Cell().Text(Loc.T("PCB"));

                                table.Cell().AlignRight().Text($"RM {payslip.YtdPcb:N2}");
                            });
                    });

                // =================================================
                // FOOTER
                // =================================================

                page.Footer()
                    .AlignCenter()
                    .Text(text =>
                    {
                        text.Span($"{companyName} · ");
                        text.Span($"Payslip {payslip.Month} {payslip.Year}");
                    });
            });
        });

        // =====================================================
        // GENERATE PDF
        // =====================================================

        byte[] pdfBytes = document.GeneratePdf();

        string fileName = $"Payslip-{payslip.Month}-{payslip.Year}-{payslip.EmployeeId}.pdf";

        return File(pdfBytes, "application/pdf", fileName);
    }

    // =========================================================
    // BUILD PAYSLIP DETAILS
    // =========================================================

    private async Task<PayslipDetails?> BuildPayslipDetailsAsync(int payslipId, long employeeId)
    {
        // ---------------------------------------------------------
        // 1. FIND PAYSLIP
        // ---------------------------------------------------------

        var payslip = await _context.Payslips.FirstOrDefaultAsync(x =>
            x.PayslipID == payslipId && x.EmployeeID == employeeId
        );

        if (payslip == null)
            return null;

        // ---------------------------------------------------------
        // 2. FIND PAYROLL RUN
        // ---------------------------------------------------------

        var payroll = await AvailablePayrollRuns.FirstOrDefaultAsync(x =>
            x.PayrollRunID == payslip.PayrollRunID
        );

        if (payroll == null)
            return null;

        // ---------------------------------------------------------
        // 3. FIND EMPLOYEE
        // ---------------------------------------------------------

        var employee = await _context.Employees.FirstOrDefaultAsync(x => x.Id == employeeId);

        if (employee == null)
            return null;

        var departmentName = await _context
            .Departments.AsNoTracking()
            .Where(d =>
                d.Id == employee.DepartmentId
                && d.CompanyId == employee.CompanyId
                && d.DeletedAt == null
            )
            .Select(d => d.DepartmentName)
            .FirstOrDefaultAsync();

        var bankAccount = await (
            from b in _context.EmployeeBankAccounts.AsNoTracking()
            join rv in _context.ReferenceValues.AsNoTracking().Where(r => r.DeletedAt == null)
                on b.BankNameId equals (long?)rv.Id
                into bankNames
            from rv in bankNames.DefaultIfEmpty()
            where b.EmployeeId == employee.Id && b.IsPrimary && b.DeletedAt == null
            select new
            {
                BankName = rv != null ? rv.ValueName : null,
                AccountNumberLast4 = b.AccountNumberLast4,
            }
        ).FirstOrDefaultAsync();

        var employeeInfo = await (
            from e in _context.Employees.AsNoTracking()
            join p in _context.Positions.AsNoTracking() on e.PositionId equals p.Id into positions
            from p in positions.DefaultIfEmpty()
            join d in _context.Departments.AsNoTracking()
                on e.DepartmentId equals d.Id
                into departments
            from d in departments.DefaultIfEmpty()
            where e.Id == employee.Id && e.CompanyId == employee.CompanyId
            select new
            {
                Position = p != null ? p.PositionTitle : null,
                Department = d != null ? d.DepartmentName : null,
            }
        ).FirstOrDefaultAsync();

        // ---------------------------------------------------------
        // 4. FIND PAYROLL ITEM
        // ---------------------------------------------------------

        var payrollItem = await _context.PayrollItems.FirstOrDefaultAsync(x =>
            x.PayrollRunId == payroll.PayrollRunID && x.EmployeeId == employeeId
        );

        // ---------------------------------------------------------
        // 5. GET YEAR
        // ---------------------------------------------------------

        int year = payroll.PayDate?.Year ?? DateTime.Today.Year;

        // =========================================================
        // 6. GET YEAR-TO-DATE PAYROLL ITEMS
        // =========================================================

        var ytdPayrollItems = await _context
            .PayrollItems.Join(
                CompanyPayrollRuns,
                item => item.PayrollRunId,
                run => run.PayrollRunID,
                (item, run) => new { Item = item, Run = run }
            )
            .Where(x =>
                x.Item.EmployeeId == employeeId && !x.Item.IsExcluded
                && x.Run.PayDate.HasValue
                && x.Run.PayDate.Value.Year == year
                && (payroll.PayDate == null || x.Run.PayDate <= payroll.PayDate)
                && (
                    x.Run.Status == "Approved"
                    || x.Run.Status == "Paid"
                    || x.Run.Status == "Bank File Sent" || x.Run.Status == "Bank File Generated"
                )
            )
            .Select(x => new
            {
                x.Item.GrossSalary,
                x.Item.EpfEmployee,
                x.Item.Pcb,
            })
            .ToListAsync();

        decimal ytdGross = ytdPayrollItems.Sum(x => x.GrossSalary);

        decimal ytdEpf = ytdPayrollItems.Sum(x => x.EpfEmployee);

        decimal ytdPcb = ytdPayrollItems.Sum(x => x.Pcb);

        //---------------------------------------------------------
        // EPF PERCENTAGE
        //---------------------------------------------------------

        var payrollSetup = await PayrollSettings.LoadAsync(_context, employee.CompanyId);

        var company = await _context
            .Companies.AsNoTracking()
            .Where(c => c.Id == employee.CompanyId)
            .Select(c => new { c.CompanyName, c.LogoUrl })
            .FirstOrDefaultAsync();
        // ---------------------------------------------------------
        // RETURN DETAILS
        // ---------------------------------------------------------

        return new PayslipDetails
        {
            Id = payslip.PayslipID,

            Month = payroll.PayPeriod,

            Year = year,

            EmployeeName = employee.FullName ?? "",

            EmployeeId = employee.EmployeeNo ?? "",

            Department = employeeInfo?.Department ?? Loc.T("N/A"),

            Position = employeeInfo?.Position ?? Loc.T("N/A"),

            BankName = bankAccount?.BankName ?? Loc.T("N/A"),

            BankAccountNumber =
                bankAccount == null
                    ? Loc.T("N/A")
                    : $"********{bankAccount.AccountNumberLast4 ?? "****"}",

            BasicSalary = payslip.BasicSalary,

            FixedAllowance = payslip.Allowances ?? 0m,

            Overtime = payslip.Overtime ?? 0m,

            Bonus = payslip.Bonus ?? 0m,

            GrossPay = payslip.GrossPay,

            UnpaidLeaveDays = payslip.UnpaidLeaveDays ?? 0m,

            UnpaidLeaveDeduction = payslip.UnpaidLeaveDeduction ?? 0m,

            OtherDeductions = payslip.OtherDeductions ?? payrollItem?.OtherDeductions ?? 0m,
            TaxableAllowance = payslip.TaxableAllowance ?? payrollItem?.TaxableAllowance ?? 0m,
            NonTaxableAllowance =
                payslip.NonTaxableAllowance ?? payrollItem?.NonTaxableAllowance ?? 0m,
            TaxableDeductions = payslip.TaxableDeductions ?? payrollItem?.TaxableDeductions ?? 0m,
            NonTaxableDeductions =
                payslip.NonTaxableDeductions ?? payrollItem?.NonTaxableDeductions ?? 0m,
            TaxablePay = payslip.TaxablePay ?? payrollItem?.TaxablePay ?? 0m,

            EpfEmployee = payslip.EPF_Deduction ?? 0m,

            SocsoEmployee = payslip.SOCSO_Deduction ?? 0m,

            EisEmployee = payrollItem?.EisEmployee ?? 0m,

            Pcb = payslip.PCB_Deduction ?? 0m,

            TotalDeductions = payslip.TotalDeductions,

            NetPay = payslip.NetPay,

            EpfEmployer = payrollItem?.EpfEmployer ?? 0m,

            SocsoEmployer = payrollItem?.SocsoEmployer ?? 0m,

            EisEmployer = payrollItem?.EisEmployer ?? 0m,

            YtdGross = ytdGross,

            YtdEpf = ytdEpf,

            YtdPcb = ytdPcb,

            Status = payroll.Status ?? "",

            EpfEmployeeRate = $"{(payrollSetup?.EpfEmployeeRate ?? 0.11m) * 100m:0.##}%",

            EpfEmployerRate =
                $"{GetEmployerEpfRate
                (payrollSetup, 
                payslip.BasicSalary + (payslip.Allowances ?? 0m) + (payslip.Overtime ?? 0m) + (payslip.Bonus ?? 0m))
                * 100m:0.##}%",

            CompanyName = company?.CompanyName ?? "",
            LogoUrl = company?.LogoUrl,
        };
    }

    // =========================================================
    // PAYSLIP HISTORY MODEL
    // =========================================================

    public class PayslipHistory
    {
        public int Id { get; set; }

        public string Month { get; set; } = "";

        public int Year { get; set; }

        public decimal Gross { get; set; }

        public decimal Deductions { get; set; }

        public decimal NetPay { get; set; }

        public string Status { get; set; } = "";
    }

    // =========================================================
    // PAYSLIP DETAILS MODEL
    // =========================================================

    public class PayslipDetails
    {
        public int Id { get; set; }

        public string Month { get; set; } = "";

        public int Year { get; set; }

        public string EmployeeName { get; set; } = "";

        public string EmployeeId { get; set; } = "";

        public string Position { get; set; } = "";

        public string BankName { get; set; } = "";

        public string BankAccountNumber { get; set; } = "";
        public decimal BasicSalary { get; set; }

        public decimal FixedAllowance { get; set; }

        public decimal Overtime { get; set; }

        public decimal Bonus { get; set; }

        public decimal GrossPay { get; set; }

        public decimal UnpaidLeaveDays { get; set; }

        public decimal UnpaidLeaveDeduction { get; set; }

        public decimal OtherDeductions { get; set; }

        public decimal EpfEmployee { get; set; }

        public decimal SocsoEmployee { get; set; }

        public decimal EisEmployee { get; set; }

        public decimal Pcb { get; set; }

        public decimal TotalDeductions { get; set; }

        public decimal NetPay { get; set; }

        public decimal EpfEmployer { get; set; }

        public decimal SocsoEmployer { get; set; }

        public decimal EisEmployer { get; set; }

        public decimal YtdGross { get; set; }

        public decimal YtdEpf { get; set; }

        public decimal YtdPcb { get; set; }

        public string Status { get; set; } = "";
        public string EpfEmployeeRate { get; set; } = "11%";

        public string EpfEmployerRate { get; set; } = "13%";
        public string CompanyName { get; set; } = "";
        public string? LogoUrl { get; set; }

        public decimal TaxableAllowance { get; set; }
        public decimal NonTaxableAllowance { get; set; }
        public decimal TaxableDeductions { get; set; }
        public decimal NonTaxableDeductions { get; set; }
        public decimal TaxablePay { get; set; }
        public string Department { get; set; } = "";
    }

    private static decimal GetEmployerEpfRate(PayrollSetup? setup, decimal epfWage)
    {
        if (setup == null)
            return 0.13m;

        return epfWage <= setup.EpfEmployerRateThreshold
            ? setup.EpfEmployerRateBelowThreshold
            : setup.EpfEmployerRateAboveThreshold;
    }
}
