using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Approvals;

/// <summary>
/// Everything waiting for the signed-in user's decision at its current approval level, plus the
/// decisions they made recently. Which requests show up is decided by the approval engine: the
/// level's approver, anyone with the level's role, or a Super Admin (never for their own request).
/// </summary>
[Authorize]
public class MyApprovalsModel(ICurrentCompanyContext companyContext, ApprovalFlowService approvals)
    : PageModel
{
    public List<ApprovalInboxItem> Inbox { get; set; } = new();
    public List<ApprovalHistoryItem> History { get; set; } = new();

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
        var me = await approvals.GetContextAsync(userId);
        Inbox = await approvals.GetInboxAsync(companyId, me);
        History = await approvals.GetRecentDecisionsAsync(companyId, userId);
        return Page();
    }

    public Task<IActionResult> OnPostApproveAsync(long id, string? comment) =>
        DecideAsync(id, true, comment);

    public Task<IActionResult> OnPostRejectAsync(long id, string? comment) =>
        DecideAsync(id, false, comment);

    private async Task<IActionResult> DecideAsync(long id, bool approve, string? comment)
    {
        if (CurrentUserId() is not { } userId)
            return Forbid();
        var result = await approvals.DecideAsync(
            companyContext.RequireCompanyId(),
            id,
            userId,
            approve,
            comment
        );
        IsSuccess = result.Success;
        Message = result.Message;
        return RedirectToPage();
    }
}
