using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

using HQHRMS.Data;
using HQHRMS.Models;
using HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

namespace HQHRMS.Pages.HrPayroll.Payroll;

public class PayrollModel : PageModel
{
    // =========================================================
    // PRIVATE FIELDS
    // =========================================================

    private readonly HrmsDbContext _context;
    private readonly EpfCalculator _epf;
    private readonly SocsoCalculator _socso;
    private readonly EisCalculator _eis;
    private readonly PcbCalculator _pcb;


    // =========================================================
    // CONSTRUCTOR
    // =========================================================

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


    // =========================================================
    // PAYROLL INFORMATION
    // =========================================================

    public PayrollRun? Payroll { get; set; }

    public List<PayrollItem> PayrollItems { get; set; } = new();

    public string PayrollMonth { get; set; } = "";

    public int EmployeeCount { get; set; }

    public string PayDate { get; set; } = "";


    // =========================================================
    // PAYROLL SUMMARY
    // =========================================================

    public decimal TotalGross { get; set; }

    public decimal EmployeeDeductions { get; set; }

    public decimal NetPayout { get; set; }

    public decimal EmployerContributions { get; set; }


    // =========================================================
    // PAYROLL STATUS
    // =========================================================

    public string CurrentPayrollStatus { get; set; } = "Draft";


    // =========================================================
    // DASHBOARD DATA
    // =========================================================

    public List<DepartmentPayroll> DepartmentCosts { get; set; }
        = new();

    public List<StatutoryPayment> StatutoryPayments { get; set; }
        = new();


    // =========================================================
    // GET
    // =========================================================

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        // -----------------------------------------------------
        // Get payroll run
        // -----------------------------------------------------

        if (id.HasValue)
        {
            Payroll = await _context.PayrollRuns
                .FirstOrDefaultAsync(x =>
                    x.PayrollRunID == id.Value);

            if (Payroll == null)
                return NotFound();
        }
        else
        {
            // Get latest payroll run
            Payroll = await _context.PayrollRuns
                .OrderByDescending(x => x.PayrollRunID)
                .FirstOrDefaultAsync();
        }


        // -----------------------------------------------------
        // No payroll run exists
        // -----------------------------------------------------

        if (Payroll == null)
        {
            PayrollMonth = "No payroll run";
            PayDate = "-";
            CurrentPayrollStatus = "Draft";

            return Page();
        }


        // -----------------------------------------------------
        // Payroll header
        // -----------------------------------------------------

        PayrollMonth = Payroll.PayPeriod;

        PayDate = Payroll.PayDate?.ToString("dd MMM yyyy") ?? "-";

        CurrentPayrollStatus =
            Payroll.Status ?? "Draft";


        // -----------------------------------------------------
        // Load payroll items
        // -----------------------------------------------------

        PayrollItems = await _context.PayrollItems
            .Where(x =>
                x.PayrollRunId ==
                Payroll.PayrollRunID)
            .ToListAsync();

        var payrollItems = PayrollItems;
        // -----------------------------------------------------
        // Employee count
        // -----------------------------------------------------

        EmployeeCount =
            payrollItems.Count;


        // -----------------------------------------------------
        // Company totals
        // -----------------------------------------------------

        TotalGross =
            payrollItems.Sum(x =>
                x.GrossSalary);

        EmployeeDeductions =
            payrollItems.Sum(x =>
                x.TotalDeductions);

        NetPayout =
            payrollItems.Sum(x =>
                x.NetSalary);

        EmployerContributions =
            payrollItems.Sum(x =>
                x.TotalEmployerContribution);


        // -----------------------------------------------------
        // Department costs
        // -----------------------------------------------------

        LoadDepartmentCosts(
            payrollItems);


        // -----------------------------------------------------
        // Statutory payments
        // -----------------------------------------------------

        LoadStatutoryPayments(
            payrollItems);


