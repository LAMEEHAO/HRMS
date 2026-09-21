using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

using HQHRMS.Data;
using HQHRMS.Models;
using HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

namespace HQHRMS.Pages.HrPayroll.Payroll;

public class PayrollModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly EpfCalculator _epf;
    private readonly SocsoCalculator _socso;
    private readonly EisCalculator _eis;
    private readonly PcbCalculator _pcb;

    public PayrollModel(
        HrmsDbContext context,
        EpfCalculator epf,
        SocsoCalculator socso,
        EisCalculator eis,
        PcbCalculator pcb)
    {
        _context = context;
        _epf = epf;
        _socso = socso;
        _eis = eis;
        _pcb = pcb;
    }

    public PayrollRun? Payroll { get; set; }

    public List<PayrollItem> PayrollItems { get; set; } = new();

    public string PayrollMonth { get; set; } = "";

    public int EmployeeCount { get; set; }

    public string PayDate { get; set; } = "";

    public decimal TotalGross { get; set; }

    public decimal EmployeeDeductions { get; set; }

    public decimal NetPayout { get; set; }

    public decimal EmployerContributions { get; set; }

    public string CurrentPayrollStatus { get; set; } = "Draft";

    public List<DepartmentPayroll> DepartmentCosts { get; set; } = new();

    public List<StatutoryPayment> StatutoryPayments { get; set; } = new();


    // =========================================================
    // LOAD PAYROLL
    // =========================================================

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id.HasValue)
        {
            Payroll = await _context.PayrollRuns
                .FirstOrDefaultAsync(x => x.PayrollRunID == id.Value);

            if (Payroll == null)
                return NotFound();
        }
        else
        {
            Payroll = await _context.PayrollRuns
                .OrderByDescending(x => x.PayrollRunID)
                .FirstOrDefaultAsync();
        }

        if (Payroll == null)
        {
            PayrollMonth = "No payroll run";
            PayDate = "-";
            CurrentPayrollStatus = "Draft";

            return Page();
        }

        PayrollMonth = Payroll.PayPeriod;

        PayDate =
            Payroll.PayDate?.ToString("dd MMM yyyy")
            ?? "-";

        CurrentPayrollStatus =
            Payroll.Status ?? "Draft";


        PayrollItems = await _context.PayrollItems
            .Where(x => x.PayrollRunId == Payroll.PayrollRunID)
            .ToListAsync();


        var payrollItems = PayrollItems;

        EmployeeCount =
            payrollItems.Count;


        TotalGross =
            payrollItems.Sum(x => x.GrossSalary);


        EmployeeDeductions =
            payrollItems.Sum(x => x.TotalDeductions);


        NetPayout =
            payrollItems.Sum(x => x.NetSalary);


        EmployerContributions =
            payrollItems.Sum(x => x.TotalEmployerContribution);


        LoadDepartmentCosts(payrollItems);

        LoadStatutoryPayments(payrollItems);

        return Page();
    }


    // =========================================================
    // APPROVE PAYROLL
    // =========================================================

    public async Task<IActionResult> OnPostApproveRunAsync(int id)
    {
        var payroll = await _context.PayrollRuns
            .Include(x => x.PayrollItems)
            .FirstOrDefaultAsync(
                x => x.PayrollRunID == id);


        if (payroll == null)
            return NotFound();


        if (payroll.Status != "Calculated" &&
            payroll.Status != "Validated")
        {
            TempData["Error"] =
                "Payroll must be calculated and validated before it can be approved.";

            return RedirectToPage(new { id });
        }


        if (payroll.PayrollItems == null ||
            !payroll.PayrollItems.Any())
        {
            TempData["Error"] =
                "Cannot approve payroll because there are no payroll items.";

            return RedirectToPage(new { id });
        }


        payroll.Status = "Approved";

        payroll.ApprovedAt =
            DateTime.Now;

        payroll.ApprovedBy =
            User.Identity?.Name ?? "HR";


        await _context.SaveChangesAsync();


        TempData["Success"] =
            $"Payroll for {payroll.PayPeriod} has been approved successfully.";


        return RedirectToPage(new { id });
    }


    // =========================================================
    // CALCULATE / GENERATE PAYROLL
    // =========================================================

    public async Task<IActionResult> OnPostGenerateAsync(int id)
    {
        var payroll = await _context.PayrollRuns
            .FirstOrDefaultAsync(
                x => x.PayrollRunID == id);


        if (payroll == null)
            return NotFound();


        // -----------------------------------------------------
        // Prevent modification of locked payroll
        // -----------------------------------------------------

        if (payroll.Status == "Approved" ||
            payroll.Status == "Bank File Sent")
        {
            TempData["Error"] =
                "This payroll can no longer be changed.";

            return RedirectToPage(new { id });
        }


        // -----------------------------------------------------
        // LOAD PAYROLL SETTINGS
        // -----------------------------------------------------

        var payrollSetups =
            await _context.PayrollSetup
                .FirstOrDefaultAsync();


        // If no setup record exists yet,
        // use the default values defined in PayrollSetup.cs

        if (payrollSetups == null)
        {
            payrollSetups =
                new PayrollSetup();
        }


        // -----------------------------------------------------
        // REMOVE EXISTING PAYROLL ITEMS
        // -----------------------------------------------------

        var existingItems =
            await _context.PayrollItems
                .Where(x =>
                    x.PayrollRunId ==
                    payroll.PayrollRunID)
                .ToListAsync();


        if (existingItems.Count > 0)
        {
            _context.PayrollItems
                .RemoveRange(existingItems);
        }


        // -----------------------------------------------------
        // LOAD ACTIVE EMPLOYEES
        // -----------------------------------------------------

        var employees =
            await _context.Employees

                .Where(e =>
                    e.Status == "Active" &&
                    e.DepartmentID.HasValue)

                .Join(
                    _context.Departments,

                    employee =>
                        employee.DepartmentID,

                    department =>
                        department.DepartmentID,

                    (employee, department) =>
                        new
                        {
                            Employee = employee,
                            DepartmentName =
                                department.Name
                        })

                .Where(x =>
                    x.Employee.Status == "Active")

                .ToListAsync();


        if (employees.Count == 0)
        {
            TempData["Error"] =
                "No active employees were found for payroll.";

            return RedirectToPage(
                new
                {
                    id = payroll.PayrollRunID
                });
        }


        // -----------------------------------------------------
        // CALCULATE EACH EMPLOYEE
        // -----------------------------------------------------

        foreach (var employeeData in employees)
        {
            var employee =
                employeeData.Employee;


            var item = new PayrollItem
            {
                PayrollRunId =
                    payroll.PayrollRunID,

                EmployeeId =
                    employee.EmployeeID,

                EmployeeName =
                    employee.FullName,

                EmployeeNumber =
                    employee.EmployeeCode,

                Department =
                    employeeData.DepartmentName,

                BasicSalary =
                    employee.BaseSalary,

                Allowance =
                    0m,

                Overtime =
                    0m,

                Bonus =
                    0m,

                OtherDeductions =
                    0m
            };


            // IMPORTANT:
            // PayrollSetup is passed into the calculation
            // so the latest settings are used.

            CalculatePayrollItem(
                item,
                payrollSetups);


            _context.PayrollItems.Add(item);
        }


        // -----------------------------------------------------
        // SAVE EMPLOYEE PAYROLL ITEMS
        // -----------------------------------------------------

        await _context.SaveChangesAsync();


        // -----------------------------------------------------
        // RELOAD PAYROLL ITEMS
        // -----------------------------------------------------

        var payrollItems =
            await _context.PayrollItems

                .Where(x =>
                    x.PayrollRunId ==
                    payroll.PayrollRunID)

                .ToListAsync();


        // -----------------------------------------------------
        // UPDATE PAYROLL TOTALS
        // -----------------------------------------------------

        payroll.EmployeeCount =
            payrollItems.Count;


        payroll.TotalGross =
            payrollItems.Sum(
                x => x.GrossSalary);


        payroll.TotalEmployeeDeductions =
            payrollItems.Sum(
                x => x.TotalDeductions);


        payroll.TotalNetPayout =
            payrollItems.Sum(
                x => x.NetSalary);


        payroll.TotalEmployerContributions =
            payrollItems.Sum(
                x => x.TotalEmployerContribution);


        // -----------------------------------------------------
        // STATUTORY TOTALS
        // -----------------------------------------------------

        payroll.TotalEpfEmployee =
            payrollItems.Sum(
                x => x.EpfEmployee);


        payroll.TotalEpfEmployer =
            payrollItems.Sum(
                x => x.EpfEmployer);


        payroll.TotalSocsoEmployee =
            payrollItems.Sum(
                x => x.SocsoEmployee);


        payroll.TotalSocsoEmployer =
            payrollItems.Sum(
                x => x.SocsoEmployer);


        payroll.TotalEisEmployee =
            payrollItems.Sum(
                x => x.EisEmployee);


        payroll.TotalEisEmployer =
            payrollItems.Sum(
                x => x.EisEmployer);


        payroll.TotalPcb =
            payrollItems.Sum(
                x => x.Pcb);


        // -----------------------------------------------------
        // UPDATE STATUS
        // -----------------------------------------------------

        payroll.Status =
            "Calculated";


        await _context.SaveChangesAsync();


        TempData["Success"] =
            $"Payroll for {payroll.PayPeriod} calculated successfully.";


        return RedirectToPage(
            new
            {
                id
            });
    }


    // =========================================================
    // GENERATE BANK FILE
    // =========================================================

    public async Task<IActionResult> OnPostGenerateBankFileAsync(int id)
    {
        var payroll =
            await _context.PayrollRuns

                .FirstOrDefaultAsync(
                    x => x.PayrollRunID == id);


        if (payroll == null)
            return NotFound();


        if (payroll.Status != "Approved")
        {
            TempData["Error"] =
                "Only an approved payroll can generate a bank file.";

            return RedirectToPage(
                new
                {
                    id
                });
        }


        // Actual bank file generation will go here.

        payroll.Status =
            "Bank File Generated";


        await _context.SaveChangesAsync();


        TempData["Success"] =
            "Bank file generated successfully.";


        return RedirectToPage(
            new
            {
                id
            });
    }


    // =========================================================
    // SEND BANK FILE
    // =========================================================

    public async Task<IActionResult> OnPostSendBankFileAsync(int id)
    {
        var payroll =
            await _context.PayrollRuns

                .FirstOrDefaultAsync(
                    x => x.PayrollRunID == id);


        if (payroll == null)
            return NotFound();


        if (payroll.Status != "Bank File Generated")
        {
            TempData["Error"] =
                "The bank file must be generated before it can be sent.";

            return RedirectToPage(
                new
                {
                    id
                });
        }


        // Actual bank transmission/integration will go here.

        payroll.Status =
            "Bank File Sent";


        await _context.SaveChangesAsync();


        TempData["Success"] =
            "Bank file marked as sent successfully.";


        return RedirectToPage(
            new
            {
                id
            });
    }


    // =========================================================
    // CALCULATE INDIVIDUAL PAYROLL ITEM
    // =========================================================

    private void CalculatePayrollItem(
        PayrollItem item,
        PayrollSetup settings)
    {
        // -----------------------------------------------------
        // GROSS SALARY
        // -----------------------------------------------------

        item.GrossSalary =
            item.BasicSalary +
            item.Allowance +
            item.Overtime +
            item.Bonus;


        // -----------------------------------------------------
        // EPF / KWSP
        // -----------------------------------------------------

        var epf =
            _epf.Calculate(
                item.GrossSalary,

                isMalaysianOrPr: true,

                ageUnder60: true,

                settings);


        item.EpfEmployee =
            epf.Employee;


        item.EpfEmployer =
            epf.Employer;


        // -----------------------------------------------------
        // SOCSO / PERKESO
        // -----------------------------------------------------

        var socso =
            _socso.Calculate(
                item.GrossSalary,
                settings);


        item.SocsoEmployee =
            socso.Employee;


        item.SocsoEmployer =
            socso.Employer;


        // -----------------------------------------------------
        // EIS
        // -----------------------------------------------------

        var eis =
            _eis.Calculate(
                item.GrossSalary,
                settings);


        item.EisEmployee =
            eis.Employee;


        item.EisEmployer =
            eis.Employer;


        // -----------------------------------------------------
        // PCB / LHDN
        // -----------------------------------------------------

        item.Pcb =
            _pcb.Calculate(
                item.GrossSalary,
                item.EpfEmployee,
                settings);


        // -----------------------------------------------------
        // TOTAL EMPLOYEE DEDUCTIONS
        // -----------------------------------------------------

        item.TotalDeductions =
            item.EpfEmployee +
            item.SocsoEmployee +
            item.EisEmployee +
            item.Pcb +
            item.OtherDeductions;


        // -----------------------------------------------------
        // NET SALARY
        // -----------------------------------------------------

        item.NetSalary =
            item.GrossSalary -
            item.TotalDeductions;


        // -----------------------------------------------------
        // EMPLOYER CONTRIBUTIONS
        // -----------------------------------------------------

        item.TotalEmployerContribution =
            item.EpfEmployer +
            item.SocsoEmployer +
            item.EisEmployer;
    }


    // =========================================================
    // DEPARTMENT COSTS
    // =========================================================

    private void LoadDepartmentCosts(
        List<PayrollItem> payrollItems)
    {
        DepartmentCosts =
            payrollItems

                .GroupBy(
                    x => x.Department)

                .Select(group =>
                    new DepartmentPayroll
                    {
                        Department =
                            group.Key,

                        Amount =
                            group.Sum(
                                x => x.GrossSalary)
                    })

                .OrderByDescending(
                    x => x.Amount)

                .ToList();
    }


    // =========================================================
    // STATUTORY PAYMENTS
    // =========================================================

    private void LoadStatutoryPayments(
        List<PayrollItem> payrollItems)
    {
        decimal epf =
            payrollItems.Sum(
                x =>
                    x.EpfEmployee +
                    x.EpfEmployer);


        decimal socso =
            payrollItems.Sum(
                x =>
                    x.SocsoEmployee +
                    x.SocsoEmployer);


        decimal eis =
            payrollItems.Sum(
                x =>
                    x.EisEmployee +
                    x.EisEmployer);


        decimal pcb =
            payrollItems.Sum(
                x => x.Pcb);


        string dueDate =
            Payroll?.PayDate?
                .AddMonths(1)
                .ToString("dd MMM yyyy")
            ?? "-";


        StatutoryPayments =
            new List<StatutoryPayment>
            {
                new StatutoryPayment
                {
                    Name =
                        "EPF (KWSP)",

                    Amount =
                        epf,

                    DueDate =
                        dueDate
                },

                new StatutoryPayment
                {
                    Name =
                        "SOCSO (PERKESO)",

                    Amount =
                        socso,

                    DueDate =
                        dueDate
                },

                new StatutoryPayment
                {
                    Name =
                        "EIS",

                    Amount =
                        eis,

                    DueDate =
                        dueDate
                },

                new StatutoryPayment
                {
                    Name =
                        "PCB (LHDN)",

                    Amount =
                        pcb,

                    DueDate =
                        dueDate
                }
            };
    }


    // =========================================================
    // DEPARTMENT PAYROLL MODEL
    // =========================================================

    public class DepartmentPayroll
    {
        public string Department { get; set; } = "";

        public decimal Amount { get; set; }

        public decimal AmountInThousands =>
            Amount / 1000m;
    }


    // =========================================================
    // STATUTORY PAYMENT MODEL
    // =========================================================

    public class StatutoryPayment
    {
        public string Name { get; set; } = "";

        public decimal Amount { get; set; }

        public string DueDate { get; set; } = "";
    }
}