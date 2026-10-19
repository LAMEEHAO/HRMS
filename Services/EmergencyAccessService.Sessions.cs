using System.Security.Cryptography;
using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class EmergencyAccessService
{
    public const string LoginStartedClaim = "hrms_login_started";
    public sealed record SessionView(Guid Id, long UserId, long? EmployeeId, long? ApproverUserId, string Reason,
        EmergencyTask Tasks, string State, DateTimeOffset RequestedAt, DateTimeOffset? ActivatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? TerminatedAt);
    public sealed record StatusView(bool CanOperate, bool CanApprove, EmergencyTask Tasks, bool MfaConfirmed, IReadOnlyList<SessionView> Sessions);
    public sealed record Mode(EmergencyAccessSession Session, bool ValidToken);

    public async Task<bool> CanOpenAsync(CancellationToken ct)
    {
        if (!Enabled || Http.User.Identity?.IsAuthenticated != true) return false;
        try { await using var db = Open(); await GateAsync(db, ct); await CurrentUserAsync(db, ct); await GrantAsync(db, Actor, Company, ct); return true; }
        catch { return false; } // Navigation only. Endpoint gates do not swallow failures.
    }
    public Task<StatusView> StatusAsync(CancellationToken ct) => CommandAsync("session_review", async (db, token) =>
    {
        await CurrentUserAsync(db, token); var grant = await GrantAsync(db, Actor, Company, token);
        var rows = await db.Set<EmergencyAccessSession>().Where(s => s.CompanyId == Company && (s.UserId == Actor || grant.CanApprove))
            .OrderByDescending(s => s.RequestedAt).Take(100).ToListAsync(token);
        foreach (var session in rows.Where(s => (s.State is "PENDING" or "APPROVED" or "ACTIVE") && s.ExpiresAt <= Now))
            Finish(db, session, "EXPIRED", "Session expired");
        var mfa = await db.Set<EmergencyMfaCredential>().AnyAsync(c => c.UserId == Actor && c.ConfirmedAt != null, token);
        Audit(db, "Emergency session list viewed");
        return new StatusView(grant.CanOperate, grant.CanApprove, grant.Tasks, mfa, rows.Select(s => new SessionView(
            s.Id, s.UserId, s.EmployeeId, s.ApproverUserId, s.Reason, s.Tasks, s.State, s.RequestedAt, s.ActivatedAt, s.ExpiresAt, s.TerminatedAt)).ToArray());
    }, ct);

    public Task<Guid> RequestAsync(string reason, EmergencyTask tasks, string password, string code, CancellationToken ct) => CommandAsync("request", async (db, token) =>
    {
        var grant = await GrantAsync(db, Actor, Company, token);
        if (!grant.CanOperate || tasks == 0 || (tasks & ~AllTasks) != 0 || (tasks & ~grant.Tasks) != 0) throw new EmergencyDeniedException("scope_denied");
        reason = reason.Trim(); if (reason.Length is < 10 or > 1000) throw new EmergencyDeniedException("reason_10_to_1000_characters_required");
        var user = await FactorsAsync(db, password, code, token); var binding = Binding;
        var existing = await db.Set<EmergencyAccessSession>().Where(s => s.UserId == Actor && s.LoginBindingHash == binding
            && (s.State == "PENDING" || s.State == "APPROVED" || s.State == "ACTIVE")).ToListAsync(token);
        foreach (var old in existing.Where(s => s.ExpiresAt <= Now)) Finish(db, old, "EXPIRED", "Session expired");
        if (existing.Any(s => s.ExpiresAt > Now)) throw new EmergencyDeniedException("existing_request_or_session");
        var request = new EmergencyAccessSession
        {
            UserId = Actor,
            EmployeeId = user.EmployeeId,
            CompanyId = Company,
            LoginBindingHash = binding,
            AuthenticationStamp = SessionStamp.ValueFor(user.PasswordChangedAt),
            Reason = reason,
            Tasks = tasks,
            RequestedAt = Now,
            ExpiresAt = Now.AddMinutes(15)
        };
        db.Add(request); Audit(db, "Emergency access requested", request.Id, changes: new { reason, tasks }); return request.Id;
    }, ct);

    private static void Independent(UserAccount requester, UserAccount other)
    {
        if (requester.Id == other.Id || requester.EmployeeId != null && requester.EmployeeId == other.EmployeeId)
            throw new EmergencyDeniedException("independent_person_required");
    }
    private async Task<EmergencyAccessSession> SessionAsync(HrmsDbContext db, Guid id, CancellationToken ct) =>
        await db.Set<EmergencyAccessSession>().SingleOrDefaultAsync(s => s.Id == id && s.CompanyId == Company, ct)
            ?? throw new EmergencyDeniedException("session_unavailable");

    public Task<bool> ApproveAsync(Guid id, bool approve, string password, string code, CancellationToken ct) => CommandAsync("decision", async (db, token) =>
    {
        var grant = await GrantAsync(db, Actor, Company, token);
        if (!grant.CanApprove) throw new EmergencyDeniedException("approval_denied");
        var reviewer = await FactorsAsync(db, password, code, token); var s = await SessionAsync(db, id, token);
        Independent(await UserAsync(db, s.UserId, token), reviewer);
        var ownerGrant = await GrantAsync(db, s.UserId, s.CompanyId, token);
        if (!ownerGrant.CanOperate || (s.Tasks & ~ownerGrant.Tasks) != 0 || (s.Tasks & ~grant.Tasks) != 0)
            throw new EmergencyDeniedException("scope_revoked");
        if (s.State != "PENDING" || s.ExpiresAt <= Now) throw new EmergencyDeniedException("request_expired_or_already_decided");
        s.ApproverUserId = Actor; s.ApproverEmployeeId = reviewer.EmployeeId; s.ApprovedAt = Now;
        s.State = approve ? "APPROVED" : "REJECTED";
        s.ExpiresAt = Now.AddMinutes(5);
        if (!approve) { s.TerminatedAt = Now; s.TerminatedByUserId = Actor; }
        Audit(db, approve ? "Independent approval recorded" : "Independent rejection recorded", s.Id); return true;
    }, ct, id);

    public Task<string> ActivateAsync(Guid id, string password, string code, CancellationToken ct) => CommandAsync("activation", async (db, token) =>
    {
        var user = await FactorsAsync(db, password, code, token); var grant = await GrantAsync(db, Actor, Company, token);
        var s = await SessionAsync(db, id, token);
        if (s.UserId != Actor || s.EmployeeId != user.EmployeeId || s.LoginBindingHash != Binding || s.AuthenticationStamp != SessionStamp.ValueFor(user.PasswordChangedAt)
            || s.State != "APPROVED" || s.ExpiresAt <= Now || !grant.CanOperate || (s.Tasks & ~grant.Tasks) != 0 || s.ApproverUserId == null)
            throw new EmergencyDeniedException("activation_denied");
        var reviewer = await UserAsync(db, s.ApproverUserId.Value, token); Independent(user, reviewer);
        var reviewerGrant = await GrantAsync(db, reviewer.Id, Company, token);
        if (!reviewerGrant.CanApprove || reviewer.EmployeeId != s.ApproverEmployeeId || (s.Tasks & ~reviewerGrant.Tasks) != 0) throw new EmergencyDeniedException("approval_revoked");
        var secret = NewSecret(); s.SecretHash = Hash(secret); s.ActivatedAt = Now; s.ExpiresAt = Now.AddMinutes(15); s.State = "ACTIVE";
        Audit(db, "Emergency access activated", s.Id, changes: new { s.Reason, s.Tasks, s.ActivatedAt, s.ExpiresAt }); return secret;
    }, ct, id);

    private void Finish(HrmsDbContext db, EmergencyAccessSession s, string state, string description)
    {
        s.State = state; s.TerminatedAt = Now; s.TerminatedByUserId = long.TryParse(Http.User.FindFirstValue(System.Security.Claims.ClaimTypes.NameIdentifier), out var id) ? id : null;
        s.SecretHash = null; Audit(db, description, s.Id, changes: new { s.TerminatedAt, state });
    }
    private async Task<bool> StillEligibleAsync(HrmsDbContext db, EmergencyAccessSession s, CancellationToken ct)
    {
        try
        {
            var user = await CurrentUserAsync(db, ct); var grant = await GrantAsync(db, s.UserId, s.CompanyId, ct);
            var approver = await GrantAsync(db, s.ApproverUserId ?? 0, s.CompanyId, ct);
            var reviewer = await UserAsync(db, s.ApproverUserId ?? 0, ct); Independent(user, reviewer);
            return s.CompanyId == Company && s.EmployeeId == user.EmployeeId && s.ApproverEmployeeId == reviewer.EmployeeId
                && grant.CanOperate && approver.CanApprove && (s.Tasks & ~grant.Tasks) == 0 && (s.Tasks & ~approver.Tasks) == 0
                && s.AuthenticationStamp == SessionStamp.ValueFor(user.PasswordChangedAt);
        }
        catch (EmergencyDeniedException) { return false; }
    }
    // Called on EVERY authenticated request when enabled; removing the mode cookie
    // cannot escape restrictions because active mode is resolved by the login binding in SQL.
    public async Task<Mode?> ResolveModeAsync(CancellationToken ct)
    {
        if (Http.User.Identity?.IsAuthenticated != true || Http.User.FindFirstValue(LoginClaim) is not { Length: >= 32 }) return null;
        await using var strategy = Open();
        return await strategy.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = Open(); if (!await SchemaReadyAsync(db, ct)) { if (Enabled) throw new EmergencyUnavailableException(); return null; }
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var binding = Binding;
            var s = await db.Set<EmergencyAccessSession>().SingleOrDefaultAsync(s => s.UserId == Actor && s.LoginBindingHash == binding && s.State == "ACTIVE", ct);
            if (s == null) return null;
            await db.Users.SingleOrDefaultAsync(u => u.Id == Actor, ct);
            var valid = Enabled && s.ExpiresAt > Now && await StillEligibleAsync(db, s, ct);
            if (!valid) Finish(db, s, s.ExpiresAt <= Now ? "EXPIRED" : "REVOKED", "Emergency elevation expired or revoked");
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            var supplied = Http.Request.Cookies[CookieName];
            var tokenValid = valid && TokenMatches(s.SecretHash, supplied);
            return new Mode(s, tokenValid);
        });
    }
    public Task<bool> TerminateAsync(Guid id, string password, string code, CancellationToken ct) => CommandAsync("termination", async (db, token) =>
    {
        var s = await SessionAsync(db, id, token);
        var own = s.UserId == Actor && s.LoginBindingHash == Binding;
        await CurrentUserAsync(db, token);
        if (!own)
        {
            if (await db.Set<EmergencyAccessSession>().AnyAsync(x => x.UserId == Actor && x.LoginBindingHash == Binding && x.State == "ACTIVE", token))
                throw new EmergencyDeniedException("end_session_first");
            var grant = await GrantAsync(db, Actor, Company, token); if (!grant.CanApprove) throw new EmergencyDeniedException("revocation_denied");
            Independent(await UserAsync(db, s.UserId, token), await FactorsAsync(db, password, code, token));
        }
        if (s.State is not ("PENDING" or "APPROVED" or "ACTIVE")) throw new EmergencyDeniedException("already_terminated");
        Finish(db, s, "TERMINATED", own ? "Emergency access terminated by owner" : "Emergency access independently revoked"); return true;
    }, ct, id);

    public Task RecordDeniedAsync(string code, Guid? session, CancellationToken ct) => FailureAsync(code, session, "denied", ct);
    public Task RecordHttpAsync(string outcome, Guid? session, int? status, CancellationToken ct)
    {
        var path = Http.Request.Path;
        var module = path.StartsWithSegments("/Payroll") ? "payroll" : path.StartsWithSegments("/Leave") ? "leave"
            : path.StartsWithSegments(ConsolePath) || path.StartsWithSegments(TasksPath) ? "emergency-access" : "other-protected-module";
        // Never log raw URLs, query strings, headers, cookies or form bodies.
        var method = HttpMethods.IsPost(Http.Request.Method) ? "POST" : HttpMethods.IsGet(Http.Request.Method) ? "GET" : "OTHER";
        return FailureAsync(outcome, session, "http_event", ct, new { module, method, status });
    }
    public async Task<IReadOnlyList<(DateTimeOffset At, string Outcome, long? Actor, string Metadata)>> ReviewAuditAsync(Guid id, CancellationToken ct)
    {
        var status = await StatusAsync(ct);
        if (!status.Sessions.Any(s => s.Id == id)) { await RecordDeniedAsync("audit_review_denied", id, ct); throw new EmergencyDeniedException("audit_review_denied"); }
        await using var db = Open();
        var text = id.ToString();
        var logs = await db.AuditLogs.FromSqlInterpolated($"SELECT TOP (200) * FROM dbo.audit_logs WHERE company_id = {Company} AND entity_type = N'EmergencyAccess' AND JSON_VALUE(CASE WHEN ISJSON(metadata_json)=1 THEN metadata_json ELSE N'{{}}' END, '$.emergencySessionId') = {text} ORDER BY created_at DESC").AsNoTracking().ToListAsync(ct);
        await db.Users.SingleOrDefaultAsync(u => u.Id == Actor, ct);
        Audit(db, "Emergency session audit viewed", id); await db.SaveChangesAsync(ct);
        return logs.Select(a => (a.CreatedAt, a.ActionDescription ?? "Event", a.UserId, a.MetadataJson ?? "{}")).ToArray();
    }
}
