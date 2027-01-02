using System.Threading.RateLimiting;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

// dotnet watch already observes appsettings and restarts the process. Disabling the
// host's duplicate physical-file watchers avoids a long macOS startup scan of this
// repository while preserving normal configuration reload behavior outside watch.
if (
    string.Equals(
        Environment.GetEnvironmentVariable("DOTNET_WATCH"),
        "1",
        StringComparison.OrdinalIgnoreCase
    )
)
    Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE", "false");

var seedSystemDeveloper = args.Contains(
    "--seed-system-developer",
    StringComparer.OrdinalIgnoreCase
);
var seedRoleDemoAccounts = args.Contains(
    "--seed-role-demo-accounts",
    StringComparer.OrdinalIgnoreCase
);

if (seedSystemDeveloper || seedRoleDemoAccounts)
{
    Console.WriteLine("Starting HRMS demo account setup...");

    var seedConfiguration = new ConfigurationManager();
    var seedEnvironment =
        Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Production";
    if (!string.Equals(seedEnvironment, "Development", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Demo account seeding requires Development.");
    seedConfiguration.SetBasePath(Directory.GetCurrentDirectory());
    seedConfiguration.AddJsonFile("appsettings.json", optional: false);
    seedConfiguration.AddJsonFile($"appsettings.{seedEnvironment}.json", optional: true);
    seedConfiguration.AddEnvironmentVariables();
    if (seedConfiguration.GetValue<bool>("CompanyAuthorization:Enabled"))
    {
        Console.Error.WriteLine(
            "Legacy demo-account seeding is disabled after the company-authorization cutover. Use the audited scoped administration pages."
        );
        return;
    }

    var seedConnectionString =
        seedConfiguration.GetConnectionString("HRMS")
        ?? throw new InvalidOperationException("Connection string 'HRMS' is not configured.");

    EnsurePersonalDockerConnection(seedConnectionString);
    var seedOptions = new DbContextOptionsBuilder<HrmsDbContext>()
        .UseSqlServer(seedConnectionString, sql => sql.EnableRetryOnFailure(3))
        .Options;
    await using var seedDb = new HrmsDbContext(seedOptions);
    if (seedSystemDeveloper)
    {
        IPasswordHasher<UserAccount> seedHasher = new PasswordHasher<UserAccount>();
        await RoleDemoAccountSeeder.SeedSystemDeveloperAsync(seedDb, seedHasher);
    }
    else
    {
        IPasswordHasher<UserAccount> seedHasher = new PasswordHasher<UserAccount>();
        await RoleDemoAccountSeeder.SeedAsync(seedDb, seedHasher);
    }

    return;
}

var builder = WebApplication.CreateBuilder(args);

// Public recruitment and reset URLs carry secrets. Avoid framework request-start URL logging.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

var connectionString =
    builder.Configuration.GetConnectionString("HRMS")
    ?? throw new InvalidOperationException("Connection string 'HRMS' is not configured.");

EnsurePersonalDockerConnection(connectionString);
if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("PayrollEncryptionTest")))
    throw new InvalidOperationException("The personal app does not use an additional payroll database.");

builder.Services.AddDbContext<HrmsDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3))
);

builder.Services.Configure<AuthenticationOptions>(
    builder.Configuration.GetSection(AuthenticationOptions.SectionName)
);
builder.Services.Configure<NavigationOptions>(
    builder.Configuration.GetSection(NavigationOptions.SectionName)
);
builder.Services.Configure<CompanyAuthorizationOptions>(
    builder.Configuration.GetSection(CompanyAuthorizationOptions.SectionName)
);
builder.Services.AddHostedService<CompanyAuthorizationReadiness>();

var dataProtection = builder
    .Services.AddDataProtection()
    .SetApplicationName("HQHRMS")
    .SetDefaultKeyLifetime(TimeSpan.FromDays(90));

var dpCertThumbprint = builder.Configuration["DataProtection:CertificateThumbprint"];
var dpCertPath = builder.Configuration["DataProtection:CertificatePath"];

