using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsLogin.Pages.Payroll;

public class PayslipModel : PageModel
{
    // =========================================================
    // DB CONTEXT
    // =========================================================

    private readonly HrmsDbContext _context;
    private readonly IWebHostEnvironment _environment;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public PayslipModel(HrmsDbContext context, IWebHostEnvironment environment)
    {
        _context = context;
        _environment = environment;
    }

    private async Task<byte[]?> LoadLogoAsync(string? logoUrl)
    {
        if (string.IsNullOrWhiteSpace(logoUrl))
        {
            Console.WriteLine("Payslip logo URL is empty.");
            return null;
        }

        try
        {
            var clean = logoUrl.Split('?')[0].Trim();
            var ext = Path.GetExtension(clean).ToLowerInvariant();

            if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp"))
            {
                Console.WriteLine($"Unsupported payslip logo extension: {ext}");
                return null;
            }

            // Remote logo
            if (
                Uri.TryCreate(clean, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            )
            {
                Console.WriteLine($"Downloading payslip logo: {uri}");

                Console.WriteLine($"Logo URI created: {uri != null}");
                Console.WriteLine($"HTTP client available: {Http != null}");

                using var response = await Http.GetAsync(uri);

                Console.WriteLine($"HTTP response received: {response != null}");

                Console.WriteLine($"HTTP status: {(int)response.StatusCode}");

                Console.WriteLine($"Response content available: {response.Content != null}");

                response.EnsureSuccessStatusCode();

                var bytes = await response.Content.ReadAsByteArrayAsync();

                Console.WriteLine($"Logo bytes received: {bytes?.Length ?? 0}");

                return bytes is { Length: > 0 } ? bytes : null;
            }

            // Local logo
            if (_environment == null || string.IsNullOrWhiteSpace(_environment.WebRootPath))
            {
                Console.WriteLine("WebRootPath is unavailable.");
                return null;
            }

            var root = Path.GetFullPath(_environment.WebRootPath);

            var relativePath = clean
                .TrimStart('~', '/', '\\')
                .Replace('/', Path.DirectorySeparatorChar);

            if (
                relativePath.StartsWith(
                    $"wwwroot{Path.DirectorySeparatorChar}",
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                relativePath = relativePath[$"wwwroot{Path.DirectorySeparatorChar}".Length..];
            }

            var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));

            var relativeCheck = Path.GetRelativePath(root, fullPath);

            if (relativeCheck.StartsWith("..") || Path.IsPathRooted(relativeCheck))
            {
                Console.WriteLine("Payslip logo path is outside wwwroot.");
                return null;
            }

            if (!System.IO.File.Exists(fullPath))
            {
                Console.WriteLine($"Payslip logo file not found: {fullPath}");
                return null;
            }

            var localBytes = await System.IO.File.ReadAllBytesAsync(fullPath);

            Console.WriteLine($"Payslip local logo loaded: {localBytes.Length} bytes");

            return localBytes.Length > 0 ? localBytes : null;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Payslip logo loading failed:");
            Console.WriteLine(ex.ToString());
            return null;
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
        long? employeeId = null;
        var employeeClaim = User.FindFirstValue("employee_id");

        if (long.TryParse(employeeClaim, out var claimEmployeeId))
        {
            employeeId = claimEmployeeId;
        }
        else if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            employeeId = await _context
                .Users.Where(x => x.Id == userId)
                .Select(x => x.EmployeeId)
                .FirstOrDefaultAsync();
        }

        return employeeId.HasValue
            ? await _context.Employees.FirstOrDefaultAsync(x => x.Id == employeeId.Value)
            : null;
    }

    private static long GetPayrollEmployeeId(Employee employee)
    {
        return employee.Id;
    }

    // =========================================================
    // GET PAYSLIP PAGE
    // =========================================================

