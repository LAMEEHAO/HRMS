using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace HQHRMS.Pages.EmployeeDetails.List;

public class EmployeeListModel : PageModel
{
    private readonly HrmsDbContext _context;

    public EmployeeListModel(HrmsDbContext context)
    {
        _context = context;
    }


    // =====================================================
    // EMPLOYEE LIST
    // =====================================================

    public List<Employee> Employees { get; set; } = new();


    // =====================================================
    // DROPDOWNS
    // =====================================================

    public List<SelectListItem> DepartmentOptions { get; set; } = new();

    public List<SelectListItem> ManagerOptions { get; set; } = new();


    // =====================================================
    // MESSAGE
    // =====================================================

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public bool IsSuccess { get; set; }


    // =====================================================
    // FORM
    // =====================================================

    [BindProperty]
    public EmployeeInputModel Input { get; set; } = new();


    // =====================================================
    // GET
    // =====================================================

    public async Task OnGetAsync()
    {
        await LoadPageDataAsync();
    }


    // =====================================================
    // ADD EMPLOYEE
    // =====================================================

    public async Task<IActionResult> OnPostAddEmployeeAsync()
    {
        // Check duplicate employee code

        bool employeeCodeExists =
            await _context.Employees
                .AnyAsync(e =>
                    e.EmployeeCode == Input.EmployeeCode);

        if (employeeCodeExists)
        {
            ModelState.AddModelError(
                "Input.EmployeeCode",
                "This employee code already exists.");
        }


        // Check duplicate email

        bool emailExists =
            await _context.Employees
                .AnyAsync(e =>
                    e.Email == Input.Email);

        if (emailExists)
        {
            ModelState.AddModelError(
                "Input.Email",
                "This email is already registered.");
        }


        // Stop if validation fails

        if (!ModelState.IsValid)
        {
            await LoadPageDataAsync();

            return Page();
        }


        // Create employee

        var employee = new Employee
        {
            EmployeeCode = Input.EmployeeCode.Trim(),

            FullName = Input.FullName.Trim(),

            Email = Input.Email.Trim(),

            DepartmentID = Input.DepartmentID,

            Position = Input.Position.Trim(),

            HireDate = Input.HireDate,

            BaseSalary = Input.BaseSalary,

            ManagerID = Input.ManagerID,

            Status = Input.Status,

            SiteId = Input.SiteId
        };


        // Save

        _context.Employees.Add(employee);

        await _context.SaveChangesAsync();


        // Success message

        Message =
            $"Employee {employee.FullName} was added successfully.";

        IsSuccess = true;


        return RedirectToPage();
    }


    // =====================================================
    // LOAD PAGE DATA
    // =====================================================

    private async Task LoadPageDataAsync()
    {
        // Employees

        Employees =
            await _context.Employees
                .OrderBy(e => e.EmployeeID)
                .ToListAsync();


        // Departments

        DepartmentOptions =
            await _context.Departments
                .OrderBy(d => d.Name)
                .Select(d => new SelectListItem
                {
                    Value = d.DepartmentID.ToString(),
                    Text = d.Name
                })
                .ToListAsync();


        // Managers

        ManagerOptions =
            await _context.Employees
                .Where(e => e.Status == "Active")
                .OrderBy(e => e.FullName)
                .Select(e => new SelectListItem
                {
                    Value = e.EmployeeID.ToString(),
                    Text = e.FullName
                })
                .ToListAsync();
    }


    // =====================================================
    // INPUT MODEL
    // =====================================================

    public class EmployeeInputModel
    {
        [Required]
        [Display(Name = "Employee Code")]
        public string EmployeeCode { get; set; } = "";


        [Required]
        [Display(Name = "Full Name")]
        public string FullName { get; set; } = "";


        [Required]
        [EmailAddress]
        public string Email { get; set; } = "";


        public int? DepartmentID { get; set; }


        [Required]
        public string Position { get; set; } = "";


        [Required]
        [DataType(DataType.Date)]
        public DateOnly HireDate { get; set; }
            = DateOnly.FromDateTime(DateTime.Today);


        [Range(0, 999999999)]
        [Display(Name = "Basic Salary")]
        public decimal BaseSalary { get; set; }


        public int? ManagerID { get; set; }


        public string Status { get; set; } = "Active";


        public int? SiteId { get; set; }
    }
}