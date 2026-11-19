using HrmsLogin.Services.Localization;
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HrmsLogin.Services;

public sealed class ExistingEmployeeLoginInput
{
    public string? Email { get; set; }
    public long? UserGroupId { get; set; }
    public bool ConfirmEmail { get; set; }
}

public sealed class LoginCreationRuleException(string field, string message) : EmployeeRuleException(message)
{
    public string Field { get; } = field;
}

public sealed record ExistingEmployeeLoginOptions(bool Allowed, string? Reason, IReadOnlyList<GrantableUserGroup> Groups);
public sealed record ExistingEmployeeLoginResult(long UserId, string Email, string GroupName, SetupLinkResult Setup);

/// <summary>Creates access for an existing employee only. Never writes employment, salary or company grants.</summary>
public sealed class ExistingEmployeeLoginService(
    HrmsDbContext db, EmployeeLifecycleService lifecycle, EmployeeCreationService creation,
    AccountAdministrationService administration, UserGroupGrantService groups,
    INavigationPermissionService navigation, ICurrentCompanyContext company, ICompanyContextService companies,
    IHttpContextAccessor http, IHrmsAuditWriter audit, PasswordLinkService links,
    ILogger<ExistingEmployeeLoginService> logger)
{
    public const string ExistingAccountMessage = "An account is already linked to this employee. Refresh the Login account card and review or recover that account instead of creating another.";
    public const string ArchivedAccountMessage = "An archived login is already linked to this employee. Ask an administrator to review recovery of that account; a replacement will not be created.";
    private const string EmailField = "CreateLogin.Email";
    private const string GroupField = "CreateLogin.UserGroupId";

    public async Task<bool> CanCreateAsync(ClaimsPrincipal actor, CancellationToken ct)
    {
        var actorId = ActorId(actor);
        if (actorId is null || actor.GetCompanyId() != company.CompanyId || company.CompanyId is null
            || ActorId(http.HttpContext?.User) != actorId || !await administration.CanManageAsync(actor, ct)) return false;
        if (!(await companies.GetAllowedAsync(actorId.Value, ct)).Any(c => c.Id == company.CompanyId)) return false;
        var access = await navigation.GetModuleAccessAsync(actor, "employee-list", ct);
        return access is not null && access.DataScope is "COMPANY" or "ORGANIZATION";
    }

    public async Task<ExistingEmployeeLoginOptions> OptionsAsync(long employeeId, ClaimsPrincipal actor, CancellationToken ct)
    {
        if (!await CanCreateAsync(actor, ct)) return new(false, null, []);
        var employee = await db.Employees.AsNoTracking().Include(e => e.EmploymentStatus)
            .SingleOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == company.RequireCompanyId() && e.DeletedAt == null, ct);
        if (employee is null) return new(false, Loc.T("Employee is unavailable in the current company."), []);
        var existing = await db.Users.AsNoTracking().Where(u => u.EmployeeId == employeeId).Select(u => new { u.DeletedAt }).FirstOrDefaultAsync(ct);
        if (existing is not null) return new(false, Loc.T(existing.DeletedAt is not null ? ArchivedAccountMessage : ExistingAccountMessage), []);
        if (!ActiveEmployee(employee)) return new(false, Loc.T("Only active employees can receive a new login. Review their employment status first."), []);
        var grantable = await groups.GetGrantableAsync(ct);
        return new(grantable.Count > 0, grantable.Count == 0 ? Loc.T("No assignable user groups are available. Review User Group Setup and Access Right Setup.") : null, grantable);
    }

    public async Task<ExistingEmployeeLoginResult> CreateAsync(long employeeId, ExistingEmployeeLoginInput input, ClaimsPrincipal actor, CancellationToken ct)
    {
        (long UserId, string Email, string GroupName) saved;
        try
        {
            // An outer transaction would invalidate the promise that email is sent only after commit.
            if (db.Database.CurrentTransaction is not null) throw new EmployeeRuleException(Loc.T("Finish the current operation before creating login access."));
            saved = await lifecycle.TransactionAsync(async () =>
            {
                if (!await CanCreateAsync(actor, ct)) throw new LoginCreationRuleException("", Loc.T("Administrator access in this company is required to create login accounts."));
                var plan = Validate(input);
                await RequireIndexesAsync(ct);
                // Transaction-owned locks avoid duplicate clicks and deadlock-prone simultaneous range reads.
                await LockAsync("HRMS.ExistingLogin.Employee." + employeeId, ct);
                await LockAsync("HRMS.ExistingLogin.Email." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plan.Email.ToUpperInvariant()))), ct);
                var employee = await db.Employees.Include(e => e.EmploymentStatus)
                    .SingleOrDefaultAsync(e => e.Id == employeeId && e.CompanyId == company.RequireCompanyId() && e.DeletedAt == null, ct)
                    ?? throw new LoginCreationRuleException("", Loc.T("Employee is unavailable in the current company."));
                if (!ActiveEmployee(employee)) throw new LoginCreationRuleException("", Loc.T("Only active employees can receive a new login. Review their employment status first."));
                var existing = await db.Users.AsNoTracking().Where(u => u.EmployeeId == employeeId).Select(u => new { u.DeletedAt }).FirstOrDefaultAsync(ct);
                if (existing is not null) throw new LoginCreationRuleException("", Loc.T(existing.DeletedAt is not null ? ArchivedAccountMessage : ExistingAccountMessage));
                GrantableUserGroup group;
                try { group = await groups.RequireGrantableAsync(plan.UserGroupId, ct); }
                catch (EmployeeRuleException ex) { throw new LoginCreationRuleException(GroupField, ex.Message); }
                try { await creation.EnsureLoginEmailFreeAsync(plan.Email, ct); }
                catch (EmployeeRuleException ex) { throw new LoginCreationRuleException(EmailField, ex.Message); }
                var account = await creation.CreateLoginAsync(employee, plan, group, ct, "Existing Employee Login account card");
                return (account.Id, account.Email, group.Name);
            }, ct);
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException or SqlException)
        {
            db.ChangeTracker.Clear();
            await RecordAttemptAsync(employeeId, "RejectedOrFailed", ct);
            if (ex is LoginCreationRuleException) throw;
            if (ex is EmployeeRuleException rule) throw new LoginCreationRuleException("", rule.Message);
            throw new LoginCreationRuleException("", Loc.T("The request could not be completed because records changed or conflicted. Refresh the Login account card before retrying; do not create a replacement account."));
        }

        // The account and its primary membership/audit have committed; email can fail independently.
        SetupLinkResult setup;
        try { setup = await links.SendSetupLinkAsync(saved.UserId, ct); }
        catch (OperationCanceledException) { setup = SetupLinkResult.Failed; }
        await RecordAttemptAsync(employeeId, "AccountCreated_Setup" + setup, CancellationToken.None, saved.UserId);
        return new(saved.UserId, saved.Email, saved.GroupName, setup);
    }

    private async Task RecordAttemptAsync(long employeeId, string outcome, CancellationToken ct, long? newUserId = null)
    {
        try
        {
            audit.Record("EmployeeLoginCreation", AuditAction.Update, employeeId, "Existing employee login creation outcome: " + outcome + ".",
                new { employeeId, companyId = company.CompanyId, actorId = ActorId(http.HttpContext?.User), newUserId, outcome });
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            // Account creation itself is audited atomically; a delivery/denial audit failure must not suggest creating again.
            logger.LogWarning("Employee login outcome audit could not be persisted ({ExceptionType}).", ex.GetType().Name);
        }
    }

    private static EmployeeCreationService.LoginPlan Validate(ExistingEmployeeLoginInput input)
    {
        if (!input.ConfirmEmail) throw new LoginCreationRuleException("CreateLogin.ConfirmEmail", Loc.T("Confirm that this mailbox belongs to the selected employee before sending access."));
        try
        {
            return EmployeeCreationService.ValidateLogin(new NewEmployeeLoginAccount { CreateLogin = true, LoginEmail = input.Email, UserGroupId = input.UserGroupId })!;
        }
        catch (EmployeeRuleException ex)
        {
            throw new LoginCreationRuleException(ex.Message == UserGroupGrantService.SelectGroupMessage ? GroupField : EmailField, ex.Message);
        }
    }

    private static bool ActiveEmployee(Employee employee) => employee.IsActive
        && employee.EmploymentStatus?.ValueCode is not ("RESIGNED" or "TERMINATED" or "ENDED" or "RETIRED" or "DECEASED" or "INACTIVE");
    private static long? ActorId(ClaimsPrincipal? actor) => actor?.Identity?.IsAuthenticated == true
        && long.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    private async Task RequireIndexesAsync(CancellationToken ct)
    {
        // Existing schema only. Fail closed rather than silently creating a live migration.
        var count = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM sys.indexes i
            WHERE i.object_id=OBJECT_ID(N'dbo.users') AND i.is_unique=1 AND i.is_disabled=0
              AND ((i.name=N'UX_users_email' AND i.has_filter=0)
                OR (i.name=N'UX_users_employee' AND UPPER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(i.filter_definition,' ',''),'(',''),')',''),'[',''),']',''))=N'EMPLOYEE_IDISNOTNULL'))
              AND (SELECT COUNT(*) FROM sys.index_columns c WHERE c.object_id=i.object_id AND c.index_id=i.index_id AND c.key_ordinal>0)=1
              AND EXISTS(SELECT 1 FROM sys.index_columns c JOIN sys.columns col ON col.object_id=c.object_id AND col.column_id=c.column_id
                  WHERE c.object_id=i.object_id AND c.index_id=i.index_id AND c.key_ordinal=1
                    AND ((i.name=N'UX_users_email' AND col.name=N'email') OR(i.name=N'UX_users_employee' AND col.name=N'employee_id')))
            """).SingleAsync(ct);
        if (count != 2) throw new EmployeeRuleException(Loc.T("Login creation is unavailable because the required account uniqueness indexes are missing or disabled. Ask an administrator to review the database; no schema changes were applied."));
    }

    private async Task LockAsync(string resource, CancellationToken ct)
    {
        await using var command = new SqlCommand("DECLARE @result int; EXEC @result=sys.sp_getapplock @Resource=@resource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000; SELECT @result;",
            (SqlConnection)db.Database.GetDbConnection(), (SqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction());
        command.Parameters.Add("@resource", SqlDbType.NVarChar, 255).Value = resource;
        var result = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (result < 0) throw new EmployeeRuleException(Loc.T("Another account request is being processed. Refresh the Login account card before trying again."));
    }
}