        return Page();
    }


    //==========================================================
    //APPROVE RUN
    //==========================================================

    public async Task<IActionResult> OnPostApproveRunAsync(int id)
    {
        var payroll = await _context.PayrollRuns
            .Include(x => x.PayrollItems)
            .FirstOrDefaultAsync(x => x.PayrollRunID == id);

        if (payroll == null)
        {
            return NotFound();
        }

        // Payroll must be calculated before approval
        if (payroll.Status != "Calculated" &&
            payroll.Status != "Validated")
        {
            TempData["Error"] =
                "Payroll must be calculated and validated before it can be approved.";

            return RedirectToPage(new { id });
        }

        // Do not approve an empty payroll
        if (payroll.PayrollItems == null ||
            !payroll.PayrollItems.Any())
        {
            TempData["Error"] =
                "Cannot approve payroll because there are no payroll items.";

            return RedirectToPage(new { id });
        }

        // ==========================================
        // APPROVE PAYROLL
        // ==========================================

        payroll.Status = "Approved";
        payroll.ApprovedAt = DateTime.Now;

        // Replace this later with the logged-in HR user's name
        payroll.ApprovedBy = User.Identity?.Name ?? "HR";

        await _context.SaveChangesAsync();

        TempData["Success"] =
            $"Payroll for {payroll.PayPeriod} has been approved successfully.";

        return RedirectToPage(new { id });
    }


    // =========================================================
    // GENERATE PAYROLL
    // =========================================================

    public async Task<IActionResult> OnPostGenerateAsync(
        int id)
    {

        //TEMP
        TempData["Success"] = $"Generate handler reached. Payroll ID = {id}";


        // -----------------------------------------------------
        // Find payroll run
        // -----------------------------------------------------

        var payroll = await _context.PayrollRuns
            .FirstOrDefaultAsync(x =>
                x.PayrollRunID == id);

        if (payroll == null)
            return NotFound();


        // -----------------------------------------------------
        // Prevent changing approved payroll
        // -----------------------------------------------------

        if (payroll.Status == "Approved" ||
           payroll.Status == "Bank File Sent")
        {
            TempData["Error"] = "This payroll can no longer be changed.";
            return RedirectToPage(new { id });
        }


        // -----------------------------------------------------
        // Remove existing payroll items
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
        // Get active employees + department
        // -----------------------------------------------------

        var employees =
            await _context.Employees
                .Where(e => e.Status == "Active" && e.DepartmentID.HasValue)
                .Join(
                    _context.Departments,

                    employee =>
                        employee.DepartmentID,

                    department =>
                        department.DepartmentID,

                    (employee, department) => new
                    {
                        Employee = employee,
                        DepartmentName =
                            department.Name
                    })
                .Where(x =>
                    x.Employee.Status ==
                    "Active")
                .ToListAsync();

        //TEMP

        if (employees.Count == 0)
        {
            TempData["Error"] = "No active employees were found for payroll.";
            return RedirectToPage(new { id = payroll.PayrollRunID });
        }

        // -----------------------------------------------------
        // Create payroll item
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

                // Currently zero because your
                // current Employee model does not
                // contain separate allowance data.
                Allowance = 0m,

                Overtime = 0m,

                Bonus = 0m,

                OtherDeductions = 0m
            };


            // -------------------------------------------------
            // CALCULATE THIS EMPLOYEE
            // -------------------------------------------------

            CalculatePayrollItem(item);


            // -------------------------------------------------
            // Add to database
            // -------------------------------------------------

            _context.PayrollItems.Add(item);
        }


        // -----------------------------------------------------
        // Save payroll items
        // -----------------------------------------------------

        await _context.SaveChangesAsync();


        // -----------------------------------------------------
        // Recalculate company totals
        // -----------------------------------------------------

        var payrollItems =
            await _context.PayrollItems
                .Where(x =>
                    x.PayrollRunId ==
                    payroll.PayrollRunID)
                .ToListAsync();


        payroll.EmployeeCount =
            payrollItems.Count;

        payroll.TotalGross =
            payrollItems.Sum(x =>
                x.GrossSalary);

        payroll.TotalEmployeeDeductions =
            payrollItems.Sum(x =>
                x.TotalDeductions);

        payroll.TotalNetPayout =
            payrollItems.Sum(x =>
                x.NetSalary);

        payroll.TotalEmployerContributions =
            payrollItems.Sum(x =>
                x.TotalEmployerContribution);


        // -----------------------------------------------------
        // Statutory totals
        // -----------------------------------------------------

        payroll.TotalEpfEmployee =
            payrollItems.Sum(x =>
                x.EpfEmployee);

        payroll.TotalEpfEmployer =
            payrollItems.Sum(x =>
                x.EpfEmployer);

        payroll.TotalSocsoEmployee =
            payrollItems.Sum(x =>
                x.SocsoEmployee);

        payroll.TotalSocsoEmployer =
            payrollItems.Sum(x =>
                x.SocsoEmployer);

        payroll.TotalEisEmployee =
            payrollItems.Sum(x =>
                x.EisEmployee);

        payroll.TotalEisEmployer =
            payrollItems.Sum(x =>
                x.EisEmployer);

        payroll.TotalPcb =
            payrollItems.Sum(x =>
                x.Pcb);


        // -----------------------------------------------------
        // Update status
        // -----------------------------------------------------

        payroll.Status = "Calculated";

        await _context.SaveChangesAsync();

        TempData["Success"] =
            $"Payroll for {payroll.PayPeriod} calculated successfully.";

        return RedirectToPage(new { id });
    }

    //==========================================================
    //BANK FILE HANDLER
    //==========================================================

    public async Task<IActionResult> OnPostGenerateBankFileAsync(int id)
    {
        var payroll = await _context.PayrollRuns
            .FirstOrDefaultAsync(x => x.PayrollRunID == id);

        if (payroll == null)
        {
            return NotFound();
        }

        if (payroll.Status != "Approved")
        {
            TempData["Error"] =
                "Only an approved payroll can generate a bank file.";

            return RedirectToPage(new { id });
        }

        // ==========================================
        // BANK FILE GENERATION
        // ==========================================

        // Actual bank file generation will go here.

        payroll.Status = "Bank File Generated";

        await _context.SaveChangesAsync();

        TempData["Success"] =
            "Bank file generated successfully.";

        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostSendBankFileAsync(int id)
    {
        var payroll = await _context.PayrollRuns
            .FirstOrDefaultAsync(x => x.PayrollRunID == id);

        if (payroll == null)
        {
            return NotFound();
        }

        if (payroll.Status != "Bank File Generated")
        {
            TempData["Error"] =
                "The bank file must be generated before it can be sent.";

            return RedirectToPage(new { id });
        }

        // ==========================================
        // BANK FILE SENDING
        // ==========================================

        // Actual bank transmission/integration will go here.

        payroll.Status = "Bank File Sent";

        await _context.SaveChangesAsync();

        TempData["Success"] =
            "Bank file marked as sent successfully.";

        return RedirectToPage(new { id });
    }


    // =========================================================
    // CALCULATE INDIVIDUAL PAYROLL ITEM
    // =========================================================

    private void CalculatePayrollItem(
        PayrollItem item)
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
        // EPF
        // -----------------------------------------------------

        var epf =
            _epf.Calculate(
                item.GrossSalary,
                isMalaysianOrPr: true,
                ageUnder60: true);

        item.EpfEmployee =
            epf.Employee;

        item.EpfEmployer =
            epf.Employer;


        // -----------------------------------------------------
        // SOCSO
        // -----------------------------------------------------

        var socso =
            _socso.Calculate(
                item.GrossSalary);

        item.SocsoEmployee =
            socso.Employee;

        item.SocsoEmployer =
            socso.Employer;


        // -----------------------------------------------------
        // EIS
        // -----------------------------------------------------

        var eis =
            _eis.Calculate(
                item.GrossSalary);

        item.EisEmployee =
            eis.Employee;

        item.EisEmployer =
            eis.Employer;


        // -----------------------------------------------------
        // PCB
        // -----------------------------------------------------

        item.Pcb =
            _pcb.Calculate(
                item.GrossSalary,
                item.EpfEmployee);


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
                .GroupBy(x =>
                    x.Department)

                .Select(group =>
                    new DepartmentPayroll
                    {
                        Department =
                            group.Key,

                        Amount =
                            group.Sum(x =>
                                x.GrossSalary)
                    })

                .OrderByDescending(x =>
                    x.Amount)

                .ToList();
    }


    // =========================================================
    // STATUTORY PAYMENTS
    // =========================================================

    private void LoadStatutoryPayments(
        List<PayrollItem> payrollItems)
    {
        decimal epf =
            payrollItems.Sum(x =>
                x.EpfEmployee +
                x.EpfEmployer);

        decimal socso =
            payrollItems.Sum(x =>
                x.SocsoEmployee +
                x.SocsoEmployer);

        decimal eis =
            payrollItems.Sum(x =>
                x.EisEmployee +
                x.EisEmployer);

        decimal pcb =
            payrollItems.Sum(x =>
                x.Pcb);


        string dueDate = Payroll?.PayDate?.AddMonths(1)
            .ToString("dd MMM yyyy") ?? "-";


        StatutoryPayments =
            new List<StatutoryPayment>
            {
                new StatutoryPayment
                {
                    Name = "EPF (KWSP)",
                    Amount = epf,
                    DueDate = dueDate
                },

                new StatutoryPayment
                {
                    Name = "SOCSO (PERKESO)",
                    Amount = socso,
                    DueDate = dueDate
                },

                new StatutoryPayment
                {
                    Name = "EIS",
                    Amount = eis,
                    DueDate = dueDate
                },

                new StatutoryPayment
                {
                    Name = "PCB (LHDN)",
                    Amount = pcb,
                    DueDate = dueDate
                }
            };
    }


    // =========================================================
    // DEPARTMENT MODEL
    // =========================================================

    public class DepartmentPayroll
    {
        public string Department { get; set; } = "";

        public decimal Amount { get; set; }

        public decimal AmountInThousands =>
            Amount / 1000m;
    }


    // =========================================================
    // STATUTORY MODEL
    // =========================================================

    public class StatutoryPayment
    {
        public string Name { get; set; } = "";

        public decimal Amount { get; set; }

        public string DueDate { get; set; } = "";
    }
}
