using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Pages.Recruitment;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

var root = Path.GetFullPath(args.FirstOrDefault() ?? Directory.GetCurrentDirectory());
var config = new ConfigurationBuilder()
    .SetBasePath(root)
    .AddJsonFile("appsettings.json")
    .AddUserSecrets("hqhrms-local-development")
    .AddEnvironmentVariables()
    .Build();
await using var db = new HrmsDbContext(
    new DbContextOptionsBuilder<HrmsDbContext>()
        .UseSqlServer(config.GetConnectionString("HRMS"))
        .Options
);
var ct = CancellationToken.None;
if (args.Contains("--merge-schema-only"))
{
    await MergeSchemaChecks.RunAsync(db);
    return;
}
if (args.Contains("--notifications-only"))
{
    await NotificationHttpChecks.RunAsync(db, config, args[1]);
    return;
}
if (args.Contains("--notification-browser-preview"))
{
    await NotificationHttpChecks.BrowserPreviewAsync(db, config, args[1]);
    return;
}
if (args.Contains("--merge-pages-only"))
{
    await MergePageChecks.RunAsync(db, config, args[1]);
    return;
}
if (args.Contains("--sidebar-only"))
{
    await SidebarHttpChecks.RunAsync(db, config, args[1]);
    return;
}
if (args.Contains("--seed-protection-report"))
{
    await SeedProtectionChecks.ReportAsync(db, config, root);
    return;
}
if (args.Contains("--http-only"))
{
    await RecruitmentHttpChecks.RunAsync(db, config, args[1], args.Contains("--all-modules"));
    return;
}
var count = 0;
void Check(bool value, string text)
{
    if (!value)
        throw new Exception(text);
    count++;
    Console.WriteLine("PASS " + text);
}
async Task Reject(Func<Task> action, string text)
{
    try
    {
        await action();
    }
    catch (EmployeeRuleException)
    {
        Check(true, text);
        return;
    }
    throw new Exception("Expected rejection: " + text);
}
Check(!RecruitmentRules.CanMoveApplication("HIRED", "SCREENING", true), "Hired cannot reopen");
Check(
    RecruitmentRules.CanMoveApplication("NEW", "SHORTLISTED")
        && RecruitmentRules.CanMoveApplication("ON_HOLD", "SCREENING")
        && !RecruitmentRules.CanMoveApplication("REJECTED", "SHORTLISTED"),
    "Application screening transitions are constrained"
);
Check(!RecruitmentRules.CanMoveOffer("DRAFT", "SENT"), "Offers require approval");
Check(
    RecruitmentRules.CanMoveVacancy("DRAFT", "OPEN")
        && !RecruitmentRules.CanMoveVacancy("CLOSED", "OPEN"),
    "Vacancy lifecycle prevents reopening closed records"
);
Check(
    RecruitmentRules.PostingStatus("ACTIVE", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 2))
        == "EXPIRED",
    "Expired postings display as expired without deletion"
);
Check(
    RecruitmentRules.DecisionDue(new DateOnly(2026, 10, 2), 3) == new DateOnly(2026, 10, 7),
    "Decision dates skip weekends"
);
Check(
    Attribute.IsDefined(
        typeof(RecruitmentModel).GetProperty(nameof(RecruitmentModel.DecisionInput))!,
        typeof(ValidateNeverAttribute)
    ),
    "Vacancy submissions ignore unrelated hiring-decision validation"
);
foreach (
    var type in new[]
    {
        typeof(RecruitmentStoredFile),
        typeof(JobRequisition),
        typeof(JobRequisitionApproval),
        typeof(JobPosting),
        typeof(ApplicationInvitation),
        typeof(RecruitmentEmail),
        typeof(RecruitmentStatusHistory),
        typeof(ApplicationScreeningAssessment),
        typeof(ApplicantFillUpForm),
        typeof(ApplicantFillUpSubmission),
        typeof(ApplicantEmergencyContact),
        typeof(InterviewFeedback),
        typeof(ApplicationDecision),
        typeof(ApplicationInterviewer),
        typeof(ApplicantDocument),
        typeof(OnboardingTask),
        typeof(JobVacancy),
        typeof(JobApplication),
        typeof(JobOffer),
        typeof(ApplicationInterview),
    }
)
{
    var model = db.Model.FindEntityType(type)!;
    var columns = string.Join(
        ',',
        model.GetProperties().Select(p => "[" + p.GetColumnName() + "]")
    );
#pragma warning disable EF1002
    await db.Database.ExecuteSqlRawAsync(
        $"SELECT TOP(0) {columns} FROM dbo.[{model.GetTableName()}]",
        ct
    );
#pragma warning restore EF1002
}
Check(true, "All recruitment mappings match deployed schema");
var companyId = await db
    .Companies.Where(c => c.IsActive && c.DeletedAt == null)
    .OrderBy(c => c.Id)
    .Select(c => c.Id)
    .FirstAsync(ct);
var toolsModule = await db
    .Modules.AsNoTracking()
    .SingleAsync(m => m.ModuleCode == "RECRUITMENT_TOOLS", ct);
Check(
    toolsModule.RouteSlug == RecruitmentModuleSlugs.Tools
        && toolsModule.IsActive
        && toolsModule.DeletedAt == null,
    "Recruitment Tools is an active standalone module"
);
Check(
    await db.RoleModulePermissions.AnyAsync(p => p.ModuleId == toolsModule.Id && p.CanView, ct),
    "Recruitment Tools has database-backed access rights"
);
var actor = await db
    .UserRoles.Where(r =>
        r.Role.RoleCode == "SYSTEM_DEVELOPER" && r.User.IsActive && r.User.DeletedAt == null
    )
    .Select(r => r.UserId)
    .FirstAsync(ct);
var roleId = await db
    .Roles.Where(r => r.RoleCode == "SYSTEM_DEVELOPER")
    .Select(r => r.Id)
    .SingleAsync(ct);
var folder = Directory.CreateTempSubdirectory("recruitment-check-").FullName;
var fileConfig = new ConfigurationBuilder()
    .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["Recruitment:Files:Path"] = Path.Combine(folder, "documents"),
        }
    )
    .Build();
var storage = new LocalRecruitmentFileStorage(
    new TestEnvironment { ContentRootPath = folder, WebRootPath = Path.Combine(folder, "wwwroot") },
    fileConfig,
    new CommandRecruitmentFileScanner(fileConfig)
);
IFormFile FileInput(string name, string type, byte[] content) =>
    new FormFile(new MemoryStream(content), 0, content.Length, "cv", name)
    {
        Headers = new HeaderDictionary(),
        ContentType = type,
    };
await Reject(
    async () =>
        await storage.StoreAsync(
            FileInput(
                "fake.pdf",
                "application/pdf",
                "MZ executable pretending to be a CV"u8.ToArray()
            ),
            ct
        ),
    "Renamed executable rejected by file signature"
);
await Reject(
    async () =>
        await storage.StoreAsync(
            FileInput("large.pdf", "application/pdf", new byte[5 * 1024 * 1024 + 1]),
            ct
        ),
    "Oversized CV rejected"
);
await Reject(
    async () =>
        await storage.StoreAsync(
            FileInput("test.pdf", "image/png", "%PDF-1.4 test document"u8.ToArray()),
            ct
        ),
    "Mismatched document MIME rejected"
);
var stored = await storage.StoreAsync(
    FileInput("../test.pdf", "application/pdf", "%PDF-1.4 test document"u8.ToArray()),
    ct
);
Check(
    stored.Key != stored.Name
        && stored.Name == "test.pdf"
        && stored.Scan == "quarantined"
        && !await storage.ScanAsync(stored.Key, ct),
    "Random private storage keys and fail-closed scanner quarantine"
);
var developmentFileConfig = new ConfigurationBuilder()
    .AddInMemoryCollection(
        new Dictionary<string, string?>
        {
            ["Recruitment:Files:Path"] = Path.Combine(folder, "documents"),
            ["Recruitment:Files:AllowValidatedDownloadsWithoutScanner"] = "true",
        }
    )
    .Build();