    public async Task OnGetAsync()
    {
        // ---------------------------------------------------------
        // GET CURRENT USER
        // ---------------------------------------------------------

        // ---------------------------------------------------------
        // DISPLAY USER INFORMATION
        // ---------------------------------------------------------
        var employee = await GetCurrentEmployeeAsync();

        if (employee == null)
            return;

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
                _context.PayrollRuns,
                payslip => payslip.PayrollRunID,
                payroll => payroll.PayrollRunID,
                (payslip, payroll) => new { Payslip = payslip, Payroll = payroll }
            )
            .Where(x =>
                x.Payroll.Status == "Approved"
                || x.Payroll.Status == "Paid"
                || x.Payroll.Status == "Bank File Sent"
            )
            .OrderByDescending(x => x.Payroll.PayDate)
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
                _context.PayrollRuns,
                payslip => payslip.PayrollRunID,
                payroll => payroll.PayrollRunID,
                (payslip, payroll) => new { Payslip = payslip, Payroll = payroll }
            )
            .Where(x =>
                x.Payroll.Status == "Approved"
                || x.Payroll.Status == "Paid"
                || x.Payroll.Status == "Bank File Sent"
            )
            .OrderByDescending(x => x.Payroll.PayDate)
            .ToListAsync();

        // =========================================================
        // YEAR-TO-DATE KPI TOTALS
        // Calculate from PayrollItems so payslip generation is
        // not required for a payroll run to count toward YTD.
        // =========================================================

        int currentYear = DateTime.Today.Year;

        var ytdPayrollItems = await _context
            .PayrollItems.Join(
                _context.PayrollRuns,
                item => item.PayrollRunId,
                run => run.PayrollRunID,
                (item, run) => new { Item = item, Run = run }
            )
            .Where(x =>
                x.Item.EmployeeId == payrollEmployeeId
                && x.Run.PayDate.HasValue
                && x.Run.PayDate.Value.Year == currentYear
                && (
                    x.Run.Status == "Approved"
                    || x.Run.Status == "Paid"
                    || x.Run.Status == "Bank File Sent"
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
    }

    // =========================================================
    // GENERATE PAYSLIP
    // =========================================================

    public async Task<IActionResult> OnPostGeneratePayslipAsync()
    {
        // ---------------------------------------------------------
        // 2. FIND EMPLOYEE
        // ---------------------------------------------------------

        var employee = await GetCurrentEmployeeAsync();

        if (employee == null)
        {
            TempData["Error"] = Loc.T("Your employee record could not be found.");

            return RedirectToPage();
        }

        // ---------------------------------------------------------
        // 3. FIND LATEST FINALIZED PAYROLL
        // ---------------------------------------------------------

        var payroll = await _context
            .PayrollRuns.Where(x =>
                x.Status == "Approved" || x.Status == "Paid" || x.Status == "Bank File Sent"
            )
            .OrderByDescending(x => x.PayDate)
            .FirstOrDefaultAsync();

        if (payroll == null)
        {
            TempData["Error"] = Loc.T(
                "There is currently no approved payroll available for payslip generation."
            );

            return RedirectToPage();
        }

        // ---------------------------------------------------------
        // 4. FIND THIS EMPLOYEE'S PAYROLL ITEM
        // ---------------------------------------------------------

        var payrollItem = await _context.PayrollItems.FirstOrDefaultAsync(x =>
            x.PayrollRunId == payroll.PayrollRunID && x.EmployeeId == GetPayrollEmployeeId(employee)
        );

        if (payrollItem == null)
        {
            TempData["Error"] = Loc.T(
                "Payroll information for your employee record could not be found."
            );

            return RedirectToPage();
        }

        // ---------------------------------------------------------
        // 5. CHECK FOR DUPLICATE PAYSLIP
        // ---------------------------------------------------------

        var existingPayslip = await _context.Payslips.FirstOrDefaultAsync(x =>
            x.PayrollRunID == payroll.PayrollRunID && x.EmployeeID == GetPayrollEmployeeId(employee)
        );

        if (existingPayslip != null)
        {
            TempData["Info"] = Loc.T(
                "Your payslip for {0} has already been generated.",
                payroll.PayPeriod
            );

            return RedirectToPage();
        }

        // ---------------------------------------------------------
        // 6. CREATE PAYSLIP
        // ---------------------------------------------------------

        var payslip = new Models.Payslip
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
        };
        // ---------------------------------------------------------
        // 7. SAVE
        // ---------------------------------------------------------

        _context.Payslips.Add(payslip);

        await _context.SaveChangesAsync();

        // ---------------------------------------------------------
        // 8. SUCCESS
        // ---------------------------------------------------------

        TempData["Success"] = Loc.T(
            "Payslip for {0} has been generated successfully.",
            payroll.PayPeriod
        );

        return RedirectToPage();
    }

    // =========================================================
    // VIEW PAYSLIP DETAILS
    // =========================================================

    public async Task<IActionResult> OnGetDetailsAsync(int id)
    {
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

    public async Task<IActionResult> OnGetDownloadPdfAsync(int id)
    {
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

                                if (!string.IsNullOrWhiteSpace(payslip.CompanyRegistrationNumber))
                                    column
                                        .Item()
                                        .Text(
                                            Loc.T(
                                                "Company No. {0}",
                                                payslip.CompanyRegistrationNumber
                                            )
                                        )
                                        .FontSize(9)
                                        .FontColor("#64748B");

                                if (!string.IsNullOrWhiteSpace(payslip.CompanyAddress))
                                    column
                                        .Item()
                                        .Text(
                                            payslip
                                                .CompanyAddress.Replace("\r", "")
                                                .Replace("\n", ", ")
                                        )
                                        .FontSize(9)
                                        .FontColor("#64748B");

                                if (!string.IsNullOrWhiteSpace(payslip.CompanyContact))
                                    column
                                        .Item()
                                        .Text(payslip.CompanyContact)
                                        .FontSize(9)
                                        .FontColor("#64748B");

                                column
                                    .Item()
                                    .Text(Loc.T("Payslip — {0} {1}", payslip.Month, payslip.Year))
                                    .FontSize(12)
                                    .FontColor("#64748B");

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

                                table.Cell().Text(Loc.T("Position")).Bold();

                                table.Cell().Text($"{payslip.Position} · {payslip.Location}");

                                table.Cell().Text(Loc.T("Bank")).Bold();

                                table.Cell().Text(payslip.Bank);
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
                                        table.Cell().Text(Loc.T("Allowances — taxable"));
                                        table
                                            .Cell()
                                            .AlignRight()
                                            .Text($"RM {payslip.TaxableAllowance:N2}");
                                    }
                                    if (payslip.NonTaxableAllowance > 0m)
                                    {
                                        table.Cell().Text(Loc.T("Allowances — non-taxable"));
                                        table
                                            .Cell()
                                            .AlignRight()
                                            .Text($"RM {payslip.NonTaxableAllowance:N2}");
                                    }
                                }
                                else
                                {
                                    table.Cell().Text(Loc.T("Fixed Allowance"));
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
                                        table.Cell().Text(Loc.T("Other deductions — taxable"));
                                        table
                                            .Cell()
                                            .AlignRight()
                                            .Text($"RM {payslip.TaxableDeductions:N2}");
                                    }
                                    if (payslip.NonTaxableDeductions > 0m)
                                    {
                                        table.Cell().Text(Loc.T("Other deductions — non-taxable"));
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
                            .Text(
                                Loc.T("Net pay before PCB: RM {0:N2}", payslip.NetPay + payslip.Pcb)
                            )
                            .FontSize(8)
                            .FontColor("#64748B");

                        // PCB
                        if (payslip.TaxablePay > 0m)
                            column
                                .Item()
                                .PaddingTop(6)
                                .Text(
                                    Loc.T(
                                        "Taxable pay used for PCB this month: RM {0:N2}",
                                        payslip.TaxablePay
                                    )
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
                        text.Span(Loc.T("Payslip {0} {1}", payslip.Month, payslip.Year));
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

        var payroll = await _context.PayrollRuns.FirstOrDefaultAsync(x =>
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

        var company = await _context
            .Companies.AsNoTracking()
            .Where(c => c.Id == employee.CompanyId)
            .Select(c => new
            {
                c.CompanyName,
                c.LogoUrl,
                c.RegistrationNumber,
                c.Address,
                c.Phone,
                c.Email,
            })
            .FirstOrDefaultAsync();

        // ---------------------------------------------------------
        // 4. FIND PAYROLL ITEM
        // ---------------------------------------------------------

        var payrollItem = await _context.PayrollItems.FirstOrDefaultAsync(x =>
            x.PayrollRunId == payroll.PayrollRunID && x.EmployeeId == employeeId
        );

        // ---------------------------------------------------------
        // 5. GET YEAR-TO-DATE PAYROLL ITEMS
        // =========================================================

        var yearText =
            payroll.PayPeriod.Length >= 4 ? payroll.PayPeriod[..4] : DateTime.Today.Year.ToString();
        int year = int.Parse(yearText);
        var ytdPayrollItems = await _context
            .PayrollItems.Join(
                _context.PayrollRuns,
                item => item.PayrollRunId,
                run => run.PayrollRunID,
                (item, run) => new { Item = item, Run = run }
            )
            .Where(x =>
                x.Item.EmployeeId == employeeId
                && x.Run.CompanyId == employee.CompanyId
                && x.Run.PayPeriod.StartsWith(yearText + "-")
                && string.Compare(x.Run.PayPeriod, payroll.PayPeriod) <= 0
                && (
                    x.Run.Status == "Approved"
                    || x.Run.Status == "Paid"
                    || x.Run.Status == "Bank File Sent"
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

            Position = "",

            Location = Loc.T("N/A"),

            Bank = Loc.T("N/A"),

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
            CompanyRegistrationNumber = company?.RegistrationNumber ?? "",
            CompanyAddress = company?.Address ?? "",
            CompanyContact = string.Join(
                " · ",
                new[] { company?.Phone, company?.Email }.Where(s => !string.IsNullOrWhiteSpace(s))
            ),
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

        public string Location { get; set; } = "";

        public string Bank { get; set; } = "";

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
        public string CompanyRegistrationNumber { get; set; } = "";
        public string CompanyAddress { get; set; } = "";
        public string CompanyContact { get; set; } = "";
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
