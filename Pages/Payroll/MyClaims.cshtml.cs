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
    ApprovalFlowService approvals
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

        // Confirm claim ownership and current company.
        var claim = await context
            .ClaimApplications.AsNoTracking()
            .Where(x => x.Id == id && x.UserId == uid && employees.Contains(x.EmployeeId))
            .Select(x => x.Id)
            .FirstOrDefaultAsync();

        if (claim == 0)
            return NotFound();

        // Retrieve receipt from SQL Server.
        var attachment = await context
            .ClaimAttachments.AsNoTracking()
            .Where(x => x.ClaimApplicationId == claim)
            .Select(x => new
            {
                x.FileName,
                x.ContentType,
                x.FileData,
            })
            .FirstOrDefaultAsync();

        if (attachment == null)
            return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";

        return File(attachment.FileData, attachment.ContentType, attachment.FileName);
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

        string? receiptName = null;
        string? receiptContentType = null;

        if (receiptBytes != null)
        {
            receiptName = ClaimReceipts.SafeName(receipt!.FileName);

            var contentTypeProvider =
                new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();

            if (
                !contentTypeProvider.TryGetContentType(
                    "receipt." + receiptExt!.TrimStart('.'),
                    out receiptContentType
                )
            )
            {
                receiptContentType = "application/octet-stream";
            }
        }
        // The claim and its approval chain are saved together, so a claim that needs several
        // approvers can never end up without them.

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
                    ReceiptFileName = receiptName,
                    Status = "Pending",
                    SubmittedAt = DateTime.Now,
                };

                context.ClaimApplications.Add(claim);
                await context.SaveChangesAsync();

                // Save the receipt bytes in SQL Server.
                if (receiptBytes != null)
                {
                    context.ClaimAttachments.Add(
                        new ClaimAttachment
                        {
                            ClaimApplicationId = claim.Id,
                            FileName = receiptName!,
                            ContentType = receiptContentType!,
                            FileExtension = receiptExt!,
                            FileData = receiptBytes,
                            UploadedAt = DateTime.Now,
                        }
                    );

                    await context.SaveChangesAsync();
                }
                // notifies approvers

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
