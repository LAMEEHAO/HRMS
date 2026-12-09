using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Approvals;

[Authorize]
public class ClaimApprovalModel(
    HrmsDbContext context,
    ICurrentCompanyContext companyContext,
    ApprovalFlowService approvals
) : PageModel
{
    public List<ApprovalInboxItem> Inbox { get; set; } = new();
    public List<ApprovalHistoryItem> History { get; set; } = new();

    public Dictionary<long, string> ClaimReceiptFiles { get; set; } = new();

    public Dictionary<long, string> BackupFor { get; private set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    private long? CurrentUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task<IActionResult> OnGetAsync()
    {
        if (CurrentUserId() is not { } userId)
            return Forbid();

        var companyId = companyContext.RequireCompanyId();

        var me = await approvals.GetContextAsync(userId, companyId: companyId);

        // Only show claim requests in the inbox.
        var allInbox = await approvals.GetInboxAsync(companyId, me);

        Inbox = allInbox
            .Where(i =>
                i.Request != null
                && (
                    i.Request.ProcessCode == ApprovalProcess.Claim
                    || i.Request.ProcessCode == ApprovalProcess.Overtime
                )
            )
            .ToList();

        // Only show claim decisions in history.
        var allHistory = await approvals.GetRecentDecisionsAsync(companyId, userId);

        History = allHistory
            .Where(i =>
                i.Request != null
                && (
                    i.Request.ProcessCode == ApprovalProcess.Claim
                    || i.Request.ProcessCode == ApprovalProcess.Overtime
                )
            )
            .ToList();

        // Load receipt filenames for claims currently visible in the inbox.
        var claimIds = Inbox.Select(i => i.Request.EntityId).Distinct().ToList();

        if (claimIds.Count > 0)
        {
            var claimReceipts = await (
                from claim in context.ClaimApplications.AsNoTracking()
                join employee in context.Employees.AsNoTracking()
                    on claim.EmployeeId equals employee.Id
                where
                    claimIds.Contains(claim.Id)
                    && employee.CompanyId == companyId
                    && employee.DeletedAt == null
                    && claim.ReceiptFileName != null
                select new { ClaimId = claim.Id, claim.ReceiptFileName }
            ).ToDictionaryAsync(x => (long)x.ClaimId, x => x.ReceiptFileName!);

            ClaimReceiptFiles = Inbox
                .Where(i => claimReceipts.ContainsKey(i.Request.EntityId))
                .ToDictionary(i => i.Request.Id, i => claimReceipts[i.Request.EntityId]);
        }

        // Backup approver information for claim requests only.
        BackupFor = Inbox
            .Where(i =>
                i.Step != null
                && i.Step.AssignedUserId is long assignedUserId
                && me.BackupForUserIds?.Contains(assignedUserId) == true
            )
            .ToDictionary(i => i.Request.Id, i => i.Step.AssignedLabel);

        return Page();
    }

    public async Task<IActionResult> OnGetClaimReceiptAsync(long id, CancellationToken ct)
    {
        if (CurrentUserId() is not { } userId)
            return Forbid();

        var companyId = companyContext.RequireCompanyId();

        var me = await approvals.GetContextAsync(userId, ct, companyId);

        // Recheck current approval access. Only claim requests are permitted.
        var inbox = await approvals.GetInboxAsync(companyId, me, ct);

        var request = inbox
            .Select(x => x.Request)
            .FirstOrDefault(r => r != null && r.Id == id && r.ProcessCode == ApprovalProcess.Claim);

        if (request == null)
            return Forbid();

        // EntityId is the ClaimApplication.Id.
        var attachment = await (
            from file in context.ClaimAttachments.AsNoTracking()
            join claim in context.ClaimApplications.AsNoTracking()
                on file.ClaimApplicationId equals claim.Id
            join employee in context.Employees.AsNoTracking() on claim.EmployeeId equals employee.Id
            where
                claim.Id == request.EntityId
                && employee.CompanyId == companyId
                && employee.DeletedAt == null
            select new
            {
                file.FileName,
                file.ContentType,
                file.FileData,
            }
        ).FirstOrDefaultAsync(ct);

        if (attachment == null)
            return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";

        var contentType = string.IsNullOrWhiteSpace(attachment.ContentType)
            ? "application/octet-stream"
            : attachment.ContentType.Trim().ToLowerInvariant();

        var canDisplayInline =
            contentType
            is "application/pdf"
                or "image/jpeg"
                or "image/png"
                or "image/gif"
                or "image/webp";

        if (canDisplayInline)
            return File(attachment.FileData, contentType);

        return File(attachment.FileData, "application/octet-stream", attachment.FileName);
    }

    public Task<IActionResult> OnPostApproveAsync(long id, string? comment) =>
        DecideAsync(id, true, comment);

    public Task<IActionResult> OnPostRejectAsync(long id, string? comment) =>
        DecideAsync(id, false, comment);

    private async Task<IActionResult> DecideAsync(long id, bool approve, string? comment)
    {
        if (CurrentUserId() is not { } userId)
            return Forbid();

        // Ensure the submitted request is a claim currently awaiting
        // this user's decision.
        var companyId = companyContext.RequireCompanyId();

        var me = await approvals.GetContextAsync(userId, companyId: companyId);

        var inbox = await approvals.GetInboxAsync(companyId, me);

        if (
            !inbox.Any(i =>
                i.Request != null
                && i.Request.Id == id
                && (
                    i.Request.ProcessCode == ApprovalProcess.Claim
                    || i.Request.ProcessCode == ApprovalProcess.Overtime
                )
            )
        )
        {
            return Forbid();
        }

        var result = await approvals.DecideAsync(companyId, id, userId, approve, comment);

        IsSuccess = result.Success;
        Message = result.Message;

        return RedirectToPage();
    }
}
