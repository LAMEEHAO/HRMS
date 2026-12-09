using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Queues approval emails (approver notices and applicant outcome) through RecruitmentMessaging.
/// It only calls db.Add via QueueAsync, so the rows are saved by the caller's SaveChangesAsync.
/// NotificationUserId is deliberately not set: that path applies the "recruitment" preference
/// and recruitment-module access checks, which do not apply to leave/claims approvals.
/// </summary>
public sealed class ApprovalNotifier(
    HrmsDbContext db,
    RecruitmentMessaging mail,
    ILogger<ApprovalNotifier> log
)
{
    // TODO: confirm the real route of your My Approvals page.
    private static string LinkFor(string processCode) =>
        processCode == ApprovalProcess.Leave
            ? "{{RECRUITMENT_PUBLIC_URL}}/Approval/LeaveApprovals"
            : "{{RECRUITMENT_PUBLIC_URL}}/Approvals/ClaimApproval";

    public async Task ApproversAsync(
        ApprovalFlowRequest r,
        ApprovalFlowRequestStep step,
        string processName,
        CancellationToken ct
    )
    {
        var recipients = await ResolveApproversAsync(r, step, ct);
        if (recipients.Count == 0)
            return;
        var applicant = await ApplicantNameAsync(r.ApplicantEmployeeId, ct);
        var languages = await EmailLanguage.ForUsersAsync(db, recipients.Select(x => x.Id), ct);

        foreach (var (id, email) in recipients)
        {
            // Each approver gets the e-mail in their own saved language (English when not set).
            var culture = languages.GetValueOrDefault(id);
            var values = new Dictionary<string, string>
            {
                ["ProcessName"] = Loc.For(culture, processName),
                ["ApplicantName"] = applicant,
                ["LevelOrder"] = step.LevelOrder.ToString(),
                ["LevelName"] = step.LevelName,
                ["Summary"] = r.Summary,
                ["ActionLink"] = LinkFor(r.ProcessCode),
            };
            await SafeQueueAsync(
                r.CompanyId,
                "APPROVAL_REQUIRED",
                $"approval:{r.ProcessCode}:{r.EntityId}:{r.SubmittedAt.Ticks}:L{step.LevelOrder}:U{id}",
                new RecruitmentMail(
                    email,
                    "Approval required · " + processName,
                    "A request needs your approval.",
                    TemplateValues: values,
                    Culture: culture
                ),
                ct
            );
        }
    }

    public async Task ApplicantAsync(
        ApprovalFlowRequest r,
        bool approved,
        string? comment,
        string processName,
        CancellationToken ct
    )
    {
        var email = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == r.ApplicantUserId && u.IsActive && u.DeletedAt == null)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(ct);
        if (email == null)
            return;

        var decision = approved ? "approved" : "rejected";
        var culture = await EmailLanguage.ForUserAsync(db, r.ApplicantUserId, ct);
        var values = new Dictionary<string, string>
        {
            ["ProcessName"] = Loc.For(culture, processName),
            ["ApplicantName"] = await ApplicantNameAsync(r.ApplicantEmployeeId, ct),
            ["Decision"] = Loc.For(culture, decision),
            ["Summary"] = r.Summary,
            ["Comment"] = string.IsNullOrWhiteSpace(comment) ? "—" : comment,
            ["ActionLink"] = LinkFor(r.ProcessCode),
        };
        await SafeQueueAsync(
            r.CompanyId,
            "APPROVAL_DECIDED",
            $"approval-result:{r.ProcessCode}:{r.EntityId}:{r.SubmittedAt.Ticks}",
            new RecruitmentMail(
                email,
                processName + " request " + decision,
                "Your request was " + decision + ".",
                TemplateValues: values,
                Culture: culture
            ),
            ct
        );
    }

    // The people who would normally decide: the assigned user, or active holders of the step's
    // role. SUPER_ADMIN is not emailed (they can act on anything) to avoid noise.
    private async Task<List<(long Id, string Email)>> ResolveApproversAsync(
        ApprovalFlowRequest r,
        ApprovalFlowRequestStep step,
        CancellationToken ct
    )
    {
        var ids = new HashSet<long>();
        var today = DateOnly.FromDateTime(DateTime.Today);

        if (step.AssignedUserId is long assigned)
        {
            ids.Add(assigned);
            ids.UnionWith(
                await db
                    .ApprovalBackups.AsNoTracking()
                    .Where(b =>
                        b.CompanyId == r.CompanyId
                        && b.ApproverUserId == assigned
                        && b.IsActive
                        && b.ValidFrom <= today
                        && (b.ValidUntil == null || b.ValidUntil >= today)
                    )
                    .Select(b => b.BackupUserId)
                    .ToListAsync(ct)
            );
        }
        if (!string.IsNullOrEmpty(step.RoleCode))
        {
            ids.UnionWith(
                await db
                    .UserRoles.AsNoTracking()
                    .Where(x =>
                        x.Role.RoleCode == step.RoleCode
                        && x.ValidFrom <= today
                        && (x.ValidUntil == null || x.ValidUntil >= today)
                        && x.Role.IsActive
                        && x.Role.DeletedAt == null
                    )
                    .Select(x => x.UserId)
                    .Distinct()
                    .ToListAsync(ct)
            );
        }

        // The applicant cannot decide their own request, and nobody decides two levels.
        ids.Remove(r.ApplicantUserId);
        ids.ExceptWith(
            r.Steps.Where(s => s.DecidedByUserId.HasValue && s.LevelOrder < step.LevelOrder)
                .Select(s => s.DecidedByUserId!.Value)
        );
        if (ids.Count == 0)
            return [];

        var rows = await (
            from u in db.Users.AsNoTracking()
            join e in db.Employees.AsNoTracking() on u.EmployeeId equals (long?)e.Id
            where
                ids.Contains(u.Id)
                && u.IsActive
                && u.DeletedAt == null
                && e.CompanyId == r.CompanyId
                && e.DeletedAt == null
            select new { u.Id, u.Email }
        ).ToListAsync(ct);
        return rows.Select(x => (x.Id, x.Email)).ToList();
    }

    private async Task<string> ApplicantNameAsync(long employeeId, CancellationToken ct) =>
        await db
            .Employees.AsNoTracking()
            .Where(e => e.Id == employeeId)
            .Select(e => e.FullName)
            .FirstOrDefaultAsync(ct)
        ?? "Employee";

    private async Task SafeQueueAsync(
        long company,
        string code,
        string key,
        RecruitmentMail m,
        CancellationToken ct
    )
    {
        try
        {
            await mail.QueueAsync(company, null, code, key, m, ct);
        }
        catch (EmailTemplateRuleException ex)
        {
            // Never block the approval itself because of a bad template.
            log.LogWarning("Approval email {Code} skipped: {Message}", code, ex.Message);
        }
    }
}
