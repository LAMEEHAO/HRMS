using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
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
    private readonly ICurrentCompanyContext _companyContext;

    public PayrollAuditModel(HrmsDbContext context, ICurrentCompanyContext companyContext)
    {
        _context = context;
        _companyContext = companyContext;
    }

    // =========================================================
    // AUDIT DISPLAY MODEL
    // =========================================================

    public List<PayrollAuditDisplay> AuditLogs { get; set; } = new();

    public List<SelectListItem> FieldNameOptions { get; set; } = new();

    // =========================================================
    // FILTERS
    // =========================================================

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

    // =========================================================
    // GET
    // =========================================================

    public async Task OnGetAsync()
    {
        var companyId = _companyContext.RequireCompanyId();

        // ---------------------------------------------------------
        // Load Payroll Setup audit records
        // ONLY for the currently selected company
        // ---------------------------------------------------------

        var logs = await _context
            .AuditLogs.AsNoTracking()
            .Where(x => x.EntityType == "PayrollSetup" && x.CompanyId == companyId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync();

        // ---------------------------------------------------------
        // Convert AuditLogs.MetadataJson into display rows
        // ---------------------------------------------------------

        var displayLogs = new List<PayrollAuditDisplay>();

        foreach (var log in logs)
        {
            if (string.IsNullOrWhiteSpace(log.MetadataJson))
                continue;

            PayrollAuditMetadata? metadata;

            try
            {
                metadata = JsonSerializer.Deserialize<PayrollAuditMetadata>(
                    log.MetadataJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
                );
            }
            catch (JsonException)
            {
                continue;
            }

            if (metadata?.Changes == null || metadata.Changes.Count == 0)
                continue;

            foreach (var change in metadata.Changes)
            {
                displayLogs.Add(
                    new PayrollAuditDisplay
                    {
                        Id = log.Id,
                        UserId = log.UserId,
                        CompanyId = log.CompanyId,

                        ModifiedAt = log.CreatedAt,

                        ModifiedBy = GetModifiedBy(log),

                        Action = GetActionName(log.ActionTypeId),

                        EntityType = log.EntityType,

                        Section = metadata.Section,

                        FieldName = change.Field,

                        OldValue = FormatValue(change.OldValue),

                        NewValue = FormatValue(change.NewValue),

                        Description = log.ActionDescription,

                        IpAddress = log.IpAddress,

                        RequestId = log.RequestId,
                    }
                );
            }
        }

        // ---------------------------------------------------------
        // Keep the pre-merge payroll calculation audit alongside the new setup
        // audit. Employee ownership supplies its company boundary.
        var calculationLogs = await (
            from entry in _context.PayrollAuditLogs.AsNoTracking()
            join employee in _context.Employees.AsNoTracking() on (long)entry.EmployeeId equals employee.Id
            where employee.CompanyId == companyId && employee.DeletedAt == null
            select entry).ToListAsync();
        displayLogs.AddRange(calculationLogs.Select(entry => new PayrollAuditDisplay
        {
            Id = entry.Id, CompanyId = companyId,
            ModifiedAt = new DateTimeOffset(entry.ModifiedAt), ModifiedBy = entry.ModifiedBy,
            Action = "Update", EntityType = "PayrollRun", Section = "Payroll calculation",
            FieldName = entry.FieldName,
            OldValue = entry.OldValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
            NewValue = entry.NewValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Description = $"{entry.EmployeeName} · Payroll run {entry.PayrollRunId}"
        }));

        // Populate Field Name dropdown
        // ---------------------------------------------------------

        var distinctFields = displayLogs
            .Select(x => x.FieldName)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x)
            .ToList();

        FieldNameOptions = distinctFields
            .Select(f => new SelectListItem
            {
                Value = f,
                Text = f,
                Selected = string.Equals(f, FieldName, StringComparison.OrdinalIgnoreCase),
            })
            .ToList();

        // ---------------------------------------------------------
        // Apply filters
        // ---------------------------------------------------------

        IEnumerable<PayrollAuditDisplay> filteredLogs = displayLogs;

        // ---------------------------------------------------------
        // Field Name
        // ---------------------------------------------------------

        if (!string.IsNullOrWhiteSpace(FieldName))
        {
            filteredLogs = filteredLogs.Where(x =>
                string.Equals(x.FieldName, FieldName.Trim(), StringComparison.OrdinalIgnoreCase)
            );
        }

        // ---------------------------------------------------------
        // Search
        // ---------------------------------------------------------

        if (!string.IsNullOrWhiteSpace(SearchTerm))
        {
            var term = SearchTerm.Trim();

            filteredLogs = filteredLogs.Where(x =>
                (
                    !string.IsNullOrWhiteSpace(x.ModifiedBy)
                    && x.ModifiedBy.Contains(term, StringComparison.OrdinalIgnoreCase)
                )
                || (
                    !string.IsNullOrWhiteSpace(x.Description)
                    && x.Description.Contains(term, StringComparison.OrdinalIgnoreCase)
                )
                || (
                    !string.IsNullOrWhiteSpace(x.Section)
                    && x.Section.Contains(term, StringComparison.OrdinalIgnoreCase)
                )
                || (
                    !string.IsNullOrWhiteSpace(x.FieldName)
                    && x.FieldName.Contains(term, StringComparison.OrdinalIgnoreCase)
                )
                || (
                    !string.IsNullOrWhiteSpace(x.OldValue)
                    && x.OldValue.Contains(term, StringComparison.OrdinalIgnoreCase)
                )
                || (
                    !string.IsNullOrWhiteSpace(x.NewValue)
                    && x.NewValue.Contains(term, StringComparison.OrdinalIgnoreCase)
                )
            );
        }

        // ---------------------------------------------------------
        // From Date
        // ---------------------------------------------------------

        if (FromDate.HasValue)
        {
            var from = FromDate.Value.Date;

            filteredLogs = filteredLogs.Where(x => x.ModifiedAt.Date >= from);
        }

        // ---------------------------------------------------------
        // To Date
        // ---------------------------------------------------------

        if (ToDate.HasValue)
        {
            var to = ToDate.Value.Date;

            filteredLogs = filteredLogs.Where(x => x.ModifiedAt.Date <= to);
        }

        // ---------------------------------------------------------
        // Final result
        // ---------------------------------------------------------

        AuditLogs = filteredLogs
            .OrderByDescending(x => x.ModifiedAt)
            .ThenByDescending(x => x.Id)
            .ThenBy(x => x.FieldName)
            .ToList();
    }

    // =========================================================
    // HELPERS
    // =========================================================

    private static string GetActionName(long? actionTypeId)
    {
        return actionTypeId switch
        {
            158 => "Create",
            159 => "Update",
            160 => "Delete",
            _ => "Unknown",
        };
    }

    private static string GetModifiedBy(AuditLog log)
    {
        return log.UserId?.ToString() ?? "System";
    }

    private static string FormatValue(JsonElement? value)
    {
        if (!value.HasValue)
            return "-";

        var element = value.Value;

        return element.ValueKind switch
        {
            JsonValueKind.Null => "-",

            JsonValueKind.String => element.GetString() ?? "-",

            JsonValueKind.True => "Yes",

            JsonValueKind.False => "No",

            JsonValueKind.Number => element.ToString(),

            JsonValueKind.Array => element.ToString(),

            JsonValueKind.Object => element.ToString(),

            _ => element.ToString(),
        };
    }

    // =========================================================
    // DISPLAY MODELS
    // =========================================================

    public sealed class PayrollAuditDisplay
    {
        public long Id { get; set; }

        public long? UserId { get; set; }

        public long? CompanyId { get; set; }

        public DateTimeOffset ModifiedAt { get; set; }

        public string ModifiedBy { get; set; } = "System";

        public string Action { get; set; } = string.Empty;

        public string EntityType { get; set; } = string.Empty;

        public string? Section { get; set; }

        public string FieldName { get; set; } = string.Empty;

        public string OldValue { get; set; } = "-";

        public string NewValue { get; set; } = "-";

        public string? Description { get; set; }

        public string? IpAddress { get; set; }

        public string? RequestId { get; set; }
    }

    public sealed class PayrollAuditMetadata
    {
        public string? Section { get; set; }

        public List<AuditChangeDisplay>? Changes { get; set; }
    }

    public sealed class AuditChangeDisplay
    {
        public string Field { get; set; } = string.Empty;

        public JsonElement? OldValue { get; set; }

        public JsonElement? NewValue { get; set; }
    }
}