dataProtection.UnprotectKeysWithAnyCertificate();

if (!string.IsNullOrWhiteSpace(dpCertThumbprint))
{
    using var store = new System.Security.Cryptography.X509Certificates.X509Store(
        System.Security.Cryptography.X509Certificates.StoreName.My,
        System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine
    );
    store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
    var certs = store.Certificates.Find(
        System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint,
        dpCertThumbprint,
        false
    );
    if (certs.Count > 0)
    {
        if (!certs[0].HasPrivateKey)
            throw new InvalidOperationException(
                "The Data Protection certificate must include an accessible private key."
            );
        dataProtection.ProtectKeysWithCertificate(certs[0]);
        dataProtection.UnprotectKeysWithAnyCertificate(certs[0]);
    }
    else
    {
        throw new InvalidOperationException(
            $"Data protection certificate with thumbprint '{dpCertThumbprint}' was not found in the LocalMachine store."
        );
    }
}
else if (!string.IsNullOrWhiteSpace(dpCertPath))
{
    if (!File.Exists(dpCertPath))
    {
        throw new FileNotFoundException(
            $"Data protection certificate file not found at '{dpCertPath}'.",
            dpCertPath
        );
    }
    var certPass = builder.Configuration["DataProtection:CertificatePassword"];
    var cert = new System.Security.Cryptography.X509Certificates.X509Certificate2(
        dpCertPath,
        certPass
    );
    if (!cert.HasPrivateKey)
        throw new InvalidOperationException(
            "The Data Protection certificate must include an accessible private key."
        );
    dataProtection.ProtectKeysWithCertificate(cert);
    dataProtection.UnprotectKeysWithAnyCertificate(cert);
}
else if (OperatingSystem.IsWindows())
{
    dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
}
else if (!builder.Environment.IsDevelopment())
{
    throw new InvalidOperationException(
        "Data protection keys are stored in SQL without an at-rest key protector. Configure DataProtection:CertificateThumbprint or DataProtection:CertificatePath for non-Development deployments."
    );
}

dataProtection.AddKeyManagementOptions(options =>
{
    options.XmlRepository = new SqlDataProtectionKeyRepository(
        connectionString,
        builder.Environment.IsEnvironment("EncryptionTest")
            ? null
            : Path.Combine(builder.Environment.ContentRootPath, ".data-protection"),
        options.XmlEncryptor
    );
});

var stagePayslips = args.Contains("--stage-payslip-encryption", StringComparer.OrdinalIgnoreCase);
var protectPayslips = builder.Configuration.GetValue<bool>("PayrollEncryption:ProtectPayslips");
if (stagePayslips || protectPayslips)
{
    var testConnection =
        builder.Configuration.GetConnectionString("PayrollEncryptionTest")
        ?? throw new InvalidOperationException("Configure the payslip encryption test database.");
    var test = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(testConnection);
    var current = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
    if (
        !builder.Environment.IsEnvironment("EncryptionTest")
        || !test.InitialCatalog.StartsWith(
            "HRMS_EncryptionTest_",
            StringComparison.OrdinalIgnoreCase
        )
        || !string.Equals(
            test.InitialCatalog,
            current.InitialCatalog,
            StringComparison.OrdinalIgnoreCase
        )
        || !string.Equals(test.DataSource, current.DataSource, StringComparison.OrdinalIgnoreCase)
    )
        throw new InvalidOperationException(
            "Use the EncryptionTest environment and point both connections at the same HRMS_EncryptionTest_ database."
        );
    if (string.IsNullOrWhiteSpace(dpCertThumbprint) && string.IsNullOrWhiteSpace(dpCertPath))
        throw new InvalidOperationException(
            "Configure the test Data Protection certificate before staging payslip encryption."
        );
    if (protectPayslips)
        builder.Services.AddSingleton<PayslipAmountEncryption>();
}