var developmentStorage = new LocalRecruitmentFileStorage(
    new TestEnvironment { ContentRootPath = folder, WebRootPath = Path.Combine(folder, "wwwroot") },
    developmentFileConfig,
    new CommandRecruitmentFileScanner(
        developmentFileConfig,
        new TestEnvironment
        {
            ContentRootPath = folder,
            WebRootPath = Path.Combine(folder, "wwwroot"),
        }
    )
);
Check(
    await developmentStorage.ScanAsync(stored.Key, ct),
    "Development-only validated document fallback permits authorized local review"
);
storage.RemoveUncommitted(stored.Key);
var dp = DataProtectionProvider.Create(new DirectoryInfo(folder));
var http = new HttpContextAccessor();
void Actor(long id)
{
    var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, id.ToString()),
        new(ClaimTypes.Role, "SYSTEM_DEVELOPER"),
        new("company_id", companyId.ToString()),
    };
    var employeeId = db.Users.Where(u => u.Id == id).Select(u => u.EmployeeId).SingleOrDefault();
    if (employeeId.HasValue)
        claims.Add(new("employee_id", employeeId.Value.ToString()));
    http.HttpContext = new DefaultHttpContext
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
    };
}
Actor(actor);
var company = new CurrentCompanyContext(http);
var clock = new CompanyTimeService(db, company);
var audit = new HrmsAuditWriter(db, http);
var parameters = new SystemParameterService(db, company);
var lifecycle = new EmployeeLifecycleService(db, audit, http, company, parameters, clock);
var protection = PersonalDataProtector.CreateForStandaloneVerifier(
    dp,
    new TestEnvironment { ContentRootPath = folder }
);
var navigation = new NavigationPermissionService(
    db,
    new RoleDashboardCatalog(),
    new MemoryCache(new MemoryCacheOptions()),
    new NavigationCacheSignal(),
    Options.Create(
        new HrmsLogin.Options.NavigationOptions { DatabaseDriven = true, CacheSeconds = 0 }
    ),
    NullLogger<NavigationPermissionService>.Instance,
    http,
    clock
);
var security = new RecruitmentSecurity(
    db,
    navigation,
    http,
    company,
    new CompanyContextService(db)
);
var hash = new PasswordHasher<UserAccount>();
var onboarding = new OnboardingPasswordProvider(
    new ConfigurationBuilder()
        .AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                [OnboardingPasswordProvider.ConfigurationKey] = "Test-" + Guid.NewGuid() + "aA1!",
            }
        )
        .Build()
);
var creation = new EmployeeCreationService(
    db,
    lifecycle,
    audit,
    protection,
    parameters,
    hash,
    new UserGroupGrantService(db, navigation, http)
);
var settings = new RecruitmentSettings(
    db,
    new ConfigurationBuilder()
        .AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Recruitment:PublicBaseUrl"] = "http://localhost:7248",
                ["Recruitment:AllowLoopbackEmailLinks"] = "true",
            }
        )
        .Build()
);
try
{
    _ = new RecruitmentSettings(
        db,
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Recruitment:PublicBaseUrl"] = "http://localhost:7248",
                }
            )
            .Build()
    ).PublicUrl(string.Empty);
    throw new Exception("Expected localhost recruitment URL rejection");
}
catch (EmployeeRuleException)
{
    Check(
        true,
        "Candidate email links reject localhost unless an explicit test override is enabled"
    );
}
var messaging = new RecruitmentMessaging(db, dp, settings);
var service = new RecruitmentService(
    db,
    lifecycle,
    audit,
    protection,
    creation,
    security,
    messaging,
    settings,
    clock
);
string Version(byte[] bytes) => Convert.ToBase64String(bytes);
async Task<string> Token(long app, string purpose)
{
    var mail = await db.Set<RecruitmentEmail>()
        .AsNoTracking()
        .Where(m => m.ApplicationId == app && m.TemplateCode == purpose)
        .OrderByDescending(m => m.Id)
        .FirstAsync(ct);
    var body = JsonSerializer
        .Deserialize<RecruitmentMail>(
            dp.CreateProtector("Recruitment.Email.v1").Unprotect(mail.Payload)
        )!
        .Body;
    return Regex.Match(body, @"token=([A-Za-z0-9_-]+)").Groups[1].Value;
}
await using var tx = await db.Database.BeginTransactionAsync(
    System.Data.IsolationLevel.Serializable,
    ct
);
try
{
    var employee = await db
        .Employees.Where(e => e.CompanyId == companyId && e.IsActive && e.DeletedAt == null)
        .OrderBy(e => e.Id)
        .FirstAsync(ct);
    var supervisorId = employee.Id;
    employee = new Employee
    {
        CompanyId = companyId,
        BranchId = employee.BranchId,
        DepartmentId = employee.DepartmentId,
        PositionId = employee.PositionId,
        JobGradeId = employee.JobGradeId,
        SuperiorId = supervisorId,
        FullName = "Rollback interviewer",
        EmployeeNo = "TEST-" + Guid.NewGuid().ToString("N")[..12],
        DateOfJoining = new DateOnly(2020, 1, 1),
        EmploymentTypeId = employee.EmploymentTypeId,
        StatusId = employee.StatusId,
        IsActive = true,
        CreatedAt = DateTimeOffset.UtcNow,
    };
    db.Add(employee);
    await db.SaveChangesAsync(ct);
    var requester = await db.Users.SingleAsync(u => u.Id == actor, ct);
    requester.EmployeeId = employee.Id;
    var reviewer = new UserAccount
    {
        Email = "recruitment-test-" + Guid.NewGuid().ToString("N") + "@example.invalid",
        EmployeeId = null,
        IsActive = true,
        PasswordHash = hash.HashPassword(null!, Guid.NewGuid().ToString()),
        CreatedAt = DateTimeOffset.UtcNow,
        UpdatedAt = DateTimeOffset.UtcNow,
    };
    db.Add(reviewer);
    await db.SaveChangesAsync(ct);
    db.Add(
        new UserRole
        {
            UserId = reviewer.Id,
            RoleId = roleId,
            IsPrimary = true,
            ValidFrom = new DateOnly(2000, 1, 1),
        }
    );
    db.Add(
        new UserCompanyAccess
        {
            UserId = reviewer.Id,
            CompanyId = companyId,
            IsDefault = true,
        }
    );
    await db.SaveChangesAsync(ct);
    var position = await db
        .Positions.Where(p =>
            p.CompanyId == companyId
            && p.IsActive
            && p.DeletedAt == null
            && p.DepartmentId == employee.DepartmentId
        )
        .FirstAsync(ct);
    var today = await clock.GetTodayAsync(ct);
    Actor(reviewer.Id);
    var unlinkedRequest = await service.RequisitionAsync(
        new()
        {
            PositionId = position.Id,
            Headcount = 1,
            TargetDate = today.AddDays(30),
            Notes = "Unlinked requester test",
            ReasonId = await lifecycle.ReferenceAsync("REQUISITION_REASON", "NEW_ROLE", ct),
            FirstApproverId = actor,
            Action = "submit",
        },
        ct
    );
    Check(
        await db.Set<JobRequisition>()
            .AnyAsync(
                r =>
                    r.Id == unlinkedRequest
                    && r.RequestedByEmployeeId == null
                    && r.CreatedBy == reviewer.Id,
                ct
            ),
        "Company-authorized user can submit a requisition without a company employee link"
    );
    Actor(actor);
    var request = new RecruitmentWorkflowInput
    {
        PositionId = position.Id,
        Headcount = 3,
        TargetDate = today.AddDays(30),
        Notes = "Rollback-only recruitment test",
        ReasonId = await lifecycle.ReferenceAsync("REQUISITION_REASON", "NEW_ROLE", ct),
        FirstApproverId = reviewer.Id,
        Action = "save",
    };
    var req = await service.RequisitionAsync(request, ct);
    var requestRow = await db.Set<JobRequisition>()
        .AsNoTracking()
        .SingleAsync(r => r.Id == req, ct);
    Check(
        await db.ReferenceValues.AnyAsync(
            s => s.Id == requestRow.StatusId && s.ValueCode == "DRAFT",
            ct
        ),
        "Requester can save a requisition draft"
    );
    request.Id = req;
    request.RowVersion = Version(requestRow.RowVersion);
    var staleRequestVersion = request.RowVersion;
    request.Notes = "Updated rollback-only recruitment test";
    await service.RequisitionAsync(request, ct);
    requestRow = await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r => r.Id == req, ct);
    request.RowVersion = staleRequestVersion;
    await Reject(
        async () => await service.RequisitionAsync(request, ct),
        "Stale requisition draft cannot overwrite a newer save"
    );
    request.RowVersion = Version(requestRow.RowVersion);
    request.Action = "submit";
    await service.RequisitionAsync(request, ct);
    requestRow = await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r => r.Id == req, ct);
    request.RowVersion = Version(requestRow.RowVersion);
    request.Action = "approve";
    Check(
        requestRow.ApprovalLevels == 2
            && requestRow.SecondApproverId.HasValue
            && requestRow.SecondApproverId != requestRow.FirstApproverId,
        "Requisition automatically assigns a distinct Super Admin final approver"
    );
    var vacancyInput = new RecruitmentInput
    {
        RequisitionId = req,
        PositionId = position.Id,
        Title = "Rollback-only recruitment test",
        Openings = 2,
        OpeningDate = today,
        ClosingDate = today.AddDays(30),
        Status = "DRAFT",
        OverrideReason = "Test approved capacity override",
    };
    await Reject(
        async () => await service.SaveAsync("job-vacancies", vacancyInput, ct),
        "Vacancy cannot be created from an unapproved requisition"
    );
    await Reject(
        async () =>
            await service.SaveAsync(
                "job-vacancies",
                new()
                {
                    PositionId = position.Id,
                    Title = "Direct vacancy",
                    Openings = 1,
                    OpeningDate = today,
                    ClosingDate = today.AddDays(30),
                    Status = "DRAFT",
                },
                ct
            ),
        "New vacancy requires an approved requisition"
    );
    Actor(requestRow.SecondApproverId!.Value);
    await Reject(
        async () => await service.RequisitionAsync(request, ct),
        "Super Admin cannot skip the first approval"
    );
    Actor(actor);
    await Reject(
        async () => await service.RequisitionAsync(request, ct),
        "Requester self-approval blocked"
    );
    request.Action = "save";
    await Reject(
        async () => await service.RequisitionAsync(request, ct),
        "Submitted requisition is locked against requester editing"
    );
    request.Action = "approve";
    Actor(reviewer.Id);
    request.Action = "reject";
    request.ApprovalComment = null;
    await Reject(
        async () => await service.RequisitionAsync(request, ct),
        "Rejection requires a comment"
    );
    request.Action = "approve";
    await service.RequisitionAsync(request, ct);
    Actor(actor);
    Check(
        await db.Set<JobRequisition>()
            .AnyAsync(
                r =>
                    r.Id == req
                    && db.ReferenceValues.Any(s =>
                        s.Id == r.StatusId && s.ValueCode == "SUBMITTED"
                    ),
                ct
            ),
        "Request stays submitted after the first approval"
    );
    request.RowVersion = Version(
        (await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r => r.Id == req, ct)).RowVersion
    );
    Actor(requestRow.SecondApproverId.Value);
    await service.RequisitionAsync(request, ct);
    Actor(actor);
    Check(
        await db.Set<JobRequisition>()
            .AnyAsync(
                r =>
                    r.Id == req
                    && db.ReferenceValues.Any(s => s.Id == r.StatusId && s.ValueCode == "APPROVED"),
                ct
            ),
        "Super Admin completes the final requisition approval"
    );
    var rejectedInput = new RecruitmentWorkflowInput
    {
        PositionId = position.Id,
        Headcount = 1,
        TargetDate = today.AddDays(45),
        Notes = "Rollback rejection test",
        ReasonId = await lifecycle.ReferenceAsync("REQUISITION_REASON", "NEW_ROLE", ct),
        FirstApproverId = reviewer.Id,
        Action = "submit",
    };
    var rejectedRequest = await service.RequisitionAsync(rejectedInput, ct);
    var rejectedRow = await db.Set<JobRequisition>()
        .AsNoTracking()
        .SingleAsync(r => r.Id == rejectedRequest, ct);
    rejectedInput.Id = rejectedRequest;
    rejectedInput.RowVersion = Version(rejectedRow.RowVersion);
    rejectedInput.Action = "reject";
    rejectedInput.ApprovalComment = "Headcount is not approved for this test.";
    Actor(reviewer.Id);
    await service.RequisitionAsync(rejectedInput, ct);
    Actor(actor);
    Check(
        await db.Set<JobRequisition>()
            .AnyAsync(
                r =>
                    r.Id == rejectedRequest
                    && db.ReferenceValues.Any(s => s.Id == r.StatusId && s.ValueCode == "REJECTED"),
                ct
            ),
        "Assigned first approver can reject with a recorded comment"
    );
    var vacancy = await service.SaveAsync("job-vacancies", vacancyInput, ct);
    var vacancyRow = await db.Set<JobVacancy>()
        .AsNoTracking()
        .SingleAsync(v => v.Id == vacancy, ct);
    vacancyInput.Id = vacancy;
    vacancyInput.RowVersion = Version(vacancyRow.RowVersion);
    vacancyInput.Status = "OPEN";
    await service.SaveAsync("job-vacancies", vacancyInput, ct);
    Check(vacancy > 0, "Approved request linked to vacancy");
    var secondInput = new RecruitmentInput
    {
        RequisitionId = req,
        PositionId = position.Id,
        Title = "Second rollback vacancy",
        Openings = 1,
        OpeningDate = today,
        ClosingDate = today.AddDays(30),
        Status = "DRAFT",
        OverrideReason = "Test approved capacity override",
    };
    var secondVacancy = await service.SaveAsync("job-vacancies", secondInput, ct);
    await Reject(
        async () =>
            await service.SaveAsync(
                "job-vacancies",
                new()
                {
                    RequisitionId = req,
                    PositionId = position.Id,
                    Title = "Over allocated vacancy",
                    Openings = 1,
                    OpeningDate = today,
                    ClosingDate = today.AddDays(30),
                    Status = "DRAFT",
                },
                ct
            ),
        "Vacancy openings cannot exceed remaining approved headcount"
    );
    Check(
        await db.Set<JobRequisition>()
            .AnyAsync(
                r =>
                    r.Id == req
                    && db.ReferenceValues.Any(s =>
                        s.Id == r.StatusId && s.ValueCode == "FULFILLED"
                    ),
                ct
            ),
        "Multiple vacancies consume approved headcount and fulfil the allocation"
    );
    var platform = await db
        .ReferenceValues.Where(r =>
            r.ReferenceType.TypeCode == "JOB_PLATFORM"
            && r.IsActive
            && r.DeletedAt == null
            && (r.CompanyId == null || r.CompanyId == companyId)
        )
        .Select(r => r.Id)
        .FirstAsync(ct);
    await Reject(
        async () =>
            await service.PostingAsync(
                new()
                {
                    VacancyId = secondVacancy,
                    PlatformId = platform,
                    Url = "https://example.invalid/jobs/test",
                    PostedDate = today,
                    ExpiryDate = today.AddDays(14),
                },
                ct
            ),
        "Draft vacancy cannot be published"
    );
    var secondRow = await db.Set<JobVacancy>()
        .AsNoTracking()
        .SingleAsync(v => v.Id == secondVacancy, ct);
    secondInput.Id = secondVacancy;
    secondInput.RowVersion = Version(secondRow.RowVersion);
    secondInput.Status = "OPEN";
    await service.SaveAsync("job-vacancies", secondInput, ct);
    var postingInput = new RecruitmentWorkflowInput
    {
        VacancyId = secondVacancy,
        PlatformId = platform,
        Url = "https://example.invalid/jobs/test",
        PostedDate = today,
        ExpiryDate = today.AddDays(14),
    };
    var posting = await service.PostingAsync(postingInput, ct);
    secondRow = await db.Set<JobVacancy>()
        .AsNoTracking()
        .SingleAsync(v => v.Id == secondVacancy, ct);
    secondInput.RowVersion = Version(secondRow.RowVersion);
    secondInput.Status = "CLOSED";
    secondInput.ConfirmVacancyClosure = true;
    await Reject(
        async () => await service.SaveAsync("job-vacancies", secondInput, ct),
        "Active postings must be removed before vacancy closure"
    );
    var postingRow = await db.Set<JobPosting>()
        .AsNoTracking()
        .SingleAsync(p => p.Id == posting, ct);
    postingInput.Id = posting;
    postingInput.RowVersion = Version(postingRow.RowVersion);
    postingInput.Action = "close";
    await service.PostingAsync(postingInput, ct);
    secondRow = await db.Set<JobVacancy>()
        .AsNoTracking()
        .SingleAsync(v => v.Id == secondVacancy, ct);
    secondInput.RowVersion = Version(secondRow.RowVersion);
    await service.SaveAsync("job-vacancies", secondInput, ct);
    secondRow = await db.Set<JobVacancy>()
        .AsNoTracking()
        .SingleAsync(v => v.Id == secondVacancy, ct);
    secondInput.RowVersion = Version(secondRow.RowVersion);
    secondInput.Status = "OPEN";
    await Reject(
        async () => await service.SaveAsync("job-vacancies", secondInput, ct),
        "Closed vacancy cannot be reopened"
    );
    var publicVacancyToken = await service.CreatePublicVacancyTokenAsync(vacancy, dp, ct);
    var publicVacancy = await service.PublicVacancyAsync(publicVacancyToken, dp, ct);
    Check(
        publicVacancy.VacancyId == vacancy
            && publicVacancy.Company.Length > 0
            && publicVacancy.Title == vacancyInput.Title,
        "Protected public vacancy token resolves server-owned company and vacancy details"
    );
    var publicEmail = "public-" + Guid.NewGuid().ToString("N") + "@example.invalid";
    var publicPhone = "011" + Random.Shared.Next(10000000, 99999999);
    var publicSource = await db
        .ReferenceValues.Where(r =>
            r.ReferenceType.TypeCode == "APPLICATION_SOURCE"
            && r.IsActive
            && r.DeletedAt == null
            && (r.CompanyId == null || r.CompanyId == companyId)
        )
        .Select(r => (long?)r.Id)
        .FirstOrDefaultAsync(ct);
    var publicInput = new RecruitmentInput
    {
        FullName = "Rollback public candidate",
        PersonalEmail = publicEmail,
        MobileNo = publicPhone,
        SourceId = publicSource,
        ExpectedSalary = 4200,
        NoticePeriodDays = 14,
        CoverNote = "Rollback-only public application",
        DataConsent = true,
        PrivacyNoticeVersion = "RECRUITMENT_V1",
    };
    var publicCandidateToken = await service.StartPublicApplicationAsync(
        publicVacancyToken,
        publicInput,
        dp,
        ct
    );
    var publicApp = await db.Set<JobApplication>()
        .Where(a => a.VacancyId == vacancy && a.CoverNote == publicInput.CoverNote)
        .Select(a => a.Id)
        .SingleAsync(ct);
    Check(
        await db.Set<JobApplication>()
            .AnyAsync(
                a =>
                    a.Id == publicApp
                    && db.ReferenceValues.Any(r => r.Id == a.StatusId && r.ValueCode == "INVITED"),
                ct
            ),
        "Public application starts as an expiring private draft"
    );
    await Reject(
        async () =>
            await service.StartPublicApplicationAsync(publicVacancyToken, publicInput, dp, ct),
        "Duplicate public application for the same vacancy is blocked"
    );
    var publicCandidateView = await service.CandidateViewAsync(publicCandidateToken, dp, ct);
    Check(
        publicCandidateView.Input.CoverNote == publicInput.CoverNote
            && publicCandidateView.Input.PersonalEmail == publicEmail,
        "Public contact and cover note continue into the encrypted draft"
    );
    publicCandidateView.Input.DataConsent = true;
    var candidatePage = new CandidateModel(service, dp, storage)
    {
        Token = publicCandidateToken,
        Input = publicCandidateView.Input,
        Cv = FileInput(
            "public.pdf",
            "application/pdf",
            "%PDF-1.4 one-step candidate upload"u8.ToArray()
        ),
        PageContext = new Microsoft.AspNetCore.Mvc.RazorPages.PageContext
        {
            HttpContext = new DefaultHttpContext(),
        },
    };
    await candidatePage.OnPostAsync("submit", ct);
    Check(
        candidatePage.Finished
            && !candidatePage.ModelState.Any(entry => entry.Value?.Errors.Count > 0)
            && await db.Set<ApplicantDocument>()
                .AnyAsync(d => d.ApplicationId == publicApp && d.DeletedAt == null, ct),
        "Candidate can upload a CV and submit the application in one action"
    );
    var publicAppRow = await db.Set<JobApplication>()
        .AsNoTracking()
        .SingleAsync(a => a.Id == publicApp, ct);
    await service.ScreenApplicationAsync(
        new()
        {
            ApplicationId = publicApp,
            RowVersion = Version(publicAppRow.RowVersion),
            Action = "ASSESS",
            OverallRating = 4,
            QualificationMatch = 4,
            ExperienceMatch = 4,
            SalaryCompatibility = 3,
            AvailabilityAssessment = 4,
            Recommendation = "SHORTLIST",
            Strengths = "Relevant experience",
            InternalComments = "Rollback only",
        },
        ct
    );
    Check(
        await db.Set<ApplicationScreeningAssessment>()
            .CountAsync(a => a.ApplicationId == publicApp, ct) == 1,
        "Structured screening assessment is stored as append-only history"
    );
    publicAppRow = await db.Set<JobApplication>()
        .AsNoTracking()
        .SingleAsync(a => a.Id == publicApp, ct);
    var preScreenVersion = Version(publicAppRow.RowVersion);
    await service.ScreenApplicationAsync(
        new()
        {
            ApplicationId = publicApp,
            RowVersion = preScreenVersion,
            Action = "START_SCREENING",
        },
        ct
    );
    await Reject(
        async () =>
            await service.ScreenApplicationAsync(
                new()
                {
                    ApplicationId = publicApp,
                    RowVersion = preScreenVersion,
                    Action = "SHORTLIST",
                },
                ct
            ),
        "Stale screening action cannot overwrite a newer stage"
    );
    publicAppRow = await db.Set<JobApplication>()
        .AsNoTracking()
        .SingleAsync(a => a.Id == publicApp, ct);
    await Reject(
        async () =>
            await service.ScreenApplicationAsync(
                new()
                {
                    ApplicationId = publicApp,
                    RowVersion = Version(publicAppRow.RowVersion),
                    Action = "HOLD",
                },
                ct
            ),
        "Putting an application on hold requires a reason"
    );
    await service.ScreenApplicationAsync(
        new()
        {
            ApplicationId = publicApp,
            RowVersion = Version(publicAppRow.RowVersion),
            Action = "SHORTLIST",
        },
        ct
    );
    publicAppRow = await db.Set<JobApplication>()
        .AsNoTracking()
        .SingleAsync(a => a.Id == publicApp, ct);
    Check(
        publicAppRow.ShortlistedAt.HasValue
            && await db.ReferenceValues.AnyAsync(
                r => r.Id == publicAppRow.StatusId && r.ValueCode == "SHORTLISTED",
                ct
            ),
        "Shortlisting records its stage and timestamp without scheduling an interview"
    );
    await service.ScreenApplicationAsync(
        new()
        {
            ApplicationId = publicApp,
            RowVersion = Version(publicAppRow.RowVersion),
            Action = "REJECT",
            Reason = "Does not meet this role's final screening threshold.",
            SendCandidateEmail = true,
        },
        ct
    );
    publicAppRow = await db.Set<JobApplication>()
        .AsNoTracking()
        .SingleAsync(a => a.Id == publicApp, ct);
    await service.ScreenApplicationAsync(
        new()
        {
            ApplicationId = publicApp,
            RowVersion = Version(publicAppRow.RowVersion),
            Action = "REOPEN",
            Reason = "Approved screening correction.",
        },
        ct
    );
    Check(
        await db.Set<RecruitmentStatusHistory>()
            .CountAsync(h => h.ApplicationId == publicApp && h.DeletedAt == null, ct) >= 5
            && await db.Set<RecruitmentEmail>()
                .AnyAsync(
                    e => e.ApplicationId == publicApp && e.TemplateCode == "APPLICATION_REJECTED",
                    ct
                ),
        "Screening status history and optional candidate-safe rejection email are queued transactionally"
    );
    var app = await service.InviteCandidateAsync(
        new()
        {
            VacancyId = vacancy,
            Name = "Rollback candidate",
            Email = "candidate-" + Guid.NewGuid().ToString("N") + "@example.invalid",
        },
        ct
    );
    var token = await Token(app, "APPLICATION");
    Check(token.Length > 30, "Candidate token delivered only through encrypted outbox");
    await Reject(
        async () => await service.CandidateViewAsync("invalid-token", dp, ct),
        "Invalid invitation rejected"
    );
    var invitation = await db.Set<ApplicationInvitation>()
        .SingleAsync(i => i.ApplicationId == app && i.Purpose == "APPLICATION", ct);
    invitation.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
    await db.SaveChangesAsync(ct);
    await Reject(
        async () => await service.CandidateViewAsync(token, dp, ct),
        "Expired invitation rejected"
    );
    invitation.ExpiresAt = DateTimeOffset.UtcNow.AddDays(7);
    invitation.RevokedAt = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync(ct);
    await Reject(
        async () => await service.CandidateViewAsync(token, dp, ct),
        "Revoked invitation rejected"
    );
    invitation.RevokedAt = null;
    await db.SaveChangesAsync(ct);
    var view = await service.CandidateViewAsync(token, dp, ct);
    var input = view.Input;
    input.MobileNo = "0123456789";
    input.IdentityNumber = "SHOULD-NOT-BE-SAVED";
    await service.SubmitCandidateAsync(token, input, "draft", dp, null, ct);
    view = await service.CandidateViewAsync(token, dp, ct);
    Check(view.Input.IdentityNumber == null, "Initial draft excludes identity data");
    var staleDraft = new RecruitmentInput { RowVersion = input.RowVersion };
    await Reject(
        async () => await service.SubmitCandidateAsync(token, staleDraft, "draft", dp, null, ct),
        "Stale candidate draft cannot overwrite a newer save"
    );
    input = view.Input;
    input.DataConsent = true;
    await Reject(
        async () => await service.SubmitCandidateAsync(token, input, "submit", dp, null, ct),
        "Submission requires CV without consuming token"
    );
    await Reject(
        async () =>
            await service.AddCandidateDocumentAsync(
                token,
                new("identity.pdf", "identity.pdf", "application/pdf", "test", "quarantined"),
                "IDENTITY",
                ct
            ),
        "Candidate document type is restricted to CV or supporting material"
    );
    await service.AddCandidateDocumentAsync(
        token,
        new("test.pdf", "test.pdf", "application/pdf", "test", "quarantined"),
        "CV",
        ct
    );
    await service.AddCandidateDocumentAsync(
        token,
        new("support.pdf", "support.pdf", "application/pdf", "support", "quarantined"),
        "SUPPORTING",
        ct
    );
    Check(
        await db.Set<ApplicantDocument>()
            .CountAsync(
                d =>
                    d.ApplicationId == app
                    && d.DeletedAt == null
                    && d.Metadata != null
                    && d.Metadata.Contains("\"kind\":\"CV\""),
                ct
            ) == 1
            && await db.Set<ApplicantDocument>()
                .AnyAsync(
                    d =>
                        d.ApplicationId == app
                        && d.DeletedAt == null
                        && d.Metadata != null
                        && d.Metadata.Contains("\"kind\":\"SUPPORTING\""),
                    ct
                ),
        "Current CV is identified while supporting document history is retained"
    );
    view = await service.CandidateViewAsync(token, dp, ct);
    input = view.Input;
    input.DataConsent = true;
    await service.SubmitCandidateAsync(token, input, "submit", dp, "127.0.0.1", ct);
    Check(
        await db.Set<JobApplication>()
            .AnyAsync(
                a =>
                    a.Id == app
                    && db.ReferenceValues.Any(r => r.Id == a.StatusId && r.ValueCode == "NEW"),
                ct
            ),
        "Candidate submission moves application to New"
    );
    await Reject(
        async () => await service.CandidateViewAsync(token, dp, ct),
        "Consumed invitation cannot be reused"
    );
    var submittedApp = await db.Set<JobApplication>()
        .AsNoTracking()
        .SingleAsync(a => a.Id == app, ct);
    await service.ScreenApplicationAsync(
        new()
        {
            ApplicationId = app,
            RowVersion = Version(submittedApp.RowVersion),
            Action = "START_SCREENING",
        },
        ct
    );
    submittedApp = await db.Set<JobApplication>().AsNoTracking().SingleAsync(a => a.Id == app, ct);
    await service.ScreenApplicationAsync(
        new()
        {
            ApplicationId = app,
            RowVersion = Version(submittedApp.RowVersion),
            Action = "SHORTLIST",
        },
        ct
    );
    submittedApp = await db.Set<JobApplication>().AsNoTracking().SingleAsync(a => a.Id == app, ct);
    var blockedInterview = new RecruitmentInput
    {
        ApplicationId = app,
        RoundNo = 1,
        Status = "SCHEDULED",
        ScheduledStart = DateTimeOffset.UtcNow.AddDays(-1),
        ScheduledEnd = DateTimeOffset.UtcNow.AddDays(-1).AddHours(1),
        InterviewerIds = [employee.Id],
        LeadInterviewerId = employee.Id,
        MeetingUrl = "https://zoom.us/j/test",
    };
    await Reject(
        async () => await service.SaveAsync("interviews", blockedInterview, ct),
        "Interview scheduling is blocked before the employee fill-up form is ready"
    );
    await tx.CreateSavepointAsync("optional_direct_interview", ct);
    var directSettings = new RecruitmentSettings(
        db,
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Recruitment:RequireFillUpBeforeInterview"] = "false",
                }
            )
            .Build()
    );
    var directService = new RecruitmentService(
        db,
        lifecycle,
        audit,
        protection,
        creation,
        security,
        messaging,
        directSettings,
        clock
    );
    var directInterview = await directService.SaveAsync("interviews", blockedInterview, ct);
    Check(
        directInterview > 0
            && await db.Set<JobApplication>()
                .AnyAsync(
                    a =>
                        a.Id == app
                        && db.ReferenceValues.Any(r =>
                            r.Id == a.StatusId && r.ValueCode == "INTERVIEW"
                        ),
                    ct
                ),
        "Optional direct interview workflow advances a shortlisted application when explicitly enabled"
    );
    await tx.RollbackToSavepointAsync("optional_direct_interview", ct);
    db.ChangeTracker.Clear();
    var fillUpId = await service.InviteFillUpAsync(app, Version(submittedApp.RowVersion), ct);
    var fillUpToken = await Token(app, "FILLUP");
    var invitedFillUp = await db.Set<ApplicantFillUpForm>()
        .AsNoTracking()
        .SingleAsync(f => f.Id == fillUpId, ct);
    await service.UpdateFillUpAsync(
        new()
        {
            FormId = fillUpId,
            RowVersion = Version(invitedFillUp.RowVersion),
            Action = "REVOKE",
        },
        ct
    );
    await Reject(
        async () => await service.CandidateViewAsync(fillUpToken, dp, ct),
        "Revoked employee fill-up link cannot be reused"
    );
    invitedFillUp = await db.Set<ApplicantFillUpForm>()
        .AsNoTracking()
        .SingleAsync(f => f.Id == fillUpId, ct);
    await service.UpdateFillUpAsync(
        new()
        {
            FormId = fillUpId,
            RowVersion = Version(invitedFillUp.RowVersion),
            Action = "RESEND",
        },
        ct
    );
    fillUpToken = await Token(app, "FILLUP");
    var fillUpView = await service.CandidateViewAsync(fillUpToken, dp, ct);
    var relationship = await db
        .ReferenceValues.Where(r =>
            r.ReferenceType.TypeCode == "RELATIONSHIP"
            && r.IsActive
            && r.DeletedAt == null
            && (r.CompanyId == null || r.CompanyId == companyId)
        )
        .Select(r => r.Id)
        .FirstAsync(ct);
    fillUpView.Input.Address = "1 Test Street";
    fillUpView.Input.PermanentAddress = "1 Test Street";
    fillUpView.Input.AddressCountry = "Malaysia";
    fillUpView.Input.AvailabilityDate = today.AddDays(30);
    fillUpView.Input.InformationDeclaration = true;
    fillUpView.Input.DataConsent = true;
    fillUpView.Input.Skills = "Verification";
    fillUpView.Input.EmergencyContacts =
    [
        new()
        {
            ContactName = "Rollback contact",
            RelationshipId = relationship,
            ContactNo = "0123456789",
            IsPrimary = true,
        },
    ];
    await service.SubmitCandidateAsync(fillUpToken, fillUpView.Input, "draft", dp, "127.0.0.1", ct);
    var fillUpDraft = await db.Set<ApplicantFillUpForm>()
        .AsNoTracking()
        .SingleAsync(f => f.Id == fillUpId, ct);
    Check(
        fillUpDraft.Status == "FILLUP_IN_PROGRESS" && fillUpDraft.ProgressPercent > 0,
        "Employee fill-up draft saves protected progress and can be restored"
    );
    await Reject(
        async () =>
            await service.SubmitCandidateAsync(
                fillUpToken,
                fillUpView.Input,
                "draft",
                dp,
                null,
                ct
            ),
        "Stale candidate fill-up draft is rejected"
    );
    fillUpView = await service.CandidateViewAsync(fillUpToken, dp, ct);
    fillUpView.Input.InformationDeclaration = true;
    fillUpView.Input.DataConsent = true;
    await service.SubmitCandidateAsync(
        fillUpToken,
        fillUpView.Input,
        "submit",
        dp,
        "127.0.0.1",
        ct
    );
    Check(
        await db.Set<ApplicantFillUpSubmission>()
            .CountAsync(s => s.FillUpFormId == fillUpId && s.DeletedAt == null, ct) == 1
            && await db.Set<ApplicantEmergencyContact>()
                .AnyAsync(e => e.ApplicationId == app && e.IsPrimary && e.DeletedAt == null, ct),
        "Employee fill-up submission creates immutable version and conversion-ready emergency data"
    );
    await Reject(
        async () => await service.CandidateViewAsync(fillUpToken, dp, ct),
        "Submitted employee fill-up token cannot be replayed"
    );
    var submittedFillUp = await db.Set<ApplicantFillUpForm>()
        .AsNoTracking()
        .SingleAsync(f => f.Id == fillUpId, ct);
    await Reject(
        async () =>
            await service.UpdateFillUpAsync(
                new()
                {
                    FormId = fillUpId,
                    RowVersion = Version(submittedFillUp.RowVersion),
                    Action = "CORRECTION",
                },
                ct
            ),
        "Correction request requires an explanation"
    );
    await service.UpdateFillUpAsync(
        new()
        {
            FormId = fillUpId,
            RowVersion = Version(submittedFillUp.RowVersion),
            Action = "CORRECTION",
            Reason = "Confirm the availability date.",
        },
        ct
    );
    var correctionToken = await Token(app, "FILLUP");
    var correctionView = await service.CandidateViewAsync(correctionToken, dp, ct);
    Check(
        correctionView.CorrectionReason == "Confirm the availability date."
            && correctionView.Input.Skills == "Verification",
        "Correction link preserves the prior submitted values"
    );
    correctionView.Input.AvailabilityDate = today.AddDays(31);
    correctionView.Input.InformationDeclaration = true;
    correctionView.Input.DataConsent = true;
    await service.SubmitCandidateAsync(
        correctionToken,
        correctionView.Input,
        "submit",
        dp,
        "127.0.0.1",
        ct
    );
    Check(
        await db.Set<ApplicantFillUpSubmission>()
            .CountAsync(s => s.FillUpFormId == fillUpId && s.DeletedAt == null, ct) == 2,
        "Correction resubmission appends an immutable version"
    );
    submittedFillUp = await db.Set<ApplicantFillUpForm>()
        .AsNoTracking()
        .SingleAsync(f => f.Id == fillUpId, ct);
    var staleFillUpVersion = Version(submittedFillUp.RowVersion);
    await service.UpdateFillUpAsync(
        new()
        {
            FormId = fillUpId,
            RowVersion = staleFillUpVersion,
            Action = "READY",
        },
        ct
    );
    await Reject(
        async () =>
            await service.UpdateFillUpAsync(
                new()
                {
                    FormId = fillUpId,
                    RowVersion = staleFillUpVersion,
                    Action = "READY",
                },
                ct
            ),
        "Stale HR fill-up review is rejected"
    );
    Check(
        await db.Set<JobApplication>()
            .AnyAsync(
                a =>
                    a.Id == app
                    && db.ReferenceValues.Any(r =>
                        r.Id == a.StatusId && r.ValueCode == "READY_FOR_INTERVIEW"
                    ),
                ct
            ),
        "Latest reviewed fill-up version advances the same application to Ready for Interview"
    );
    var interview = await service.SaveAsync(
        "interviews",
        new()
        {
            ApplicationId = app,
            RoundNo = 1,
            Status = "SCHEDULED",
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(-1),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(-1).AddHours(1),
            InterviewerIds = [employee.Id],
            LeadInterviewerId = employee.Id,
            MeetingUrl = "https://zoom.us/j/test",
        },
        ct
    );
    Check(interview > 0, "Interview scheduling is allowed after fill-up readiness approval");
    var interviewRow = await db.Set<ApplicationInterview>()
        .AsNoTracking()
        .SingleAsync(i => i.Id == interview, ct);
    Check(
        RecruitmentMessaging.Calendar(interviewRow, false).Contains("SEQUENCE:1"),
        "Calendar invitation carries stable UID and sequence"
    );
    await service.FeedbackAsync(
        new()
        {
            Id = interview,
            RowVersion = Version(interviewRow.RowVersion),
            Score = 4,
            RecommendationId = await lifecycle.ReferenceAsync(
                "INTERVIEW_RECOMMENDATION",
                "HIRE",
                ct
            ),
            Notes = "Rollback-only feedback",
        },
        ct
    );
    interviewRow = await db.Set<ApplicationInterview>()
        .AsNoTracking()
        .SingleAsync(i => i.Id == interview, ct);
    var outcome = await db
        .ReferenceValues.Where(r =>
            r.ReferenceType.TypeCode == "INTERVIEW_OUTCOME"
            && r.IsActive
            && r.DeletedAt == null
            && (r.CompanyId == null || r.CompanyId == companyId)
        )
        .Select(r => r.Id)
        .FirstAsync(ct);
    await service.SaveAsync(
        "interviews",
        new()
        {
            Id = interview,
            RowVersion = Version(interviewRow.RowVersion),
            ApplicationId = app,
            RoundNo = 1,
            Status = "COMPLETED",
            ScheduledStart = interviewRow.ScheduledStart,
            ScheduledEnd = interviewRow.ScheduledEnd,
            InterviewerIds = [employee.Id],
            LeadInterviewerId = employee.Id,
            OutcomeId = outcome,
        },
        ct
    );
    var appRow = await db.Set<JobApplication>().AsNoTracking().SingleAsync(a => a.Id == app, ct);
    await service.DecisionAsync(
        new()
        {
            ApplicationId = app,
            RowVersion = Version(appRow.RowVersion),
            Action = "OFFER",
            Notes = "Rollback-only hiring decision",
        },
        ct
    );
    var band = await db
        .CompanyJobGrades.Where(g =>
            g.CompanyId == companyId
            && g.JobGradeId == position.JobGradeId
            && g.IsActive
            && g.DeletedAt == null
        )
        .FirstAsync(ct);
    var offerInput = new RecruitmentInput
    {
        ApplicationId = app,
        PositionId = position.Id,
        OfferDate = today,
        ProposedStartDate = today,
        ExpiryDate = today.AddDays(7),
        BasicSalary = Math.Max(1, band.MinimumSalary),
        Status = "DRAFT",
    };
    var offer = await service.SaveAsync("job-offers", offerInput, ct);
    async Task OfferStatus(string status)
    {
        var o = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offer, ct);
        offerInput.Id = offer;
        offerInput.RowVersion = Version(o.RowVersion);
        offerInput.Status = status;
        await service.SaveAsync("job-offers", offerInput, ct);
    }
    await Reject(() => OfferStatus("SENT"), "Unapproved offer cannot be sent");
    await OfferStatus("PENDING_APPROVAL");
    await Reject(() => OfferStatus("APPROVED"), "Offer author cannot self-approve");
    Actor(reviewer.Id);
    await OfferStatus("APPROVED");
    Actor(actor);
    await OfferStatus("SENT");
    var offerToken = await Token(app, "OFFER");
    var offerView = await service.CandidateViewAsync(offerToken, dp, ct);
    offerView.Input.DataConsent = true;
    await service.SubmitCandidateAsync(offerToken, offerView.Input, "accept", dp, null, ct);
    Check(
        await db.Set<JobOffer>().AnyAsync(o => o.Id == offer && o.AcceptedAt != null, ct),
        "Candidate accepts approved offer"
    );
    await Reject(
        async () => await service.CandidateViewAsync(offerToken, dp, ct),
        "Offer response cannot be replayed"
    );
    var preToken = await Token(app, "PREHIRE");
    var pre = await service.CandidateViewAsync(preToken, dp, ct);
    pre.Input.IdentityNumber = "TEST" + Guid.NewGuid().ToString("N")[..12];
    pre.Input.DateOfBirth = new DateOnly(1990, 1, 1);
    pre.Input.EpfNo = "123456";
    pre.Input.DataConsent = true;
    await service.SubmitCandidateAsync(preToken, pre.Input, "submit", dp, null, ct);
    Check(
        await db.Set<ApplicantPersonalDetail>()
            .AnyAsync(
                p =>
                    p.ApplicationId == app
                    && p.EncryptedNricOrPassport != null
                    && p.NricOrPassportBlindIndex != null,
                ct
            ),
        "Post-acceptance identity stored encrypted with blind index"
    );
    Check(
        await db.Set<ApplicantStatutoryInfo>()
            .AnyAsync(p => p.ApplicationId == app && p.EncryptedEpfNo != null, ct),
        "Post-acceptance statutory data encrypted"
    );
    var finalOffer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offer, ct);
    var targetRole = await db
        .Roles.Where(r => r.RoleCode == "EMPLOYEE" && r.DeletedAt == null && r.IsActive)
        .Select(r => r.Id)
        .SingleAsync(ct);
    var result = await service.ConvertAsync(
        new()
        {
            Id = offer,
            RowVersion = Version(finalOffer.RowVersion),
            BranchId = employee.BranchId,
            SuperiorId = employee.Id,
            EmploymentTypeId = await lifecycle.ReferenceAsync("EMPLOYMENT_TYPE", "FULL_TIME", ct),
            LoginEmail = "converted-" + Guid.NewGuid().ToString("N") + "@example.invalid",
            UserGroupId = targetRole,
            ProbationMonths = 3,
        },
        ct
    );
    Check(result.UserId.HasValue, "Conversion creates employee and login through shared workflow");
    Check(
        await db.Set<OnboardingTask>()
            .CountAsync(
                t =>
                    db.Set<OnboardingCase>()
                        .Any(o => o.Id == t.OnboardingCaseId && o.EmployeeId == result.EmployeeId),
                ct
            ) == 7,
        "Conversion creates default onboarding tasks"
    );
    Check(
        await db.Set<RecruitmentEmail>()
            .AnyAsync(m => m.ApplicationId == app && m.TemplateCode == "WELCOME", ct),
        "Conversion queues welcome email without sending inside transaction"
    );
    Check(
        await db.Set<RecruitmentStatusHistory>()
            .AnyAsync(h => h.ApplicationId == app && h.NewStatus == "HIRED", ct),
        "Conversion records lifecycle audit history"
    );
    var reset = new PasswordResetService(
        db,
        hash,
        Options.Create(new HrmsLogin.Options.AuthenticationOptions())
    );
    var login = await db
        .Users.Where(u => u.Id == result.UserId)
        .Select(u => u.Email)
        .SingleAsync(ct);
    var resetToken = await reset.CreateTokenAsync(login, null, ct);
    var resetHash = Convert.ToHexString(RecruitmentMessaging.Hash(resetToken!));
    Check(
        await db
            .PasswordResetTokens.AsNoTracking()
            .AnyAsync(t => t.UserId == result.UserId && t.TokenHash == resetHash, ct),
        "Password setup token round-trips through binary database storage"
    );
    var welcome = await db.Set<RecruitmentEmail>()
        .SingleAsync(m => m.ApplicationId == app && m.TemplateCode == "WELCOME", ct);
    var welcomeMail = JsonSerializer.Deserialize<RecruitmentMail>(
        dp.CreateProtector("Recruitment.Email.v1").Unprotect(welcome.Payload)
    )!;
    Check(
        welcomeMail.PasswordSetupEmail == login
            && welcomeMail.Body.Contains("{{PASSWORD_SETUP_TOKEN}}"),
        "Welcome token is deferred until delivery so queued mail does not expire it"
    );
    await Reject(
        async () =>
            await service.ConvertAsync(
                new() { Id = offer, RowVersion = Version(finalOffer.RowVersion) },
                ct
            ),
        "Repeated conversion rejected"
    );

    await Reject(
        async () =>
            await service.FeedbackAsync(
                new()
                {
                    Id = interview,
                    RowVersion = Version(
                        (
                            await db.Set<ApplicationInterview>()
                                .AsNoTracking()
                                .SingleAsync(x => x.Id == interview, ct)
                        ).RowVersion
                    ),
                    Score = 3,
                    Notes = "Late edit",
                },
                ct
            ),
        "HR decision locks interviewer feedback"
    );
    Actor(reviewer.Id);
    await Reject(
        async () => await service.FeedbackAsync(new() { Id = interview }, ct),
        "Unassigned user cannot submit feedback"
    );
    Actor(actor);
    var originalCompany = companyId;
    var otherCompany = await db
        .Companies.Where(c => c.IsActive && c.DeletedAt == null && c.Id != companyId)
        .Select(c => (long?)c.Id)
        .FirstOrDefaultAsync(ct);
    if (otherCompany.HasValue)
    {
        companyId = otherCompany.Value;
        Actor(actor);
        await Reject(
            async () =>
                await service.ResendOfferLinkAsync(offer, Version(finalOffer.RowVersion), ct),
            "Cross-company offer ID rejected"
        );
        await Reject(
            async () =>
                await service.UpdateFillUpAsync(
                    new()
                    {
                        FormId = fillUpId,
                        RowVersion = Version(submittedFillUp.RowVersion),
                        Action = "RESEND",
                    },
                    ct
                ),
            "Cross-company employee fill-up ID rejected"
        );
        companyId = originalCompany;
        Actor(actor);
    }
    // A DB-backed ordinary role must receive only its consolidated Recruitment
    // Management grant and must not inherit the stale System Developer claim.
    var hodRole = new Role
    {
        RoleCode = "TEST_" + Guid.NewGuid().ToString("N")[..12],
        RoleName = "Rollback recruiter",
        IsActive = true,
        CreatedAt = DateTimeOffset.UtcNow,
    };
    db.Add(hodRole);
    await db.SaveChangesAsync(ct);
    var originalUser = await db.Users.SingleAsync(u => u.Id == actor, ct);
    originalUser.EmployeeId = null;
    await db.SaveChangesAsync(ct);
    var hodUser = await db.Users.SingleAsync(u => u.Id == reviewer.Id, ct);
    hodUser.EmployeeId = employee.Id;
    var member = await db.UserRoles.SingleAsync(r => r.UserId == reviewer.Id, ct);
    member.RoleId = hodRole.Id;
    var managementModule = await db.Modules.SingleAsync(
        m => m.RouteSlug == RecruitmentModuleSlugs.Canonical && m.DeletedAt == null,
        ct
    );
    db.Add(
        new RoleModulePermission
        {
            CompanyId = companyId,
            RoleId = hodRole.Id,
            ModuleId = managementModule.Id,
            CanView = true,
        }
    );
    await db.SaveChangesAsync(ct);
    Actor(reviewer.Id);
    Check(
        !(await security.AccessAsync(RecruitmentModuleSlugs.Canonical, ct)).CanCreate,
        "View-only recruiter receives Recruitment Management page access without an action grant"
    );
    await Reject(
        async () =>
            await service.UpdateFillUpAsync(
                new()
                {
                    FormId = fillUpId,
                    RowVersion = Version(
                        (
                            await db.Set<ApplicantFillUpForm>()
                                .AsNoTracking()
                                .SingleAsync(f => f.Id == fillUpId, ct)
                        ).RowVersion
                    ),
                    Action = "RESEND",
                },
                ct
            ),
        "View-only recruiter cannot mutate employee fill-up workflow"
    );
    var accessOnlyRequest = await service.RequisitionAsync(
        new()
        {
            PositionId = position.Id,
            Headcount = 1,
            TargetDate = today.AddDays(60),
            Notes = "Page-access requisition test",
            ReasonId = request.ReasonId,
            Action = "save",
        },
        ct
    );
    Check(accessOnlyRequest > 0, "Recruitment Management page access permits a new requisition");
    await Reject(
        async () => await security.AccessAsync(RecruitmentModuleSlugs.Tools, ct),
        "Ordinary recruiter does not inherit Recruitment Tools from a stale privileged role claim"
    );
    Check(
        await db.Modules.CountAsync(
            m =>
                new[]
                {
                    "INTERNAL_JOB_VACANCIES",
                    "DEPARTMENT_VACANCIES",
                    "ASSIGNED_CANDIDATES",
                    "ASSIGNED_INTERVIEWS",
                    "HIRING_REQUESTS",
                    "MY_INTERVIEWS",
                }.Contains(m.ModuleCode)
                && m.DeletedAt == null,
            ct
        ) == 0,
        "Redundant Recruitment navigation pages remain archived"
    );
}
finally
{
    await tx.RollbackAsync(ct);
    Console.WriteLine("All recruitment test records rolled back. No emails sent.");
}
Console.WriteLine($"Recruitment checks passed: {count}");
if (args.Length > 1)
{
    await tx.DisposeAsync();
    await RecruitmentHttpChecks.RunAsync(db, config, args[1]);
}

sealed class TestEnvironment : IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "HRMS.Login";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = "";
    public string WebRootPath { get; set; } = "";
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
        new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } =
        new Microsoft.Extensions.FileProviders.NullFileProvider();
}
