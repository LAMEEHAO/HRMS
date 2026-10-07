using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.TagHelpers;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave.LeaveSetup;

public class LeaveSetupModel : PageModel
{
    private readonly HrmsDbContext _context;
    private const string UnpaidLeaveColor = "#DC2626";
    private const string OtherLeaveColor = "#2563EB";

    public LeaveSetupModel(HrmsDbContext context)
    {
        _context = context;
    }

    public List<LeaveType> LeaveTypes { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    [BindProperty]
    public LeaveTypeInputModel Input { get; set; } = new();

    public async Task OnGetAsync()
    {
        LeaveTypes = await _context
            .LeaveTypes.OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Name)
            .ToListAsync();
    }

    // HANDLES BOTH CREATE AND UPDATE
    public async Task<IActionResult> OnPostSaveAsync()
    {
        // 1. Check for duplicate name (case-insensitive)
        var trimmedName = Input.Name?.Trim() ?? string.Empty;
        bool nameExists = await _context.LeaveTypes.AnyAsync(x =>
            x.LeaveTypeID != Input.LeaveTypeID && x.Name.ToLower() == trimmedName.ToLower()
        );

        if (nameExists)
        {
            ModelState.AddModelError(
                "Input.Name",
                $"A leave type named '{trimmedName}' already exists."
            );
        }

        // COLOR VALIDATION
        if (Input.IsStandardLeave)
        {
            var color = Input.ColorCode?.Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(color))
            {
                ModelState.AddModelError(
                    "Input.ColorCode",
                    "A color must be selected for a standard leave."
                );
            }
            else if (color == "#DC2626" || color == "#2563EB")
            {
                ModelState.AddModelError(
                    "Input.ColorCode",
                    "This color is reserved for Unpaid Leave or Other Leaves."
                );
            }
            else
            {
                var colorExists = await _context.LeaveTypes.AnyAsync(x =>
                    x.LeaveTypeID != Input.LeaveTypeID
                    && x.IsStandardLeave
                    && x.ColorCode != null
                    && x.ColorCode.ToUpper() == color
                );

                if (colorExists)
                {
                    ModelState.AddModelError(
                        "Input.ColorCode",
                        "This color is already being used by another standard leave type."
                    );
                }
            }
        }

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
                Name = trimmedName,
                Description = Input.Description,
                DefaultDays = Input.DefaultDays,
                IsPaid = Input.IsPaid,
                CarryForwardAllowed = Input.CarryForwardAllowed,
                MaxCarryForwardDays = Input.CarryForwardAllowed ? Input.MaxCarryForwardDays : 0,
                IsActive = Input.IsActive,

                IsStandardLeave = Input.IsStandardLeave,
                ColorCode = Input.IsStandardLeave ? Input.ColorCode : null,
            };

            _context.LeaveTypes.Add(newLeave);

            Message = "Leave type created successfully.";
        }
        else // UPDATE
        {
            var existing = await _context.LeaveTypes.FindAsync(Input.LeaveTypeID);

            if (existing == null)
                return NotFound();

            existing.Name = trimmedName;
            existing.Description = Input.Description;
            existing.DefaultDays = Input.DefaultDays;
            existing.IsPaid = Input.IsPaid;
            existing.CarryForwardAllowed = Input.CarryForwardAllowed;

            existing.MaxCarryForwardDays = Input.CarryForwardAllowed
                ? Input.MaxCarryForwardDays
                : 0;

            existing.IsActive = Input.IsActive;

            existing.IsStandardLeave = Input.IsStandardLeave;
            existing.ColorCode = Input.IsStandardLeave ? Input.ColorCode : null;

            Message = "Leave type updated successfully.";
        }

        IsSuccess = true;
        await _context.SaveChangesAsync();

        return RedirectToPage(); // Refresh the page safely
    }

    // HANDLES DELETE / DEACTIVATE
    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var leaveType = await _context.LeaveTypes.FirstOrDefaultAsync(x => x.LeaveTypeID == id);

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
        public int LeaveTypeID { get; set; }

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

        public bool IsStandardLeave { get; set; }

        [MaxLength(7)]
        public string? ColorCode { get; set; } = "#7C3AED";
    }
}
