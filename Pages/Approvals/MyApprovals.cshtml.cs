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

    // Leave requests are approved on the Leave Approvals page, so they are not listed here.
    private static readonly string[] HiddenProcesses = [ApprovalProcess.Leave];

    public Dictionary<long, string> BackupFor { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        if (CurrentUserId() is not { } userId)
            return Forbid();
        var companyId = companyContext.RequireCompanyId();
        var me = await approvals.GetContextAsync(userId, companyId: companyId);
        Inbox = await approvals.GetInboxAsync(companyId, me, excludeProcessCodes: HiddenProcesses);
        History = await approvals.GetRecentDecisionsAsync(
            companyId,
            userId,
            excludeProcessCodes: HiddenProcesses
        );

        // Inbox rows where the user is deciding as someone's backup
        BackupFor = Inbox
            .Where(i => i.Step.AssignedUserId is long a && me.BackupForUserIds?.Contains(a) == true)
            .ToDictionary(i => i.Request.Id, i => i.Step.AssignedLabel);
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
