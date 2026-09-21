using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HQHRMS.Pages.HrPayroll.Payslips;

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

    public async Task OnGetAsync()
    {
        // ---------------------------------------------------------
        // GET CURRENT USER
        // ---------------------------------------------------------

        var user = await _userManager.GetUserAsync(User);

        if (user == null)
            return;


        // ---------------------------------------------------------
        // DISPLAY USER INFORMATION
        // ---------------------------------------------------------

        EmployeeName = user.FullName;


        // ---------------------------------------------------------
        // FIND EMPLOYEE
        // ---------------------------------------------------------

        var employee = await _context.Employees
            .FirstOrDefaultAsync(x => x.Email == user.Email);

        if (employee == null)
            return;

        EmployeeId = employee.EmployeeCode;
        JobTitle = employee.Position;


        // =========================================================
        // GET LATEST FINALIZED PAYROLL FOR THIS EMPLOYEE
        // =========================================================

        var latestPayslip = await _context.Payslips
            .Where(x =>
                x.EmployeeID == employee.EmployeeID)
            .Join(
                _context.PayrollRuns,
                payslip => payslip.PayrollRunID,
                payroll => payroll.PayrollRunID,
                (payslip, payroll) => new
                {
                    Payslip = payslip,
                    Payroll = payroll
                })
            .Where(x =>
                x.Payroll.Status == "Approved" ||
                x.Payroll.Status == "Paid" ||
                x.Payroll.Status == "Bank File Sent")
            .OrderByDescending(x => x.Payroll.PayDate)
            .FirstOrDefaultAsync();


        // ---------------------------------------------------------
        // LATEST PAYSLIP KPI
        // ---------------------------------------------------------

        if (latestPayslip != null)
        {
            LatestNetPay = latestPayslip.Payslip.NetPay;

            LatestMonth = latestPayslip.Payroll.PayPeriod;

            LatestPayDate =
                latestPayslip.Payroll.PayDate
                    ?.ToString("dd MMM yyyy") ?? "";
        }


        // =========================================================
        // GET EMPLOYEE PAYSLIP HISTORY
        // =========================================================

        var payslips = await _context.Payslips
            .Where(x =>
                x.EmployeeID == employee.EmployeeID)
            .Join(
                _context.PayrollRuns,
                payslip => payslip.PayrollRunID,
                payroll => payroll.PayrollRunID,
                (payslip, payroll) => new
                {
                    Payslip = payslip,
                    Payroll = payroll
                })
            .Where(x =>
                x.Payroll.Status == "Approved" ||
                x.Payroll.Status == "Paid" ||
                x.Payroll.Status == "Bank File Sent")
            .OrderByDescending(x => x.Payroll.PayDate)
            .ToListAsync();


        // =========================================================
        // CONVERT DATABASE RECORDS
        // =========================================================

        PayslipHistories = payslips
            .Select(x => new PayslipHistory
            {
                Id = x.Payslip.PayslipID,

                Month = x.Payroll.PayPeriod,

                Year = x.Payroll.PayDate?.Year
                       ?? DateTime.Today.Year,

                Gross = x.Payslip.GrossPay,

                Deductions = x.Payslip.TotalDeductions,

                NetPay = x.Payslip.NetPay,

                Status = x.Payroll.Status ?? ""
            })
            .ToList();
    }


    // =========================================================
    // GENERATE PAYSLIP
    // =========================================================

    public async Task<IActionResult> OnPostGeneratePayslipAsync()
    {
        // ---------------------------------------------------------
        // 1. GET CURRENT USER
        // ---------------------------------------------------------

        var user = await _userManager.GetUserAsync(User);

        if (user == null)
            return Unauthorized();


        // ---------------------------------------------------------
        // 2. FIND EMPLOYEE
        // ---------------------------------------------------------

        var employee = await _context.Employees
            .FirstOrDefaultAsync(x => x.Email == user.Email);

        if (employee == null)
        {
            TempData["Error"] =
                "Your employee record could not be found.";

            return RedirectToPage();
        }


        // ---------------------------------------------------------
        // 3. FIND LATEST FINALIZED PAYROLL
        // ---------------------------------------------------------

        var payroll = await _context.PayrollRuns
            .Where(x =>
                x.Status == "Approved" ||
                x.Status == "Paid" ||
                x.Status == "Bank File Sent")
            .OrderByDescending(x => x.PayDate)
            .FirstOrDefaultAsync();

        if (payroll == null)
        {
            TempData["Error"] =
                "There is currently no approved payroll available for payslip generation.";

            return RedirectToPage();
        }


        // ---------------------------------------------------------
        // 4. FIND THIS EMPLOYEE'S PAYROLL ITEM
        // ---------------------------------------------------------

        var payrollItem = await _context.PayrollItems
            .FirstOrDefaultAsync(x =>
                x.PayrollRunId == payroll.PayrollRunID &&
                x.EmployeeId == employee.EmployeeID);

        if (payrollItem == null)
        {
            TempData["Error"] =
                "Payroll information for your employee record could not be found.";

            return RedirectToPage();
        }


        // ---------------------------------------------------------
        // 5. CHECK FOR DUPLICATE PAYSLIP
        // ---------------------------------------------------------

        var existingPayslip = await _context.Payslips
            .FirstOrDefaultAsync(x =>
                x.PayrollRunID == payroll.PayrollRunID &&
                x.EmployeeID == employee.EmployeeID);

        if (existingPayslip != null)
        {
            TempData["Info"] =
                $"Your payslip for {payroll.PayPeriod} has already been generated.";

            return RedirectToPage();
        }


        // ---------------------------------------------------------
        // 6. CREATE PAYSLIP
        // ---------------------------------------------------------

        var payslip = new Models.Payslip
        {
            PayrollRunID = payroll.PayrollRunID,

            EmployeeID = employee.EmployeeID,

            BasicSalary = payrollItem.BasicSalary,

            Allowances = payrollItem.Allowance,

            Overtime = payrollItem.Overtime,

            GrossPay = payrollItem.GrossSalary,

            EPF_Deduction = payrollItem.EpfEmployee,

            SOCSO_Deduction = payrollItem.SocsoEmployee,

            PCB_Deduction = payrollItem.Pcb,

            TotalDeductions = payrollItem.TotalDeductions,

            NetPay = payrollItem.NetSalary
        };


        // ---------------------------------------------------------
        // 7. SAVE
        // ---------------------------------------------------------

        _context.Payslips.Add(payslip);

        await _context.SaveChangesAsync();


        // ---------------------------------------------------------
        // 8. SUCCESS
        // ---------------------------------------------------------

        TempData["Success"] =
            $"Payslip for {payroll.PayPeriod} has been generated successfully.";

        return RedirectToPage();
    }


    // =========================================================
    // VIEW PAYSLIP DETAILS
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


        QuestPDF.Settings.License =
            LicenseType.Community;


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
                                    .Text("Overtime");

                                table.Cell()
                                    .AlignRight()
                                    .Text(
                                        $"RM {payslip.Overtime:N2}");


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

        byte[] pdfBytes =
            document.GeneratePdf();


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
        // ---------------------------------------------------------
        // 1. FIND PAYSLIP
        // ---------------------------------------------------------

        var payslip = await _context.Payslips
            .FirstOrDefaultAsync(x =>
                x.PayslipID == payslipId &&
                x.EmployeeID == employeeId);

        if (payslip == null)
            return null;


        // ---------------------------------------------------------
        // 2. FIND PAYROLL RUN
        // ---------------------------------------------------------

        var payroll = await _context.PayrollRuns
            .FirstOrDefaultAsync(x =>
                x.PayrollRunID == payslip.PayrollRunID);

        if (payroll == null)
            return null;


        // ---------------------------------------------------------
        // 3. FIND EMPLOYEE
        // ---------------------------------------------------------

        var employee = await _context.Employees
            .FirstOrDefaultAsync(x =>
                x.EmployeeID == employeeId);

        if (employee == null)
            return null;


        // ---------------------------------------------------------
        // 4. FIND PAYROLL ITEM
        // ---------------------------------------------------------

        var payrollItem = await _context.PayrollItems
            .FirstOrDefaultAsync(x =>
                x.PayrollRunId == payroll.PayrollRunID &&
                x.EmployeeId == employeeId);


        // ---------------------------------------------------------
        // 5. GET YEAR
        // ---------------------------------------------------------

        int year =
            payroll.PayDate?.Year
            ?? DateTime.Today.Year;


        // ---------------------------------------------------------
        // 6. GET YTD PAYSLIPS
        // ---------------------------------------------------------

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
                x.Payroll.PayDate.Value.Year == year &&
                (
                    x.Payroll.Status == "Approved" ||
                    x.Payroll.Status == "Paid" ||
                    x.Payroll.Status == "Bank File Sent"
                ))
            .ToListAsync();


        // ---------------------------------------------------------
        // YTD GROSS
        // ---------------------------------------------------------

        decimal ytdGross =
            ytdPayslips.Sum(x =>
                x.Payslip.GrossPay);


        // ---------------------------------------------------------
        // YTD EPF
        // ---------------------------------------------------------

        decimal ytdEpf =
            ytdPayslips.Sum(x =>
                x.Payslip.EPF_Deduction ?? 0m);


        // ---------------------------------------------------------
        // YTD PCB
        // ---------------------------------------------------------

        decimal ytdPcb =
            ytdPayslips.Sum(x =>
                x.Payslip.PCB_Deduction ?? 0m);


        // ---------------------------------------------------------
        // RETURN DETAILS
        // ---------------------------------------------------------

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

            BasicSalary =
                payslip.BasicSalary,

            FixedAllowance =
                payslip.Allowances ?? 0m,

            Overtime =
                payslip.Overtime ?? 0m,

            GrossPay =
                payslip.GrossPay,

            EpfEmployee =
                payslip.EPF_Deduction ?? 0m,

            SocsoEmployee =
                payslip.SOCSO_Deduction ?? 0m,

            EisEmployee =
                payrollItem?.EisEmployee ?? 0m,

            Pcb =
                payslip.PCB_Deduction ?? 0m,

            TotalDeductions =
                payslip.TotalDeductions,

            NetPay =
                payslip.NetPay,

            EpfEmployer =
                payrollItem?.EpfEmployer ?? 0m,

            SocsoEmployer =
                payrollItem?.SocsoEmployer ?? 0m,

            EisEmployer =
                payrollItem?.EisEmployer ?? 0m,

            YtdGross =
                ytdGross,

            YtdEpf =
                ytdEpf,

            YtdPcb =
                ytdPcb,

            Status =
                payroll.Status ?? ""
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