builder
    .Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Login";
        options.AccessDeniedPath = "/Dashboard/access-denied";
        options.Cookie.Name = "HRMS.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
        // A password reset or change ends the account's other sessions (see SessionStamp).
        options.Events.OnValidatePrincipal = SessionStamp.ValidateAsync;
    });

// Behind a reverse proxy the client IP comes from X-Forwarded-For. Only proxies listed in
// ForwardedHeaders:KnownProxies (array of IP addresses) are trusted; with none configured
// only a loopback proxy is, so a client can never pick its own IP (and dodge the per-IP
// password-reset limit) by sending the header itself.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (
        var proxy in builder
            .Configuration.GetSection("ForwardedHeaders:KnownProxies")
            .Get<string[]>()
            ?? []
    )
    {
        if (System.Net.IPAddress.TryParse(proxy, out var address))
            options.KnownProxies.Add(address);
    }
});

builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build()
);
builder.Services.AddSignalR();
builder.Services.Configure<NotificationOptions>(options =>
{
    builder.Configuration.GetSection("Notifications").Bind(options);
    if (string.IsNullOrWhiteSpace(options.PublicBaseUrl))
        options.PublicBaseUrl = builder.Configuration["Recruitment:PublicBaseUrl"] ?? "";
});
builder.Services.AddScoped<NotificationAccess>();
builder.Services.AddScoped<NotificationRouter>();
builder.Services.AddScoped<NotificationInbox>();
builder.Services.AddScoped<NotificationProcessor>();
builder.Services.AddHostedService<NotificationWorker>();
builder.Services.AddHostedService<AppraisalTaskReminderWorker>();
builder.Services.AddHostedService<NotificationEmailWorker>();
builder.Services.AddRateLimiter(options =>
{
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        if (
            !context.Request.Path.StartsWithSegments(
                "/Recruitment",
                StringComparison.OrdinalIgnoreCase
            )
        )
            return RateLimitPartition.GetNoLimiter("other");
        // Apply is public regardless of any extra query parameters supplied by the client.
        var token = context.Request.Path.Equals(
            "/Recruitment/Apply",
            StringComparison.OrdinalIgnoreCase
        )
            ? string.Empty
            : context.Request.Query["token"].ToString();
        return RateLimitPartition.GetFixedWindowLimiter(
            string.IsNullOrWhiteSpace(token)
                ? "recruitment-ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown")
                : "recruitment-token:" + Convert.ToHexString(RecruitmentMessaging.Hash(token)),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }
        );
    });
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("sitemap", limiter =>
    {
        limiter.PermitLimit = 60;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
    });
    options.AddPolicy(
        "login",
        context =>
            HttpMethods.IsPost(context.Request.Method)
                ? RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 30,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }
                )
                : RateLimitPartition.GetNoLimiter("login-read")
    );
    options.AddPolicy(
        "recruitment-public",
        context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }
            )
    );
    options.AddPolicy(
        "careers-browse",
        context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 120,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }
            )
    );
    // Forgot Password / Reset Password: submissions per client IP and page. Page views are not
    // limited. The per-email limit lives in PasswordResetThrottle.
    options.AddPolicy(
        "password-reset",
        context =>
            HttpMethods.IsPost(context.Request.Method)
                ? RateLimitPartition.GetFixedWindowLimiter(
                    "password-reset:"
                        + context.Request.Path.Value?.ToLowerInvariant()
                        + ":"
                        + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10,
                        Window = TimeSpan.FromMinutes(15),
                        QueueLimit = 0,
                    }
                )
                : RateLimitPartition.GetNoLimiter("password-reset-read")
    );
});
builder.Services.AddOutputCache(options =>
{
    options.AddPolicy(
        "careers-cache",
        policy =>
            policy
                .Expire(TimeSpan.FromSeconds(120))
                .Tag("careers-cache")
                .SetVaryByQuery(
                    "company",
                    "department",
                    "location",
                    "employmentType",
                    "search",
                    "page"
                )
    );
});

