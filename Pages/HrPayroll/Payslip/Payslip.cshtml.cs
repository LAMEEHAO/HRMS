using HQHRMS.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Models;

namespace HQHRMS.Pages.HrPayroll.Payslip;

public class PayslipModel : PageModel
{
    // =========================================================
    // DB CONTEXT
    // =========================================================

    private readonly HrmsDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public PayslipModel(
        HrmsDbContext context,
        UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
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


    // =========================================================
    // GET PAYSLIP PAGE
    // =========================================================

//for testing 
public async Task<IActionResult> OnPostResetToDraftAsync(int id)
{
    var payroll = await _context.PayrollRuns
        .FirstOrDefaultAsync(x => x.PayrollRunID == id);

    if (payroll == null)
        return NotFound();

    payroll.Status = "Draft";

    await _context.SaveChangesAsync();

    TempData["Success"] = "Payroll reset to Draft.";

    return RedirectToPage(new { id });
}


    public async Task OnGetAsync()
    {
        // Get currently logged-in user
        var user = await _userManager.GetUserAsync(User);

        if (user == null)
            return;

        // Display user's name
        EmployeeName = user.FullName;

        // Find matching employee using email
        var employee = await _context.Employees
            .FirstOrDefaultAsync(x => x.Email == user.Email);

        if (employee == null)
            return;

        EmployeeId = employee.EmployeeCode;
        JobTitle = employee.Position;


        // =====================================================
        // GET LATEST PAYROLL RUN
        // =====================================================

        var latestPayroll = await _context.PayrollRuns
            .OrderByDescending(x => x.PayDate)
            .FirstOrDefaultAsync();

        if (latestPayroll != null)
        {
            LatestMonth = latestPayroll.PayPeriod;

            // PayDate is nullable, so use ?. 
            LatestPayDate =
                latestPayroll.PayDate?.ToString("dd MMM yyyy") ?? "";

            // =================================================
            // GET LATEST NET PAY FOR CURRENT EMPLOYEE
            // =================================================

            LatestNetPay = await _context.Payslips
                .Where(x =>
                    x.EmployeeID == employee.EmployeeID &&
                    x.PayrollRunID == latestPayroll.PayrollRunID)
                .Select(x => x.NetPay)
                .FirstOrDefaultAsync();
        }


        // =====================================================
        // GET THIS EMPLOYEE'S PAYSLIPS
        // =====================================================

        var payslips = await _context.Payslips
            .Where(x => x.EmployeeID == employee.EmployeeID)
            .Join(
                _context.PayrollRuns,
                payslip => payslip.PayrollRunID,
                payroll => payroll.PayrollRunID,
                (payslip, payroll) => new
                {
                    Payslip = payslip,
                    Payroll = payroll
                })
            .OrderByDescending(x => x.Payroll.PayDate)
            .ToListAsync();


        // =====================================================
        // CONVERT DATABASE RECORDS INTO PAGE DATA
        // =====================================================

        PayslipHistories = payslips
            .Select(x => new PayslipHistory
            {
                Id = x.Payslip.PayslipID,

                // Example: "June 2026"
                Month = x.Payroll.PayPeriod,

                Gross = x.Payslip.GrossPay,

                Deductions = x.Payslip.TotalDeductions,

                NetPay = x.Payslip.NetPay,

                Status = x.Payroll.Status ?? ""
            })
            .ToList();
    }


    // =========================================================
    // VIEW / GET DETAILS
    // =========================================================

    public async Task<IActionResult> OnGetDetailsAsync(int id)
    {
        var user = await _userManager.GetUserAsync(User);

        if (user == null)
            return Unauthorized();

        var employee = await _context.Employees
            .FirstOrDefaultAsync(x => x.Email == user.Email);

        if (employee == null)
            return NotFound();

        var payslip = await BuildPayslipDetailsAsync(
            id,
            employee.EmployeeID);

        if (payslip == null)
            return NotFound();

        return new JsonResult(payslip);
    }


    // =========================================================
    // DOWNLOAD PDF
    // =========================================================

    public async Task<IActionResult> OnGetDownloadPdfAsync(int id)
    {
        var user = await _userManager.GetUserAsync(User);

        if (user == null)
            return Unauthorized();

        var employee = await _context.Employees
            .FirstOrDefaultAsync(x => x.Email == user.Email);

        if (employee == null)
            return NotFound();

        var payslip = await BuildPayslipDetailsAsync(
            id,
            employee.EmployeeID);

        if (payslip == null)
            return NotFound();

        QuestPDF.Settings.License = LicenseType.Community;


        // =====================================================
        // CREATE PDF
        // =====================================================

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(40);

                page.DefaultTextStyle(x =>
                    x.FontSize(10)
                     .FontFamily("Arial"));


                // =================================================
                // HEADER
                // =================================================

                page.Header()
                    .Element(header =>
                    {
                        header.Column(column =>
                        {
                            column.Item()
                                .Text("Original Intelligence Sdn Bhd")
                                .Bold()
                                .FontSize(18);

                            column.Item()
                                .Text(
                                    $"Payslip — {payslip.Month} {payslip.Year}")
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

                        column.Item()
                            .Text("Employee Information")
                            .Bold()
                            .FontSize(13);

                        column.Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.ConstantColumn(120);
                                    columns.RelativeColumn();
                                });

                                table.Cell()
                                    .Text("Employee")
                                    .Bold();

                                table.Cell()
                                    .Text(
                                        $"{payslip.EmployeeName} ({payslip.EmployeeId})");

                                table.Cell()
                                    .Text("Position")
                                    .Bold();

                                table.Cell()
                                    .Text(
                                        $"{payslip.Position} · {payslip.Location}");

                                table.Cell()
                                    .Text("Bank")
                                    .Bold();

                                table.Cell()
                                    .Text(payslip.Bank);
                            });


                        // =================================================
                        // EARNINGS
                        // =================================================

                        column.Item()
                            .PaddingTop(25)
                            .LineHorizontal(1);

                        column.Item()
                            .PaddingTop(20)
                            .Text("Earnings")
                            .Bold()
                            .FontSize(13);

                        column.Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell()
                                    .Text("Basic Salary");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.BasicSalary:N2}");

                                table.Cell()
                                    .Text("Fixed Allowance");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.FixedAllowance:N2}");

