using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class MyClaimsModel(
    HrmsDbContext context,
    ICurrentCompanyContext companyContext,
    ApprovalFlowService approvals,
    IWebHostEnvironment env
) : PageModel
{
    public static readonly string[] Types =
    [
        "Purchase",
        "Travel",
        "Meals",
        "Parking / Toll",
        "Mileage",
        "Other",
    ];
    public List<ClaimApplication> Claims { get; set; } = new();

    /// <summary>Approval chain of each claim that follows a multi-level approval flow, by claim id.</summary>
    public Dictionary<long, ApprovalFlowRequest> Flows { get; set; } = new();

    private IQueryable<long> CompanyEmployees() =>
        context
            .Employees.Where(x =>
                x.CompanyId == companyContext.RequireCompanyId() && x.DeletedAt == null
            )
            .Select(x => x.Id);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
            return Forbid();
        var employees = CompanyEmployees();
        Claims = await context
            .ClaimApplications.AsNoTracking()
            .Where(x => x.UserId == uid && employees.Contains(x.EmployeeId))
            .OrderByDescending(x => x.Id)
            .ToListAsync();
        Flows = await approvals.GetRequestsAsync(
            companyContext.RequireCompanyId(),
            ApprovalProcess.Claim,
            Claims.Select(x => (long)x.Id).ToList()
        );
        return Page();
    }

    public async Task<IActionResult> OnGetReceiptAsync(int id)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
            return Forbid();
        var employees = CompanyEmployees();

        var path = await context
            .ClaimApplications.AsNoTracking()
            .Where(x => x.Id == id && x.UserId == uid && employees.Contains(x.EmployeeId))
            .Select(x => x.ReceiptPath)
            .FirstOrDefaultAsync();

        var full = ClaimReceipts.Resolve(env, path);
        if (full == null || !System.IO.File.Exists(full))
            return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(full, ClaimReceipts.ContentType(path));
    }

    public async Task<IActionResult> OnPostSubmitAsync(
        string claimType,
        DateTime claimDate,
        decimal amount,
        string description,
        IFormFile? receipt
    )
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
            return Forbid();
        var employeeId = await context
            .Users.Where(u => u.Id == uid)
            .Select(u => u.EmployeeId)
            .FirstOrDefaultAsync();
        if (employeeId == null || !await CompanyEmployees().ContainsAsync(employeeId.Value))
            return Forbid();
        description = description?.Trim() ?? "";
        if (
            !Types.Contains(claimType)
            || amount <= 0
            || amount > 1_000_000
            || description.Length is 0 or > 1000
            || claimDate.Date > DateTime.Today
        )
        {
            TempData["Toast"] = Loc.T("Check the claim type, date, amount and description.");
            return RedirectToPage();
        }

        var (receiptError, receiptBytes, receiptExt) = await ClaimReceipts.ReadAsync(receipt);
        if (receiptError != null)
        {
            TempData["Toast"] = Loc.T(receiptError);
            return RedirectToPage();
        }

        var companyId = companyContext.RequireCompanyId();
        var roundedAmount = decimal.Round(amount, 2);
        var followsFlow = false;

        string? receiptPath = null;
        string? receiptName = null;
        if (receiptBytes != null)
        {
            receiptPath = await ClaimReceipts.SaveAsync(env, companyId, receiptBytes, receiptExt!);
            receiptName = ClaimReceipts.SafeName(receipt!.FileName);
        }

        // The claim and its approval chain are saved together, so a claim that needs several
        // approvers can never end up without them.
        try
        {
            await context
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    context.ChangeTracker.Clear();
                    await using var transaction = await context.Database.BeginTransactionAsync();
                    var claim = new ClaimApplication
                    {
                        EmployeeId = employeeId.Value,
                        UserId = uid,
                        ClaimType = claimType,
                        ClaimDate = claimDate.Date,
                        Amount = roundedAmount,
                        Description = description,
                        ReceiptPath = receiptPath,
                        ReceiptFileName = receiptName,
                        Status = "Pending",
                        SubmittedAt = DateTime.Now,
                    };
                    context.ClaimApplications.Add(claim);
                    await context.SaveChangesAsync(); // notifies approvers

                    var request = await approvals.StartAsync(
                        new ApprovalStartInput(
                            companyId,
                            ApprovalProcess.Claim,
                            claim.Id,
                            uid,
                            employeeId.Value,
                            claimType,
                            roundedAmount,
                            $"{claimType} claim RM {roundedAmount:N2}"
                        )
                    );
                    followsFlow = request != null;
                    if (request != null)
                        await context.SaveChangesAsync();
                    await transaction.CommitAsync();
                });
        }
        catch
        {
            ClaimReceipts.Delete(env, receiptPath); // do not leave an orphan file behind
            throw;
        }

        TempData["Toast"] = followsFlow
            ? Loc.T("Claim submitted. It needs approval from more than one person, in order.")
            : Loc.T("Claim submitted.");
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCancelAsync(int id)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid))
            return Forbid();
        var employees = CompanyEmployees();
        var c = await context.ClaimApplications.FirstOrDefaultAsync(x =>
            x.Id == id
            && x.UserId == uid
            && x.Status == "Pending"
            && employees.Contains(x.EmployeeId)
        );
        if (c != null)
        {
            c.Status = "Cancelled";
            await approvals.CancelAsync(ApprovalProcess.Claim, c.Id); // ends its approval chain too
            await context.SaveChangesAsync();
        }
        return RedirectToPage();
    }
}
