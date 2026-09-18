using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace HQHRMS.Pages.EmployeeDetails.Profile;

public class EmployeeProfileModel : PageModel
{
    private readonly HrmsDbContext _context;
    public EmployeeProfileModel(HrmsDbContext context)
    {
        _context = context;
    }
    public List<Employee> Employees;

    // This property holds the data sent to the HTML page
    public Employee Employee { get; set; }

    // Change 'string id' to 'int id' if your EmployeeID is an integer
    public async Task<IActionResult> OnGetAsync(int id)
    {
        if (int.IsNegative(id))
        {
            return NotFound();
        }

        // Fetch the employee and any related data
        Employee = await _context.Employees
            .Include(e => e.Department) // Uncomment if you want to pull in related Department data
            .Include(e => e.Manager)    // Uncomment if you want to pull in related Manager data
            .FirstOrDefaultAsync(e => e.EmployeeID == id);

        if (Employee == null)
        {
            return NotFound(); // Shows a 404 page if the employee doesn't exist
        }

        return Page();
    }
}