                                table.Cell()
                                    .PaddingTop(8)
                                    .Text("Gross Pay")
                                    .Bold();

                                table.Cell()
                                    .PaddingTop(8)
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.GrossPay:N2}")
                                    .Bold();
                            });


                        // =================================================
                        // DEDUCTIONS
                        // =================================================

                        column.Item()
                            .PaddingTop(25)
                            .Text("Deductions")
                            .Bold()
                            .FontSize(13);

                        column.Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell()
                                    .Text("EPF — Employee");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.EpfEmployee:N2}");

                                table.Cell()
                                    .Text("SOCSO — Employee");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.SocsoEmployee:N2}");

                                table.Cell()
                                    .Text("EIS — Employee");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.EisEmployee:N2}");

                                table.Cell()
                                    .Text("PCB (Income Tax)");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.Pcb:N2}");

                                table.Cell()
                                    .PaddingTop(8)
                                    .Text("Total Deductions")
                                    .Bold();

                                table.Cell()
                                    .PaddingTop(8)
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.TotalDeductions:N2}")
                                    .Bold();
                            });


                        // =================================================
                        // NET PAY
                        // =================================================

                        column.Item()
                            .PaddingTop(25)
                            .Background("#DCFCE7")
                            .Padding(15)
                            .Row(row =>
                            {
                                row.RelativeItem()
                                    .Text("Net Pay")
                                    .Bold()
                                    .FontSize(14);

                                row.ConstantItem(150)
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.NetPay:N2}")
                                    .Bold()
                                    .FontSize(16);
                            });


                        // =================================================
                        // EMPLOYER CONTRIBUTIONS
                        // =================================================

                        column.Item()
                            .PaddingTop(25)
                            .Text("Employer Contributions")
                            .Bold()
                            .FontSize(13);

                        column.Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell()
                                    .Text("EPF — Employer");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.EpfEmployer:N2}");

                                table.Cell()
                                    .Text("SOCSO — Employer");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.SocsoEmployer:N2}");

                                table.Cell()
                                    .Text("EIS — Employer");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.EisEmployer:N2}");
                            });


                        // =================================================
                        // YEAR TO DATE
                        // =================================================

                        column.Item()
                            .PaddingTop(25)
                            .Text(
                                $"Year to Date ({payslip.Year})")
                            .Bold()
                            .FontSize(13);

                        column.Item()
                            .PaddingTop(8)
                            .Table(table =>
                            {
                                table.ColumnsDefinition(columns =>
                                {
                                    columns.RelativeColumn();
                                    columns.ConstantColumn(120);
                                });

                                table.Cell()
                                    .Text("Gross");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.YtdGross:N2}");

                                table.Cell()
                                    .Text("EPF (Employee)");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.YtdEpf:N2}");

                                table.Cell()
                                    .Text("PCB");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.YtdPcb:N2}");
                            });
                    });


                // =================================================
                // FOOTER
                // =================================================

                page.Footer()
                    .AlignCenter()
                    .Text(text =>
                    {
                        text.Span(
                            "Original Intelligence Sdn Bhd · ");

                        text.Span(
                            $"Payslip {payslip.Month} {payslip.Year}");
                    });
            });
        });


        // =====================================================
        // GENERATE PDF
        // =====================================================

        byte[] pdfBytes = document.GeneratePdf();

        string fileName =
            $"Payslip-{payslip.Month}-{payslip.Year}-{payslip.EmployeeId}.pdf";

        return File(
            pdfBytes,
            "application/pdf",
            fileName);
    }


    // =========================================================
    // BUILD PAYSLIP DETAILS
    // =========================================================

    private async Task<PayslipDetails?> BuildPayslipDetailsAsync(
        int payslipId,
        int employeeId)
    {
        // =====================================================
        // 1. FIND PAYSLIP
        // =====================================================

        var payslip = await _context.Payslips
            .FirstOrDefaultAsync(x =>
                x.PayslipID == payslipId &&
                x.EmployeeID == employeeId);

        if (payslip == null)
            return null;


        // =====================================================
        // 2. FIND PAYROLL RUN
        // =====================================================

        var payroll = await _context.PayrollRuns
            .FirstOrDefaultAsync(x =>
                x.PayrollRunID == payslip.PayrollRunID);

        if (payroll == null)
            return null;


        // =====================================================
        // 3. FIND EMPLOYEE
        // =====================================================

        var employee = await _context.Employees
            .FirstOrDefaultAsync(x =>
                x.EmployeeID == employeeId);

        if (employee == null)
            return null;


        // =====================================================
        // 4. FIND PAYROLL ITEM
        // =====================================================

        var payrollItem = await _context.PayrollItems
            .FirstOrDefaultAsync(x =>
                x.PayrollRunId == payroll.PayrollRunID &&
                x.EmployeeId == employeeId);


        // =====================================================
        // 5. GET YEAR
        // =====================================================

        // PayDate is DateTime?, therefore use ?.Year
        int year =
            payroll.PayDate?.Year ?? DateTime.Today.Year;


        // =====================================================
        // 6. GET YTD PAYSLIPS
        // =====================================================

        var ytdPayslips = await _context.Payslips
            .Where(x =>
                x.EmployeeID == employeeId)
            .Join(
                _context.PayrollRuns,
                p => p.PayrollRunID,
                r => r.PayrollRunID,
                (p, r) => new
                {
                    Payslip = p,
                    Payroll = r
                })
            .Where(x =>
                x.Payroll.PayDate.HasValue &&
                x.Payroll.PayDate.Value.Year == year)
            .ToListAsync();


        // =====================================================
        // YTD GROSS
        // =====================================================

        decimal ytdGross =
            ytdPayslips.Sum(x =>
                x.Payslip.GrossPay);


        // =====================================================
        // 7. GET YTD PAYROLL ITEMS
        // =====================================================

        var ytdPayrollItems = await _context.PayrollItems
            .Where(x =>
                x.EmployeeId == employeeId)
            .Join(
                _context.PayrollRuns,
                item => item.PayrollRunId,
                run => run.PayrollRunID,
                (item, run) => new
                {
                    Item = item,
                    Run = run
                })
            .Where(x =>
                x.Run.PayDate.HasValue &&
                x.Run.PayDate.Value.Year == year)
            .ToListAsync();


        // =====================================================
        // YTD EPF
        // =====================================================

        decimal ytdEpf =
            ytdPayrollItems.Sum(x =>
                x.Item.EpfEmployee);


        // =====================================================
        // YTD PCB
        // =====================================================

        decimal ytdPcb =
            ytdPayrollItems.Sum(x =>
                x.Item.Pcb);


        // =====================================================
        // 8. RETURN PAYSLIP DETAILS
        // =====================================================
        return new PayslipDetails
        {
            Id = payslip.PayslipID,
            Month = payroll.PayPeriod,
            Year = year,

            EmployeeName = employee.FullName,
            EmployeeId = employee.EmployeeCode,
            Position = employee.Position,

            Location = "N/A",
            Bank = "N/A",

            BasicSalary = payslip.BasicSalary,
            FixedAllowance = payslip.Allowances ?? 0m,
            GrossPay = payslip.GrossPay,

            EpfEmployee = payrollItem?.EpfEmployee ?? 0m,
            SocsoEmployee = payrollItem?.SocsoEmployee ?? 0m,
            EisEmployee = payrollItem?.EisEmployee ?? 0m,
            Pcb = payrollItem?.Pcb ?? 0m,

            TotalDeductions = payslip.TotalDeductions,
            NetPay = payslip.NetPay,

            EpfEmployer = payrollItem?.EpfEmployer ?? 0m,
            SocsoEmployer = payrollItem?.SocsoEmployer ?? 0m,
            EisEmployer = payrollItem?.EisEmployer ?? 0m,

            YtdGross = ytdGross,
            YtdEpf = ytdEpf,
            YtdPcb = ytdPcb,

            Status = payroll.Status ?? ""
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

        public decimal GrossPay { get; set; }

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
    }
}