// Interface language (English / 中文 / Bahasa Melayu): English text is the translation key,
// translations live in Resources/i18n/{culture}/**/*.json. See docs/localization.md.
var translationCatalog = new HrmsLogin.Services.Localization.TranslationCatalog(
    Path.Combine(builder.Environment.ContentRootPath, "Resources", "i18n")
);
HrmsLogin.Services.Localization.Loc.Initialize(translationCatalog);
HrmsLogin.Services.PdfFonts.Register(builder.Environment.ContentRootPath); // Chinese-capable PDF font (Resources/fonts)
builder.Services.AddSingleton(translationCatalog);
builder.Services.AddSingleton<
    Microsoft.Extensions.Localization.IStringLocalizerFactory,
    HrmsLogin.Services.Localization.JsonStringLocalizerFactory
>();
builder.Services.AddTransient(
    typeof(Microsoft.Extensions.Localization.IStringLocalizer<>),
    typeof(Microsoft.Extensions.Localization.StringLocalizer<>)
);
builder.Services.AddTransient<Microsoft.Extensions.Localization.IStringLocalizer>(services =>
    services
        .GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>()
        .Create(typeof(HrmsLogin.SharedResource))
);
builder.Services.AddScoped<HrmsLogin.Services.Localization.UserLanguagePreferenceService>();
builder.Services.AddHttpClient("EpfExtractor", c => c.Timeout = TimeSpan.FromMinutes(5));
builder
    .Services.AddRazorPages(options =>
    {
        options.Conventions.AllowAnonymousToPage("/Language");
        options.Conventions.AddPageRoute("/Dashboard/Notifications", "/Dashboard/notifications");
        options.Conventions.AddPageRoute(
            "/Dashboard/MyInterviews",
            "/Dashboard/{roleDashboard}/my-interviews"
        );
        options.Conventions.AllowAnonymousToPage("/Login");
        options.Conventions.AllowAnonymousToPage("/Error");
        options.Conventions.AllowAnonymousToPage("/ForgotPassword");
        options.Conventions.AllowAnonymousToPage("/ResetPassword");
        options.Conventions.AllowAnonymousToPage("/Recruitment/Apply");
        options.Conventions.AllowAnonymousToPage("/Recruitment/VerifyApplication");
        options.Conventions.AllowAnonymousToPage("/Recruitment/ApplicationStatus");
        options.Conventions.AllowAnonymousToPage("/Recruitment/Candidate");
        options.Conventions.AllowAnonymousToPage("/Recruitment/InterviewSchedule");
        options.Conventions.AllowAnonymousToFolder("/Careers");
        options.Conventions.AuthorizeFolder("/Dashboard");
    })
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) =>
            factory.Create(typeof(HrmsLogin.SharedResource))
    )
    .AddMvcOptions(options =>
        HrmsLogin.Services.Localization.ModelBindingMessages.Apply(
            options.ModelBindingMessageProvider
        )
    );

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<LeaveYearService>();
builder.Services.AddScoped<ContributionScheduleService>();
builder.Services.AddScoped<LeaveCarryElectionService>();
builder.Services.AddScoped<ILeaveBalanceService, LeaveBalanceService>();
builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddScoped<IAuthenticationService, AuthenticationService>();
builder.Services.AddScoped<ICompanyContextService, CompanyContextService>();
builder.Services.AddScoped<CompanyBrowseAccess>();
builder.Services.AddScoped<CompanyBrowseService>();
builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();
builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddScoped<ICompanyEmailSettingsService, CompanyEmailSettingsService>();
builder.Services.AddScoped<IHrmsEmailSender, SmtpHrmsEmailSender>();
builder.Services.AddScoped<CommunicationsService>();
builder.Services.AddScoped<DashboardCarouselService>();
builder.Services.AddHostedService<CommunicationsEmailWorker>();
builder.Services.AddScoped<PasswordLinkService>();
builder.Services.AddScoped<EmailTemplateRenderer>();
builder.Services.AddScoped<EmailTemplateAdminService>();
builder.Services.AddScoped<ProfileImageService>();
builder.Services.AddScoped<ProfileDisplayNameService>();
builder.Services.AddSingleton<PasswordResetThrottle>();
builder.Services.AddScoped<ISystemThemeService, SystemThemeService>();
builder.Services.AddScoped<AppearanceService>();
builder.Services.AddScoped<ICompanySchemaService, CompanySchemaService>();
builder.Services.AddScoped<IBranchSiteSchemaService, BranchSiteSchemaService>();
builder.Services.AddScoped<IDepartmentSchemaService, DepartmentSchemaService>();
builder.Services.AddScoped<IPositionSchemaService, PositionSchemaService>();
builder.Services.AddScoped<IJobGradeSchemaService, JobGradeSchemaService>();
builder.Services.AddScoped<IReferenceDataSchemaService, ReferenceDataSchemaService>();
builder.Services.AddScoped<ISystemParameterService, SystemParameterService>();
builder.Services.AddScoped<IHrmsAuditWriter, HrmsAuditWriter>();
builder.Services.AddScoped<AuditTrailReadService>();
builder.Services.AddScoped<EmployeeLifecycleService>();
builder.Services.AddHostedService<ScheduledEmployeeAssignmentWorker>();
builder.Services.AddScoped<HrSetupWriteService>();
builder.Services.AddScoped<RecruitmentService>();
builder.Services.AddScoped<IRecruitmentFormConfigService, RecruitmentFormConfigService>();
builder.Services.AddScoped<RecruitmentArchiveService>();
builder.Services.AddScoped<RecruitmentSecurity>();
builder.Services.AddScoped<RecruitmentPipelineService>();
builder.Services.AddScoped<RecruitmentSettings>();
builder.Services.AddScoped<CareerPortalService>();
builder.Services.AddSingleton<RecruitmentOutboxSignal>();
builder.Services.AddScoped<RecruitmentMessaging>();
builder.Services.AddScoped<IRecruitmentFileScanner, CommandRecruitmentFileScanner>();
builder.Services.AddScoped<IRecruitmentFileStorage, LocalRecruitmentFileStorage>();
builder.Services.AddScoped<IJobBoardPublisher, ManualJobBoardPublisher>();
builder.Services.AddScoped<IMeetingProvider, ManualMeetingProvider>();
builder.Services.AddScoped<IMailboxProvisioner, ManualMailboxProvisioner>();
if (builder.Configuration.GetValue("Recruitment:BackgroundProcessingEnabled", true))
{
    builder.Services.AddHostedService<RecruitmentOutboxWorker>();
    builder.Services.AddHostedService<RecruitmentReminderWorker>();
}
builder.Services.AddScoped<AppraisalAuthorization>();
builder.Services.AddScoped<AppraisalService>();
builder.Services.AddScoped<AppraisalTaskService>();
builder.Services.AddScoped<TaskAttachmentService>();
builder.Services.AddScoped<TaskAttachmentLinks>();
builder.Services.AddScoped<FeedbackService>();
builder.Services.AddScoped<IAssignedWorkService, AssignedWorkService>();
builder.Services.AddScoped<CompensationReviewService>();
builder.Services.AddScoped<AssetService>();
builder.Services.AddScoped<AssetExitClearanceService>();
builder.Services.AddScoped<EmployeeCreationService>();
builder.Services.AddScoped<EmployeeImportService>();
builder.Services.AddHostedService<EmployeeImportRetentionWorker>();
builder.Services.AddScoped<AddEmployeeAccessService>();
builder.Services.AddScoped<FormSubmissionTokenService>();
builder.Services.AddScoped<CourseCertificateService>();
builder.Services.AddScoped<ISkillEarningService, SkillEarningService>();
builder.Services.AddScoped<ICourseAccessService, CourseAccessService>();
builder.Services.AddScoped<ICourseContentService, CourseContentService>();
builder.Services.AddScoped<ILearningFileStore, LearningFileStore>();
builder.Services.AddScoped<ICourseVersionService, CourseVersionService>();
builder.Services.AddScoped<ISharedCourseLibraryService, SharedCourseLibraryService>();
builder.Services.AddScoped<ICourseAutoEnrollReconcileService, CourseAutoEnrollReconcileService>();
builder.Services.AddHostedService<CourseAutoEnrollReconciliationWorker>();
builder.Services.AddSingleton<IdentityBlindIndexKeyProvider>();
builder.Services.AddScoped<PersonalDataProtector>();
builder.Services.AddScoped<DevelopmentProtectedDataRepair>();
builder.Services.AddHostedService<DevelopmentProtectedDataInitializer>();
builder.Services.AddHostedService<DataProtectionKeyRotationInitializer>();
builder.Services.AddScoped<IModuleAuditWriter, ModuleAuditWriter>();
builder.Services.AddScoped<IModuleSetupService, ModuleSetupService>();
builder.Services.AddScoped<IAdminLockoutGuard, AdminLockoutGuard>();
builder.Services.AddScoped<IUserGroupSetupService, UserGroupSetupService>();
builder.Services.AddScoped<IAccessRightSetupService, AccessRightSetupService>();
builder.Services.AddScoped<IUserAccessGroupService, UserAccessGroupService>();
builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>();
builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>();
builder.Services.AddMemoryCache();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = false;
});
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});
builder.Services.AddSingleton<INavigationCacheSignal, NavigationCacheSignal>();
builder.Services.AddSingleton<ISettingsCacheSignal, SettingsCacheSignal>();
builder.Services.AddScoped<INavigationPermissionService, NavigationPermissionService>();
builder.Services.AddScoped<SystemAccountGuard>();
builder.Services.AddScoped<UserGroupGrantService>();
builder.Services.AddScoped<PlatformMembershipService>();
builder.Services.AddScoped<CompanyAccessInitialization>();
builder.Services.AddScoped<PasswordChangeService>();
builder.Services.AddScoped<AccountAdministrationService>();
builder.Services.AddScoped<ExistingEmployeeLoginService>();

