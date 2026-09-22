using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Data;
using HQHRMS.Models;
using System.ComponentModel.DataAnnotations;

namespace HQHRMS.Pages.HrPayroll.Leave.LeaveSetup;

public class LeaveSetupModel : PageModel
{
    private readonly HrmsDbContext _context;

    public LeaveSetupModel(HrmsDbContext context)
    {
        _context = context;
    }

    public List<LeaveType> LeaveTypes { get; set; } = new();

    [TempData]
    public string Message { get; set; }

    [TempData]
    public bool IsSuccess { get; set; }

    [BindProperty]
    public LeaveTypeInputModel Input { get; set; } = new();

    public async Task OnGetAsync()
    {
        LeaveTypes = await _context.LeaveTypes
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Name)
            .ToListAsync();
    }

    // HANDLES BOTH CREATE AND UPDATE
    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!ModelState.IsValid)
        {
            IsSuccess = false;
            Message = "Please check your inputs and try again.";
            await OnGetAsync();
            return Page();
        }

        if (Input.LeaveTypeID == 0) // CREATE
        {
            var newLeave = new LeaveType
            {
                Name = Input.Name,
                Description = Input.Description,
                DefaultDays = Input.DefaultDays,
                IsPaid = Input.IsPaid,
                CarryForwardAllowed = Input.CarryForwardAllowed,
                MaxCarryForwardDays = Input.CarryForwardAllowed ? Input.MaxCarryForwardDays : 0,
                IsActive = Input.IsActive
            };

            _context.LeaveTypes.Add(newLeave);
            Message = "Leave type created successfully.";
        }
        else // UPDATE
        {
            var existing = await _context.LeaveTypes.FindAsync(Input.LeaveTypeID);
            if (existing == null) return NotFound();

            existing.Name = Input.Name;
            existing.Description = Input.Description;
            existing.DefaultDays = Input.DefaultDays;
            existing.IsPaid = Input.IsPaid;
            existing.CarryForwardAllowed = Input.CarryForwardAllowed;
            existing.MaxCarryForwardDays = Input.CarryForwardAllowed ? Input.MaxCarryForwardDays : 0;
            existing.IsActive = Input.IsActive;

            Message = "Leave type updated successfully.";
        }

        IsSuccess = true;
        await _context.SaveChangesAsync();

        return RedirectToPage(); // Refresh the page safely
    }

    // HANDLES DELETE / DEACTIVATE
    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var leaveType = await _context.LeaveTypes
            .FirstOrDefaultAsync(x => x.LeaveTypeID == id);

        if (leaveType == null)
        {
            IsSuccess = false;
            Message = "Leave type not found.";
            return RedirectToPage();
        }

        // Do not physically delete it because existing
        // LeaveApplications may already reference this LeaveType.
        leaveType.IsActive = false;

        await _context.SaveChangesAsync();

        IsSuccess = true;
        Message = $"Leave type '{leaveType.Name}' has been deactivated.";

        return RedirectToPage();
    }
    public class LeaveTypeInputModel
    {
        public int LeaveTypeID { get; set; } // 0 means new

        [Required(ErrorMessage = "Leave Name is required")]
        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        [Required]
        [Range(0, 365, ErrorMessage = "Days must be between 0 and 365")]
        public int DefaultDays { get; set; }

        public bool IsPaid { get; set; } = true;
        public bool CarryForwardAllowed { get; set; }
        public int MaxCarryForwardDays { get; set; }
        public bool IsActive { get; set; } = true;
    }
}