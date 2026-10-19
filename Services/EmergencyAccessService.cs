using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OtpNet;

namespace HrmsLogin.Services;

public sealed class EmergencyDeniedException(string code) : Exception("Emergency operation denied. Check your eligibility, authentication and requested scope.")
{ public string Code { get; } = code; }
public sealed class EmergencyUnavailableException() : Exception("Emergency access is unavailable. No elevated operation was authorized.");

public sealed partial class EmergencyAccessService(
    DbContextOptions<HrmsDbContext> databaseOptions, IHttpContextAccessor http,
    IOptions<EmergencyAccessOptions> options, IOptions<NavigationOptions> navigationOptions,
    IWebHostEnvironment environment, IDataProtectionProvider protection,
    IPasswordHasher<UserAccount> passwords, TimeProvider clock,
    IOptions<HrmsLogin.Options.AuthenticationOptions>? loginOptions = null)
{
    public const string LoginClaim = "hrms_login_instance";
    public const string CookieName = "HRMS.Emergency";
    public const string ConsolePath = "/Dashboard/EmergencyAccess";
    public const string TasksPath = "/Dashboard/EmergencyTasks";
    public const EmergencyTask AllTasks = EmergencyTask.Diagnostics | EmergencyTask.UnlockAccount | EmergencyTask.RevokeSessions;
    public bool Enabled => options.Value.Enabled && (environment.IsDevelopment()
        || options.Value.ProductionEnabled && options.Value.ProductionControlsApproved);
    public DateTimeOffset Now => clock.GetUtcNow();
    private HttpContext Http => http.HttpContext ?? throw new EmergencyDeniedException("no_request");
    private long Actor => long.TryParse(Http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id > 0
        && Http.User.Identity?.IsAuthenticated == true ? id : throw new EmergencyDeniedException("authentication_required");
    private long Company => Http.User.GetCompanyId() ?? throw new EmergencyDeniedException("company_required");
    private string Binding => Hash(Http.User.FindFirstValue(LoginClaim) is { Length: >= 32 } sid ? sid : throw new EmergencyDeniedException("sign_in_again"));
    public static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private IDataProtector MfaProtector => protection.CreateProtector("HRMS.Emergency.Mfa.v1");
    private HrmsDbContext Open() => new(databaseOptions);
    private (long User, long Step, string Secret)? acceptedFactor;
    private static bool TokenMatches(string? hash, string? supplied) => hash is { Length: 64 } && supplied is { Length: 64 }
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(Hash(supplied)));

    private async Task GateAsync(HrmsDbContext db, CancellationToken ct)
    {
        if (!Enabled || !environment.IsDevelopment() && !Http.Request.IsHttps) throw new EmergencyDeniedException("feature_disabled_or_https_required");
        if (!await SchemaReadyAsync(db, ct)) throw new EmergencyUnavailableException();
    }
    public static Task<bool> SchemaReadyAsync(HrmsDbContext db, CancellationToken ct) => db.Database.SqlQueryRaw<bool>("""
        SELECT CAST(CASE WHEN OBJECT_ID('dbo.emergency_access_grants','U') IS NOT NULL
          AND OBJECT_ID('dbo.emergency_mfa_credentials','U') IS NOT NULL
          AND OBJECT_ID('dbo.emergency_access_sessions','U') IS NOT NULL
          AND OBJECT_ID('dbo.emergency_login_revocations','U') IS NOT NULL
          AND COL_LENGTH('dbo.emergency_access_sessions','ApproverEmployeeId') IS NOT NULL THEN 1 ELSE 0 END AS bit) AS [Value]
        """).SingleAsync(ct);

    private async Task<UserAccount> UserAsync(HrmsDbContext db, long id, CancellationToken ct, bool allowLocked = false)
    {
        var u = await db.Users.SingleOrDefaultAsync(u => u.Id == id && u.IsActive && u.DeletedAt == null, ct);
        if (u == null || !allowLocked && (u.LockedAt != null || u.MustChangePassword)) throw new EmergencyDeniedException("account_ineligible");
        return u;
    }
    private async Task<EmergencyAccessGrant> GrantAsync(HrmsDbContext db, long user, long company, CancellationToken ct)
    {
        var u = await UserAsync(db, user, ct);
        if (u.EmployeeId == null || !await db.Employees.AnyAsync(e => e.Id == u.EmployeeId && e.IsActive && e.DeletedAt == null, ct))
            throw new EmergencyDeniedException("verified_staff_link_required");
        var grant = await db.Set<EmergencyAccessGrant>().SingleOrDefaultAsync(g => g.UserId == user && g.CompanyId == company
            && g.IsActive && g.ValidFrom <= Now && g.ValidUntil > Now, ct);
        if (grant == null || !grant.CanOperate && !grant.CanApprove || grant.Tasks == 0 || (grant.Tasks & ~AllTasks) != 0 || grant.ApprovedByUserId == user)
            throw new EmergencyDeniedException("eligibility_required");
        var approvedBy = await UserAsync(db, grant.ApprovedByUserId, ct);
        if (approvedBy.EmployeeId == null || u.EmployeeId == approvedBy.EmployeeId) throw new EmergencyDeniedException("independent_eligibility_required");
        if (!(await new CompanyContextService(db).GetAllowedAsync(user, ct)).Any(c => c.Id == company))
            throw new EmergencyDeniedException("company_access_revoked");
        return grant;
    }
    private async Task<UserAccount> CurrentUserAsync(HrmsDbContext db, CancellationToken ct)
    {
        var u = await UserAsync(db, Actor, ct);
        if (Http.User.FindFirstValue(SessionStamp.ClaimType) != SessionStamp.ValueFor(u.PasswordChangedAt))
            throw new EmergencyDeniedException("authentication_revoked");
        var birth = LoginBirth(Http.User.FindFirstValue(LoginStartedClaim));
        var revoked = await db.Set<EmergencyLoginRevocation>().SingleOrDefaultAsync(r => r.UserId == u.Id, ct);
        if (birth == null || birth > Now || revoked != null && birth <= revoked.RevokedAt)
            throw new EmergencyDeniedException("authentication_revoked");
        return u;
    }
    public static DateTimeOffset? LoginBirth(string? value) => long.TryParse(value, out var milliseconds)
        && milliseconds >= -62135596800000L && milliseconds <= 253402300799999L
        ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
    private void Audit(HrmsDbContext db, string outcome, Guid? sessionId = null, long? targetId = null, object? changes = null)
    {
        var userId = long.TryParse(Http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? (long?)id : null;
        var employeeId = db.Users.Local.FirstOrDefault(u => u.Id == userId)?.EmployeeId;
        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            CompanyId = Http.User.GetCompanyId(),
            EntityType = "EmergencyAccess",
            EntityId = targetId ?? userId,
            ActionDescription = outcome,
            CreatedAt = Now,
            RequestId = Http.TraceIdentifier[..Math.Min(Http.TraceIdentifier.Length, 100)],
            IpAddress = Http.Connection.RemoteIpAddress?.ToString(),
            MetadataJson = JsonSerializer.Serialize(new
            {
                emergencySessionId = sessionId,
                authenticatedUserId = userId,
                employeeId,
                module = "emergency-access",
                outcome,
                changes
            })
        });
    }
    private async Task<T> CommandAsync<T>(string operation, Func<HrmsDbContext, CancellationToken, Task<T>> action, CancellationToken ct, Guid? session = null)
    {
        acceptedFactor = null;
        try
        {
            await using var strategyDb = Open();
            return await strategyDb.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var db = Open();
                await GateAsync(db, ct);
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                try
                {
                    if (operation is not ("termination" or "session_review" or "diagnostics" or "unlock" or "revoke_logins")
                        && await db.Set<EmergencyAccessSession>().AnyAsync(s => s.UserId == Actor && s.LoginBindingHash == Binding && s.State == "ACTIVE", ct))
                        throw new EmergencyDeniedException("end_session_first");
                    var result = await action(db, ct);
                    await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return result;
                }
                catch (EmergencyDeniedException) { throw; }
                // Never replay a security command after an uncertain COMMIT result.
                catch { throw new EmergencyUnavailableException(); }
            });
        }
        catch (EmergencyDeniedException ex) { await FailureAsync(operation + ":" + ex.Code, session, ex.Code, CancellationToken.None); throw; }
        catch (Exception)
        { await FailureAsync(operation + ":failed", session, "operation_failed", CancellationToken.None); throw new EmergencyUnavailableException(); }
        finally { acceptedFactor = null; }
    }
    // Independent context/transaction: denied operations survive rollback of the business operation.
    private async Task FailureAsync(string code, Guid? session, string failure, CancellationToken ct, object? details = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await using var strategy = Open();
            await strategy.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var db = Open(); await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, timeout.Token);
                if (long.TryParse(Http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor))
                {
                    var u = await db.Users.SingleOrDefaultAsync(u => u.Id == actor, timeout.Token);
                    if (acceptedFactor is { } proof && proof.User == actor)
                    {
                        var verified = await db.Set<EmergencyMfaCredential>().SingleOrDefaultAsync(x => x.UserId == actor, timeout.Token);
                        if (verified != null && verified.ProtectedSecret == proof.Secret)
                            verified.LastAcceptedStep = Math.Max(verified.LastAcceptedStep, proof.Step);
                    }
                    if (u != null && failure == "password_failed") { u.FailedLoginAttempts++; if (u.FailedLoginAttempts >= Math.Max(1, loginOptions?.Value.MaximumFailedAttempts ?? 5)) u.LockedAt = Now; }
                    if (u != null && failure == "mfa_failed" && await SchemaReadyAsync(db, timeout.Token))
                    {
                        var c = await db.Set<EmergencyMfaCredential>().SingleOrDefaultAsync(x => x.UserId == actor, timeout.Token);
                        if (c != null) { c.FailedAttempts++; if (c.FailedAttempts >= 5) c.LockedUntil = Now.AddMinutes(15); }
                    }
                }
                Audit(db, code, session, changes: details); await db.SaveChangesAsync(timeout.Token); await tx.CommitAsync(timeout.Token);
            });
        }
        catch { throw new EmergencyUnavailableException(); } // Never proceed without required audit evidence.
    }
    private async Task<UserAccount> PasswordAsync(HrmsDbContext db, string password, CancellationToken ct)
    {
        var u = await CurrentUserAsync(db, ct);
        if (password.Length > 1024 || passwords.VerifyHashedPassword(u, u.PasswordHash, password) == PasswordVerificationResult.Failed)
            throw new EmergencyDeniedException("password_failed");
        return u;
    }
    private async Task<UserAccount> FactorsAsync(HrmsDbContext db, string password, string code, CancellationToken ct, bool enrollment = false)
    {
        var u = await PasswordAsync(db, password, ct);
        var mfa = await db.Set<EmergencyMfaCredential>().SingleOrDefaultAsync(m => m.UserId == u.Id, ct);
        if (mfa == null || (!enrollment && mfa.ConfirmedAt == null) || (enrollment && mfa.EnrollmentExpiresAt <= Now)
            || mfa.LockedUntil > Now) throw new EmergencyDeniedException("mfa_unavailable");
        var totp = new Totp(Base32Encoding.ToBytes(MfaProtector.Unprotect(mfa.ProtectedSecret)));
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)
            || !totp.VerifyTotp(Now.UtcDateTime, code, out var step, new VerificationWindow(previous: 1, future: 0))
            || step <= mfa.LastAcceptedStep) throw new EmergencyDeniedException("mfa_failed");
        mfa.LastAcceptedStep = step; mfa.FailedAttempts = 0; mfa.LockedUntil = null; u.FailedLoginAttempts = 0;
        acceptedFactor = (u.Id, step, mfa.ProtectedSecret);
        return u;
    }
    public Task<string> BeginEnrollmentAsync(string password, CancellationToken ct) => CommandAsync("mfa_enrollment", async (db, token) =>
    {
        await GrantAsync(db, Actor, Company, token); _ = Binding; await PasswordAsync(db, password, token);
        if (await db.Set<EmergencyAccessSession>().AnyAsync(s => s.UserId == Actor && s.State == "ACTIVE", token)) throw new EmergencyDeniedException("end_session_first");
        var mfa = await db.Set<EmergencyMfaCredential>().SingleOrDefaultAsync(x => x.UserId == Actor, token);
        if (mfa?.ConfirmedAt != null) throw new EmergencyDeniedException("independent_mfa_reset_required");
        if (mfa != null && mfa.LockedUntil > Now) throw new EmergencyDeniedException("mfa_unavailable");
        var secret = Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
        if (mfa == null) { mfa = new() { UserId = Actor }; db.Add(mfa); }
        mfa.ProtectedSecret = MfaProtector.Protect(secret); mfa.EnrollmentExpiresAt = Now.AddMinutes(10); mfa.LastAcceptedStep = -1;
        Audit(db, "MFA enrollment started"); return secret;
    }, ct);
    public Task<bool> ConfirmEnrollmentAsync(string password, string code, CancellationToken ct) => CommandAsync("mfa_confirmation", async (db, token) =>
    {
        await GrantAsync(db, Actor, Company, token);
        var existing = await db.Set<EmergencyMfaCredential>().SingleOrDefaultAsync(x => x.UserId == Actor, token);
        if (existing?.ConfirmedAt != null) throw new EmergencyDeniedException("already_enrolled");
        await FactorsAsync(db, password, code, token, true); existing!.ConfirmedAt = Now;
        Audit(db, "MFA enrollment confirmed"); return true;
    }, ct);
}