builder.Services.AddScoped<AccFileStore>();
builder.Services.AddScoped<AccContactImportService>();
builder.Services.AddScoped<IAccEmailService, SmtpAccEmailService>();
builder.Services.AddScoped<AccStockService>();

builder.Services.AddScoped<PayrollCalculationService>();
builder.Services.AddScoped<WorkingCalendarService>();
builder.Services.AddScoped<PayrollReviewService>();
builder.Services.AddScoped<PayrollCarryOverService>();
builder.Services.AddScoped<WorkingShiftService>();
builder.Services.AddScoped<ShiftAssignmentService>();
builder.Services.AddScoped<EpfScheduleService>();
builder.Services.AddScoped<EaStatementService>();

builder.Services.AddScoped<IApprovalOutcomeHandler, ClaimApprovalOutcomeHandler>();
builder.Services.AddScoped<IApprovalOutcomeHandler, LeaveApprovalOutcomeHandler>();
builder.Services.AddScoped<IApprovalOutcomeHandler, LeaveCancellationOutcomeHandler>();
builder.Services.AddScoped<IApprovalOutcomeHandler, OvertimeApprovalOutcomeHandler>();
builder.Services.AddScoped<IApprovalOutcomeHandler, BonusApprovalOutcomeHandler>();
builder.Services.AddScoped<ApprovalFlowService>();
builder.Services.AddScoped<ApprovalNotifier>();

