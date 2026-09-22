using HQHRMS.Data;
using HQHRMS.Models;
using HQHRMS.Models.Setup;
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

    public List<Employee> Employees { get; set; } = new();

    public List<SelectListItem> DepartmentOptions { get; set; } = new();

    public List<SelectListItem> ManagerOptions { get; set; } = new();

    public List<SelectListItem> CompanyOptions { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public Guid? SelectedCompanyId { get; set; }

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public bool IsSuccess { get; set; }

    [BindProperty]
    public EmployeeInputModel Input { get; set; } = new();

    public async Task OnGetAsync()
    {
        await LoadPageDataAsync();
    }

    public async Task<IActionResult> OnPostAddEmployeeAsync()
    {
        bool employeeCodeExists =
            await _context.Employees
                .AnyAsync(e => e.EmployeeCode == Input.EmployeeCode);

        if (employeeCodeExists)
        {
            ModelState.AddModelError(
                "Input.EmployeeCode",
                "This employee code already exists.");
        }

        bool emailExists =
            await _context.Employees
                .AnyAsync(e => e.Email == Input.Email);

        if (emailExists)
        {
            ModelState.AddModelError(
                "Input.Email",
                "This email is already registered.");
        }

        if (!ModelState.IsValid)
        {
            await LoadPageDataAsync();
            return Page();
        }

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
            SiteId = Input.SiteId,
            CompanyId = Input.CompanyId
        };

        _context.Employees.Add(employee);

        await _context.SaveChangesAsync();

        Message =
            $"Employee {employee.FullName} was added successfully.";

        IsSuccess = true;

        return RedirectToPage();
    }

    private async Task LoadPageDataAsync()
    {
        var employeeQuery =
            _context.Employees
                .Include(e => e.Company)
                .AsQueryable();

        // Apply company filter when a company is selected
        if (SelectedCompanyId.HasValue)
        {
            employeeQuery =
                employeeQuery.Where(
                    e => e.CompanyId == SelectedCompanyId.Value);
        }

        Employees =
            await employeeQuery
                .OrderBy(e => e.EmployeeID)
                .ToListAsync();

        DepartmentOptions =
            await _context.Departments
                .OrderBy(d => d.Name)
                .Select(d => new SelectListItem
                {
                    Value = d.DepartmentID.ToString(),
                    Text = d.Name
                })
                .ToListAsync();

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

        CompanyOptions =
            await _context.Set<Company>()
                .Where(c => c.IsActive)
                .OrderBy(c => c.Name)
                .Select(c => new SelectListItem
                {
                    Value = c.Id.ToString(),
                    Text = c.Name
                })
                .ToListAsync();
    }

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

        public Guid? CompanyId { get; set; }
    }
}