using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize(Roles = "HR_MANAGER,SUPER_ADMIN")]
public class PayrollAuditModel : PageModel
{
    private readonly HrmsDbContext _context;

    public PayrollAuditModel(HrmsDbContext context)
    {
        _context = context;
    }

    public List<PayrollAuditLog> AuditLogs { get; set; } = new();
    public List<SelectListItem> FieldNameOptions { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? FieldName { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? SearchTerm { get; set; }

    [BindProperty(SupportsGet = true)]
    [DataType(DataType.Date)]
    public DateTime? FromDate { get; set; }

    [BindProperty(SupportsGet = true)]
    [DataType(DataType.Date)]
    public DateTime? ToDate { get; set; }

    public async Task OnGetAsync()
    {
        // Populate distinct field names dynamically for the dropdown filter
        var distinctFields = await _context.PayrollAuditLogs
            .Select(x => x.FieldName)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync();

        FieldNameOptions = distinctFields.Select(f => new SelectListItem
        {
            Value = f,
            Text = f,
            Selected = f == FieldName
        }).ToList();

        var query = _context.PayrollAuditLogs.AsQueryable();

        // Filter by Field Name
        if (!string.IsNullOrWhiteSpace(FieldName))
        {
            query = query.Where(x => x.FieldName == FieldName);
        }

        // Filter by Employee Name or Modified By
        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim().ToLower();
            query = query.Where(x => x.EmployeeName.ToLower().Contains(term) ||
                                     x.ModifiedBy.ToLower().Contains(term));
        }

        // Filter by Date Range
        if (FromDate.HasValue)
        {
            query = query.Where(x => x.ModifiedAt >= FromDate.Value.Date);
        }

        if (ToDate.HasValue)
        {
            var endOfDay = ToDate.Value.Date.AddDays(1).AddTicks(-1);
            query = query.Where(x => x.ModifiedAt <= endOfDay);
        }

        AuditLogs = await query
            .OrderByDescending(x => x.ModifiedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync();
    }
}