var app = builder.Build();

if (stagePayslips)
{
    await using var host = app;
    var keys = app
        .Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<KeyManagementOptions>>()
        .Value;
    var repository = (SqlDataProtectionKeyRepository)keys.XmlRepository!;
    repository.ProtectExistingKeys();
    var encryption = new PayslipAmountEncryption(
        app.Services.GetRequiredService<IDataProtectionProvider>()
    );
    await PayslipEncryptionStaging.RunAsync(connectionString, encryption);
    return;
}

if (args.Contains("--rehearse-payroll-encryption", StringComparer.OrdinalIgnoreCase))
{
    var testConnection =
        builder.Configuration.GetConnectionString("PayrollEncryptionTest")
        ?? throw new InvalidOperationException(
            "Configure ConnectionStrings:PayrollEncryptionTest for a disposable test database."
        );
    var testDatabase = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(testConnection);
    var appDatabase = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
    if (
        string.IsNullOrWhiteSpace(testDatabase.InitialCatalog)
        || string.Equals(
            testDatabase.InitialCatalog,
            appDatabase.InitialCatalog,
            StringComparison.OrdinalIgnoreCase
        )
    )
        throw new InvalidOperationException(
            "Select a separate test database for the payroll rehearsal."
        );
    await PayrollEncryptionRehearsal.RunAsync(
        testConnection,
        new EphemeralDataProtectionProvider()
    );
    await app.DisposeAsync();
    return;
}

if (args.Contains("--protect-data-protection-keys", StringComparer.OrdinalIgnoreCase))
{
    var options = app
        .Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<KeyManagementOptions>>()
        .Value;
    var repository = (SqlDataProtectionKeyRepository)options.XmlRepository!;
    var count = repository.ProtectExistingKeys();
    Console.WriteLine($"Protected {count} existing Data Protection key records.");
    await app.DisposeAsync();
    return;
}

// First in the pipeline, so HTTPS redirection, rate limiting and logging all see the real
// client IP and scheme instead of the reverse proxy's.
app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
    app.UseHttpsRedirection();
}

// The password links carry a secret token in the URL: never leak it to another site
// through the Referer header.
app.Use(
    async (context, next) =>
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        context.Response.Headers["Content-Security-Policy"] = "base-uri 'self'; frame-ancestors 'self'";
        context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        if (
            context.Request.Path.StartsWithSegments(
                "/Recruitment",
                StringComparison.OrdinalIgnoreCase
            )
            || context.Request.Path.StartsWithSegments(
                "/ForgotPassword",
                StringComparison.OrdinalIgnoreCase
            )
            || context.Request.Path.StartsWithSegments(
                "/ResetPassword",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
        }
        await next();
    }
);
// Private uploads under /uploads must not be served anonymously as static files.
// Only legacy company logos under /uploads/company-logos remain static; /uploads/learning is handled by an authorized Razor Page.
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/uploads", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWithSegments("/uploads/company-logos", StringComparison.OrdinalIgnoreCase)
        && !path.StartsWithSegments("/uploads/learning", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});
app.UseResponseCompression();
app.UseWhen(context => !context.Request.Path.StartsWithSegments("/uploads/learning", StringComparison.OrdinalIgnoreCase),
    assets => assets.UseStaticFiles(new StaticFileOptions
    {
        OnPrepareResponse = ctx =>
        {
            if (ctx.Context.Request.Query.ContainsKey("v"))
                ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
    }));
app.UseMiddleware<HrmsLogin.Services.Localization.TranslationScriptMiddleware>();
app.UseMiddleware<HrmsLogin.Services.Localization.RequestLanguageMiddleware>();
app.UseRouting();
app.UseOutputCache();
app.UseRateLimiter();
app.UseAuthentication();

// Before the company guard, so neither company selection nor any dashboard URL or
// page handler can be reached while the account must change its password.
app.UseMiddleware<MustChangePasswordMiddleware>();
app.UseMiddleware<CompanyContextGuardMiddleware>();
app.UseMiddleware<DatabaseNavigationAccessMiddleware>();
app.UseAuthorization();
app.MapRazorPages();
app.MapGet("/uploads/learning/{folder}/{name}", LearningAssetDelivery.DownloadAsync).RequireAuthorization();
app.MapGet(
        "/careers/{companySlug}/logo.png",
        async (string companySlug, HttpContext context, CareerPortalService portal, CancellationToken ct) =>
        {
            var bytes = await portal.GetPublicCompanyLogoBytesAsync(companySlug, ct);
            if (bytes == null) return Results.NotFound();
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            context.Response.Headers["Cache-Control"] = "public, max-age=300";
            return Results.File(bytes, "image/png");
        }
    )
    .AllowAnonymous()
    .RequireRateLimiting("careers-browse")
    .CacheOutput(policy => policy.Expire(TimeSpan.FromMinutes(5)).Tag("careers-cache").SetVaryByQuery("v"));
app.MapGet("/", () => Results.Redirect("/Login")).AllowAnonymous();

var configuredPublicUrl = builder.Configuration["Recruitment:PublicBaseUrl"];
var publicSiteRoot =
    Uri.TryCreate(configuredPublicUrl, UriKind.Absolute, out var publicUri)
    && publicUri.UserInfo.Length == 0
    && publicUri.Query.Length == 0
    && publicUri.Fragment.Length == 0
    && (
        publicUri.Scheme == "https"
        || app.Environment.IsDevelopment() && publicUri.IsLoopback && publicUri.Scheme == "http"
    )
        ? publicUri.AbsoluteUri.TrimEnd('/')
        : null;

string? PublicSiteRoot(HttpContext context) =>
    publicSiteRoot
    ?? (
        app.Environment.IsDevelopment()
            ? $"{context.Request.Scheme}://{context.Request.Host}"
            : null
    );

app.MapGet(
        "/robots.txt",
        (HttpContext context) =>
        {
            var content =
                "User-agent: *\nAllow: /careers\nDisallow: /Recruitment/\nDisallow: /Dashboard/\nDisallow: /Login\n";
            if (PublicSiteRoot(context) is { } root)
                content += $"Sitemap: {root}/sitemap.xml\n";
            return Results.Text(content, "text/plain");
        }
    )
    .AllowAnonymous();
app.MapGet(
        "/sitemap.xml",
        async (HttpContext context, CareerPortalService portal, CancellationToken ct) =>
        {
            if (PublicSiteRoot(context) is not { } root)
                return Results.NotFound();
            var host = System.Security.SecurityElement.Escape(root);
            var jobs = await portal.GetAllPublicJobUrlsAsync(ct);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">");
            sb.AppendLine(
                $"  <url><loc>{host}/careers</loc><changefreq>daily</changefreq><priority>1.0</priority></url>"
            );
            foreach (var j in jobs)
            {
                sb.AppendLine(
                    $"  <url><loc>{host}/careers/{Uri.EscapeDataString(j.CompanySlug)}/{Uri.EscapeDataString(j.JobSlug)}</loc><lastmod>{j.LastModified:yyyy-MM-dd}</lastmod><changefreq>weekly</changefreq><priority>0.8</priority></url>"
                );
            }
            sb.AppendLine("</urlset>");
            return Results.Text(sb.ToString(), "application/xml");
        }
    )
    .AllowAnonymous()
    .RequireRateLimiting("sitemap")
    .CacheOutput(policy => policy.Expire(TimeSpan.FromMinutes(2)).Tag("careers-cache"));
app.MapHub<NotificationHub>(
    "/notifications/hub",
    options => options.CloseOnAuthenticationExpiration = true
);

app.Run();


static void EnsurePersonalDockerConnection(string value)
{
    var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(value);
    if (!string.Equals(connection.DataSource, "127.0.0.1,14345", StringComparison.Ordinal)
        || !string.Equals(connection.InitialCatalog, "HRMS", StringComparison.Ordinal)
        || connection.UserInstance || !string.IsNullOrEmpty(connection.FailoverPartner)
        || !string.IsNullOrEmpty(connection.AttachDBFilename))
        throw new InvalidOperationException("The personal app requires the local Docker HRMS database at 127.0.0.1:14345.");
}
