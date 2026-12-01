using System.IO.Compression;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed class OfferLetterPdfWorkflowTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long _seed = 7700000;
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();

    private sealed class TestWebHostEnvironment(string root) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = root;
        public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot");
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedHttpContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class AllowNavigation(bool canCreate = true, bool canEdit = true, bool canApprove = true, bool canDelete = true, bool canSensitive = true) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default)
            => Task.FromResult<ModuleAccess?>(new(1, "RECRUITMENT", "Recruitment", slug ?? "recruitment-management", "Recruitment",
                canCreate, canEdit, canDelete, canApprove, false, canSensitive, "COMPANY"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed record Scenario(
        long CompanyId,
        long OtherCompanyId,
        long HrUserId,
        long ApproverUserId,
        long PositionId,
        long VacancyId,
        long ApplicationId,
        long PermanentTypeId,
        Dictionary<string, long> Refs);

    private static FormFile MakeFormFile(string fileName, string contentType, byte[] content)
    {
        var ms = new MemoryStream(content);
        return new FormFile(ms, 0, content.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }

    private static byte[] MakeValidPdfBytes(string marker) =>
        Encoding.UTF8.GetBytes($"%PDF-1.4\n% {marker}\n1 0 obj <<>> endobj\n%%EOF\n");

    private static byte[] MakeMinimalDocxBytes()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var ct = zip.CreateEntry("[Content_Types].xml");
            using (var w = new StreamWriter(ct.Open(), Encoding.UTF8))
                w.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"></Types>");
            var doc = zip.CreateEntry("word/document.xml");
            using (var w = new StreamWriter(doc.Open(), Encoding.UTF8))
                w.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Master Offer</w:t></w:r></w:p></w:body></w:document>");
        }
        return ms.ToArray();
    }

    private LocalRecruitmentFileStorage CreateStorage(string tempDir, HrmsDbContext db)
    {
        var env = new TestWebHostEnvironment(tempDir);
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Recruitment:Files:Path"] = Path.Combine(tempDir, "stored-files")
            })
            .Build();
        var scanner = new CommandRecruitmentFileScanner(cfg, env);
        var opts = new DbContextOptionsBuilder<HrmsDbContext>()
            .UseSqlServer(db.Database.GetConnectionString(), sql => sql.EnableRetryOnFailure(3))
            .Options;
        return new LocalRecruitmentFileStorage(env, cfg, scanner, opts);
    }

    private RecruitmentService CreateService(
        HrmsDbContext db,
        long companyId,
        long? actorUserId,
        RecordingEmailSender? emailSender = null,
        IRecruitmentFileStorage? fileStorage = null)
    {
        var http = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = actorUserId.HasValue
                    ? new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, actorUserId.Value.ToString()),
                        new Claim(ClaimTypes.Role, "HR_MANAGER"),
                        new Claim(CompanyClaims.CompanyId, companyId.ToString())
                    ], "test"))
                    : new ClaimsPrincipal(new ClaimsIdentity())
            }
        };
        var companyCtx = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var parameters = new SystemParameterService(db, companyCtx);
        var clock = new CompanyTimeService(db, companyCtx);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, parameters);
        var nav = new AllowNavigation();
        var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Recruitment:PublicBaseUrl"] = "https://hrms.example.com"
            })
            .Build();
        var settings = new RecruitmentSettings(db, cfg);
        var messaging = emailSender != null
            ? new RecruitmentMessaging(db, _protection, settings, emailSender: emailSender, fileStorage: fileStorage)
            : null;
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new TestWebHostEnvironment(Path.GetTempPath()));
        var userGroups = new UserGroupGrantService(db, nav, http);
        var creation = new EmployeeCreationService(db, lifecycle, audit, protector, parameters, SqlServerFixture.Hasher, userGroups, null);
        return new RecruitmentService(db, lifecycle, audit, protector, creation, security, messaging, settings, clock);
    }

    private async Task<Scenario> SeedAsync(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref _seed, 100);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.DateTime);

        var companyId = id;
        var otherCompanyId = id + 1;
        db.Companies.Add(new Company { Id = companyId, CompanyCode = "P1" + id, CompanyName = "Oriq Tech Sdn Bhd", IsActive = true, Timezone = "Asia/Kuala_Lumpur" });
        db.Companies.Add(new Company { Id = otherCompanyId, CompanyCode = "P2" + id, CompanyName = "Other Co Sdn Bhd", IsActive = true, Timezone = "Asia/Kuala_Lumpur" });
        db.Departments.Add(new Department { Id = companyId, CompanyId = companyId, DepartmentCode = "ENG" + id, DepartmentName = "Engineering", IsActive = true });
        db.JobGrades.Add(new JobGrade { Id = companyId, GradeCode = "G" + id, GradeName = "Executive", GradeLevel = 4, IsActive = true });
        db.CompanyJobGrades.Add(new CompanyJobGrade { Id = companyId, CompanyId = companyId, JobGradeId = companyId, MinimumSalary = 3000m, MaximumSalary = 9000m, IsActive = true });
        db.Positions.Add(new Position { Id = companyId, CompanyId = companyId, DepartmentId = companyId, JobGradeId = companyId, PositionCode = "SWE" + id, PositionTitle = "Backend Engineer", IsActive = true });

        var hrUserId = id + 10;
        var approverUserId = id + 11;
        foreach (var (uid, name) in new[] { (hrUserId, "HR Preparer"), (approverUserId, "Approver Director") })
        {
            db.Employees.Add(new Employee { Id = uid, CompanyId = companyId, DepartmentId = companyId, PositionId = companyId, JobGradeId = companyId, FullName = name, EmployeeNo = "EMP" + uid, IsActive = true });
            db.Users.Add(new UserAccount { Id = uid, EmployeeId = uid, Email = $"user{uid}@invalid.test", PasswordHash = "unused", IsActive = true, CreatedAt = now });
            db.UserCompanyAccesses.Add(new UserCompanyAccess { UserId = uid, CompanyId = companyId, IsDefault = true, ValidFrom = today.AddYears(-1) });
        }

        var refs = new Dictionary<string, long>();
        foreach (var (type, codes) in new Dictionary<string, string[]>
        {
            ["APPLICATION_STATUS"] = ["INTERVIEW", "OFFER", "REJECTED", "WITHDRAWN", "HIRED"],
            ["VACANCY_STATUS"] = ["OPEN", "CLOSED"],
            ["OFFER_STATUS"] = ["DRAFT", "PENDING_APPROVAL", "RETURNED_FOR_REVISION", "REJECTED", "APPROVED", "SENT", "ACCEPTED", "DECLINED", "EXPIRED"],
            ["EMPLOYMENT_TYPE"] = ["PERMANENT", "CONTRACT"]
        })
        {
            var rt = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == type);
            if (rt == null)
            {
                rt = new ReferenceType { TypeCode = type, Name = type, IsActive = true, CreatedAt = now };
                db.ReferenceTypes.Add(rt);
                await db.SaveChangesAsync();
            }
            foreach (var code in codes)
            {
                var rv = await db.ReferenceValues.SingleOrDefaultAsync(v => v.ReferenceTypeId == rt.Id && v.ValueCode == code && v.CompanyId == null);
                if (rv == null)
                {
                    rv = new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = code, ValueName = code, IsActive = true, CreatedAt = now };
                    db.ReferenceValues.Add(rv);
                    await db.SaveChangesAsync();
                }
                refs[$"{type}:{code}"] = rv.Id;
            }
        }

        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_offer_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_offer_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_offer_numbers)');
            """);

        var vacancyId = id + 20;
        db.Add(new JobVacancy
        {
            Id = vacancyId,
            CompanyId = companyId,
            PositionId = companyId,
            VacancyCode = "VAC" + id,
            Title = "Backend Engineer",
            Openings = 2,
            OpeningDate = today.AddDays(-7),
            IsActive = true,
            StatusId = refs["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = refs["EMPLOYMENT_TYPE:PERMANENT"],
            RecruiterUserId = hrUserId,
            CreatedAt = now
        });

        var applicationId = id + 30;
        db.Add(new JobApplication
        {
            Id = applicationId,
            AppliedCompanyId = companyId,
            AppliedPositionId = companyId,
            VacancyId = vacancyId,
            ApplicationNo = "APP-" + id,
            StatusId = refs["APPLICATION_STATUS:OFFER"],
            ExpectedSalary = 5000m,
            ApplicationDate = now,
            CreatedAt = now
        });
        db.Add(new ApplicantPersonalDetail
        {
            ApplicationId = applicationId,
            FullName = "Aina Zulkifli",
            PersonalEmail = $"aina.{id}@invalid.test",
            MobileNo = "0129998888",
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        var hrSvc = CreateService(db, companyId, hrUserId);
        await hrSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            WorkflowName = "1-Step Director Approval",
            IsActive = true,
            Steps =
            [
                new OfferWorkflowStepInput
                {
                    StepOrder = 1,
                    StepName = "Director Approval",
                    ApproverSelectionMethod = "SPECIFIC_USER",
                    ApproverUserId = approverUserId,
                    IsRequired = true
                }
            ]
        }, default);

        return new(companyId, otherCompanyId, hrUserId, approverUserId, companyId, vacancyId, applicationId, refs["EMPLOYMENT_TYPE:PERMANENT"], refs);
    }

    private static string Version(byte[] rv) => Convert.ToBase64String(rv);

    [Fact]
    public async Task Formal_Offer_Pdf_Locking_Email_Attachment_Signed_Accept_And_PostAcceptance_Hr_Actions_Work_EndToEnd()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hrms_offer_pdf_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var db = fixture.NewContext();
            var s = await SeedAsync(db);
            var storage = CreateStorage(tempDir, db);
            var sender = new RecordingEmailSender();
            var hrSvc = CreateService(db, s.CompanyId, s.HrUserId, sender, storage);
            var approverSvc = CreateService(db, s.CompanyId, s.ApproverUserId, sender, storage);
            var publicSvc = CreateService(db, s.CompanyId, null, sender, storage);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);

            // 1. Storage enforces PDF-only on offer PDFs
            await Assert.ThrowsAsync<EmployeeRuleException>(() =>
                storage.StoreOfferPdfAsync(MakeFormFile("not-a-pdf.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", MakeMinimalDocxBytes()), default));
            await Assert.ThrowsAsync<EmployeeRuleException>(() =>
                storage.StoreOfferPdfAsync(MakeFormFile("fake.pdf", "application/pdf", Encoding.UTF8.GetBytes("NOT_A_PDF_HEADER")), default));

            var formalPdfBytes1 = MakeValidPdfBytes("Formal Offer v1");
            var storedFormal1 = await storage.StoreOfferPdfAsync(MakeFormFile("Formal_Offer_v1.pdf", "application/pdf", formalPdfBytes1), default);

            // 2. Submitting an offer without a Formal Offer PDF fails
            var submitMissingPdf = new RecruitmentInput
            {
                ApplicationId = s.ApplicationId,
                PositionId = s.PositionId,
                EmploymentTypeId = s.PermanentTypeId,
                BasicSalary = 5200m,
                SalaryFrequency = "MONTHLY",
                OfferDate = today,
                ProposedStartDate = today.AddDays(14),
                ProbationMonths = 3,
                ExpiryDate = today.AddDays(7),
                OfferTemplateCode = "UPLOADED_PDF",
                OfferAction = "submit"
            };
            await Assert.ThrowsAsync<EmployeeRuleException>(() => hrSvc.SaveAsync("job-offers", submitMissingPdf, default));

            // 3. Submit with Formal Offer PDF -> Approver approves
            submitMissingPdf.OfferPdfFileKey = storedFormal1.Key;
            submitMissingPdf.OfferPdfFileName = storedFormal1.Name;
            submitMissingPdf.OfferPdfChecksum = storedFormal1.Checksum;
            var offerId = await hrSvc.SaveAsync("job-offers", submitMissingPdf, default);

            var offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
            {
                OfferId = offerId,
                RowVersion = Version(offer.RowVersion),
                Decision = "APPROVE",
                Comment = "PDF terms approved"
            }, default);

            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            Assert.Equal(s.Refs["OFFER_STATUS:APPROVED"], offer.StatusId);

            // 4. Replacing the Formal Offer PDF after approval invalidates prior approval and moves back to PENDING_APPROVAL
            var formalPdfBytes2 = MakeValidPdfBytes("Formal Offer v2 revised");
            var storedFormal2 = await storage.StoreOfferPdfAsync(MakeFormFile("Formal_Offer_v2.pdf", "application/pdf", formalPdfBytes2), default);
            var reviseInput = new RecruitmentInput
            {
                Id = offerId,
                RowVersion = Version(offer.RowVersion),
                ApplicationId = s.ApplicationId,
                PositionId = s.PositionId,
                EmploymentTypeId = s.PermanentTypeId,
                BasicSalary = 5200m,
                SalaryFrequency = "MONTHLY",
                OfferDate = today,
                ProposedStartDate = today.AddDays(14),
                ProbationMonths = 3,
                ExpiryDate = today.AddDays(7),
                OfferTemplateCode = "UPLOADED_PDF",
                OfferAction = "submit",
                OfferPdfFileKey = storedFormal2.Key,
                OfferPdfFileName = storedFormal2.Name,
                OfferPdfChecksum = storedFormal2.Checksum
            };
            await hrSvc.SaveAsync("job-offers", reviseInput, default);

            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            Assert.Equal(s.Refs["OFFER_STATUS:PENDING_APPROVAL"], offer.StatusId);
            Assert.Null(offer.ApprovedAt);

            // Approver re-approves v2 PDF and HR sends it
            await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
            {
                OfferId = offerId,
                RowVersion = Version(offer.RowVersion),
                Decision = "APPROVE",
                Comment = "Approved revised PDF"
            }, default);

            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            var docVer = await hrSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default);
            Assert.Equal(storedFormal2.Key, docVer.OfferPdfFileKey);

            // 5. Outgoing offer email carries HR's formal PDF attachment
            var sentMsg = Assert.Single(sender.Messages);
            Assert.NotNull(sentMsg.Attachments);
            var att = Assert.Single(sentMsg.Attachments);
            Assert.Equal("Formal_Offer_v2.pdf", att.Name);
            Assert.Equal("application/pdf", att.ContentType);
            Assert.Equal(formalPdfBytes2, att.Content);

            var tokenMatch = System.Text.RegularExpressions.Regex.Match(sentMsg.Text, @"\?token=([^\s&]+)");
            Assert.True(tokenMatch.Success);
            var offerToken = Uri.UnescapeDataString(tokenMatch.Groups[1].Value);

            var candView = await publicSvc.CandidateViewAsync(offerToken, _protection, default);
            Assert.True(candView.HasOfferPdf);
            Assert.Equal("Formal_Offer_v2.pdf", candView.OfferPdfFileName);

            var (dlBytes, dlName) = await publicSvc.GetCandidateOfferPdfAsync(offerToken, storage, default);
            Assert.Equal(formalPdfBytes2, dlBytes);
            Assert.Equal("Formal_Offer_v2.pdf", dlName);

            // 6. Candidate cannot accept without uploading a signed PDF, nor with a non-PDF file
            var acceptInput = candView.Input;
            acceptInput.DataConsent = true;
            await Assert.ThrowsAsync<EmployeeRuleException>(() =>
                publicSvc.SubmitCandidateAsync(offerToken, acceptInput, "accept", _protection, "127.0.0.1", default, signedOfferPdf: null));

            var nonPdfSigned = new StoredRecruitmentFile("fake.docx", "signed.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", new string('C', 64), "clean");
            await Assert.ThrowsAsync<EmployeeRuleException>(() =>
                publicSvc.SubmitCandidateAsync(offerToken, acceptInput, "accept", _protection, "127.0.0.1", default, signedOfferPdf: nonPdfSigned));

            // 7. Candidate accepts with valid signed PDF -> recorded on offer, doc version, applicant documents & confirmation email
            var signedBytes1 = MakeValidPdfBytes("Candidate Signed PDF v1");
            var storedSigned1 = await storage.StoreOfferPdfAsync(MakeFormFile("Aina_Signed_Offer.pdf", "application/pdf", signedBytes1), default);
            await publicSvc.SubmitCandidateAsync(offerToken, acceptInput, "accept", _protection, "127.0.0.1", default, storedSigned1);

            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            Assert.Equal(s.Refs["OFFER_STATUS:ACCEPTED"], offer.StatusId);
            Assert.Equal(storedSigned1.Key, offer.SignedOfferPdfFileKey);
            Assert.Equal("CANDIDATE", offer.SignedOfferPdfUploadedByKind);

            var confirmMail = await db.Set<RecruitmentEmail>().AsNoTracking()
                .SingleAsync(m => m.ApplicationId == s.ApplicationId && m.TemplateCode == "OFFER_ACCEPTED_CONFIRMATION");
            var decryptedMail = JsonSerializer.Deserialize<RecruitmentMail>(_protection.CreateProtector("Recruitment.Email.v1").Unprotect(confirmMail.Payload))!;
            Assert.Equal(storedSigned1.Key, decryptedMail.AttachmentFileKey);

            // 8. HR Action 1: Direct replace of signed PDF on accepted offer
            var hrSignedBytes = MakeValidPdfBytes("HR Corrected Signed PDF");
            var storedHrSigned = await storage.StoreOfferPdfAsync(MakeFormFile("Corrected_Signed.pdf", "application/pdf", hrSignedBytes), default);
            await hrSvc.ReplaceSignedOfferPdfAsync(offerId, Version(offer.RowVersion), storedHrSigned, "Candidate emailed clearer scan", default);

            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            Assert.Equal(storedHrSigned.Key, offer.SignedOfferPdfFileKey);
            Assert.Equal("HR", offer.SignedOfferPdfUploadedByKind);

            // 9. HR Action 2: Request candidate to re-upload signed PDF + candidate uploads replacement via new link
            await hrSvc.RequestSignedOfferReuploadAsync(offerId, Version(offer.RowVersion), "Please include initials on page 1", default);
            var reuploadMailRow = await db.Set<RecruitmentEmail>().AsNoTracking()
                .SingleAsync(m => m.ApplicationId == s.ApplicationId && m.TemplateCode == "OFFER_SIGNED_REUPLOAD");
            var reuploadPayload = JsonSerializer.Deserialize<RecruitmentMail>(_protection.CreateProtector("Recruitment.Email.v1").Unprotect(reuploadMailRow.Payload))!;
            Assert.Equal(storedFormal2.Key, reuploadPayload.AttachmentFileKey);

            var reuploadInv = await db.Set<ApplicationInvitation>().AsNoTracking()
                .Where(i => i.ApplicationId == s.ApplicationId && i.Purpose == "OFFER_REUPLOAD" && i.ConsumedAt == null && i.RevokedAt == null)
                .SingleAsync();
            // Extract raw token from history/mail: create a fresh invitation using messaging directly isn't needed if we match hash, wait - Body has {{RECRUITMENT_PUBLIC_URL}}/Recruitment/Candidate?token=<token>
            var reuploadTokenMatch = System.Text.RegularExpressions.Regex.Match(reuploadPayload.Body, @"\?token=([^\s&]+)");
            Assert.True(reuploadTokenMatch.Success);
            var reuploadToken = Uri.UnescapeDataString(reuploadTokenMatch.Groups[1].Value);

            var reuploadView = await publicSvc.CandidateViewAsync(reuploadToken, _protection, default);
            Assert.Equal("OFFER_REUPLOAD", reuploadView.Purpose);
            Assert.Equal("Please include initials on page 1", reuploadView.CorrectionReason);

            var candidateReuploadBytes = MakeValidPdfBytes("Candidate Final Signed PDF");
            var storedReupload = await storage.StoreOfferPdfAsync(MakeFormFile("Final_Signed.pdf", "application/pdf", candidateReuploadBytes), default);
            var reuploadInput = reuploadView.Input;
            reuploadInput.DataConsent = true;
            await publicSvc.SubmitCandidateAsync(reuploadToken, reuploadInput, "reupload-signed", _protection, "127.0.0.1", default, storedReupload);

            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            Assert.Equal(storedReupload.Key, offer.SignedOfferPdfFileKey);
            Assert.Equal("CANDIDATE", offer.SignedOfferPdfUploadedByKind);

            var (hrReadBytes, hrReadName, _) = await hrSvc.ReadOfferPdfForHrAsync(offerId, "signed", null, storage, default);
            Assert.Equal(candidateReuploadBytes, hrReadBytes);
            Assert.Equal("Final_Signed.pdf", hrReadName);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Company_Master_Offer_Template_Library_Supports_Docx_And_Pdf_With_Company_Isolation()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hrms_offer_tpl_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var db = fixture.NewContext();
            var s = await SeedAsync(db);
            var storage = CreateStorage(tempDir, db);

            var http = new FixedHttpContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, s.HrUserId.ToString()),
                        new Claim(ClaimTypes.Role, "HR_MANAGER"),
                        new Claim(CompanyClaims.CompanyId, s.CompanyId.ToString())
                    ], "test"))
                }
            };
            var nav = new AllowNavigation();
            var companyCtx = new CurrentCompanyContext(http);
            var audit = new HrmsAuditWriter(db, http);
            var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, new SystemParameterService(db, companyCtx));
            var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));

            var page = new OfferLetterTemplatesModel(db, security, nav, storage, audit, lifecycle)
            {
                TempData = new TempDataDictionary(http.HttpContext, new FakeTempDataProvider())
            };
            page.PageContext.HttpContext = http.HttpContext;

            var docxBytes = MakeMinimalDocxBytes();
            await page.OnPostUploadAsync(
                "hr-manager",
                "Permanent Staff Offer Template",
                "Permanent",
                "v1.0",
                "Company master DOCX",
                MakeFormFile("PermanentTemplate.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                default);

            var saved = await db.Set<CompanyOfferLetterTemplate>().SingleAsync(t => t.CompanyId == s.CompanyId && t.DeletedAt == null);
            Assert.Equal("Permanent Staff Offer Template", saved.Title);
            Assert.Equal("PermanentTemplate.docx", saved.FileName);

            var dl = Assert.IsType<FileContentResult>(await page.OnGetDownloadAsync("hr-manager", saved.Id, default));
            Assert.Equal(docxBytes, dl.FileContents);

            // Disallowed image file is rejected by StoreOfferTemplateFileAsync
            await Assert.ThrowsAsync<EmployeeRuleException>(() =>
                storage.StoreOfferTemplateFileAsync(MakeFormFile("photo.png", "image/png", [137, 80, 78, 71, 13, 10, 26, 10]), default));

            // Other company cannot download Company A's template
            http.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, s.HrUserId.ToString()),
                    new Claim(ClaimTypes.Role, "HR_MANAGER"),
                    new Claim(CompanyClaims.CompanyId, s.OtherCompanyId.ToString())
                ], "test"))
            };
            page.PageContext.HttpContext = http.HttpContext;
            Assert.IsType<NotFoundResult>(await page.OnGetDownloadAsync("hr-manager", saved.Id, default));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Company_Master_Offer_Template_Enforces_Individual_Crud_Permissions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hrms_offer_tpl_perm_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var db = fixture.NewContext();
            var s = await SeedAsync(db);
            var storage = CreateStorage(tempDir, db);
            var docxBytes = MakeMinimalDocxBytes();

            OfferLetterTemplatesModel BuildPage(INavigationPermissionService nav)
            {
                var http = new FixedHttpContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                        [
                            new Claim(ClaimTypes.NameIdentifier, s.HrUserId.ToString()),
                            new Claim(ClaimTypes.Role, "HR_MANAGER"),
                            new Claim(CompanyClaims.CompanyId, s.CompanyId.ToString())
                        ], "test"))
                    }
                };
                var companyCtx = new CurrentCompanyContext(http);
                var audit = new HrmsAuditWriter(db, http);
                var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, new SystemParameterService(db, companyCtx));
                var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
                var model = new OfferLetterTemplatesModel(db, security, nav, storage, audit, lifecycle)
                {
                    TempData = new TempDataDictionary(http.HttpContext, new FakeTempDataProvider())
                };
                model.PageContext.HttpContext = http.HttpContext;
                return model;
            }

            // 1. Create-only user can upload, but cannot edit (replace) or delete
            var createOnlyPage = BuildPage(new AllowNavigation(canCreate: true, canEdit: false, canApprove: false, canDelete: false));
            await createOnlyPage.OnPostUploadAsync(
                "hr-manager",
                "Create Only Template",
                "Permanent",
                "v1.0",
                null,
                MakeFormFile("CreateOnly.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                default);
            var tpl = await db.Set<CompanyOfferLetterTemplate>().SingleAsync(t => t.CompanyId == s.CompanyId && t.DeletedAt == null);

            Assert.IsType<ForbidResult>(await createOnlyPage.OnPostReplaceAsync(
                "hr-manager", tpl.Id, "v1.1", null,
                MakeFormFile("Replaced.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                ct: default));
            Assert.IsType<ForbidResult>(await createOnlyPage.OnPostDeleteAsync("hr-manager", tpl.Id, default));

            // 2. View-only user can download, but gets Forbid on upload, replace, and delete
            var viewOnlyPage = BuildPage(new AllowNavigation(canCreate: false, canEdit: false, canApprove: false, canDelete: false));
            Assert.IsType<FileContentResult>(await viewOnlyPage.OnGetDownloadAsync("hr-manager", tpl.Id, default));
            Assert.IsType<ForbidResult>(await viewOnlyPage.OnPostUploadAsync(
                "hr-manager", "Blocked", null, "v1.0", null,
                MakeFormFile("Blocked.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                default));
            Assert.IsType<ForbidResult>(await viewOnlyPage.OnPostReplaceAsync(
                "hr-manager", tpl.Id, "v1.1", null,
                MakeFormFile("BlockedReplace.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                ct: default));
            Assert.IsType<ForbidResult>(await viewOnlyPage.OnPostDeleteAsync("hr-manager", tpl.Id, default));

            // 3. Edit-only user can replace, but cannot upload or delete
            var editOnlyPage = BuildPage(new AllowNavigation(canCreate: false, canEdit: true, canApprove: false, canDelete: false));
            Assert.IsType<ForbidResult>(await editOnlyPage.OnPostUploadAsync(
                "hr-manager", "Blocked Upload", null, "v1.0", null,
                MakeFormFile("BlockedUpload.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                default));
            Assert.IsType<RedirectToPageResult>(await editOnlyPage.OnPostReplaceAsync(
                "hr-manager", tpl.Id, "v2.0", "Updated by edit-only role",
                MakeFormFile("Edited.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                ct: default));
            Assert.IsType<ForbidResult>(await editOnlyPage.OnPostDeleteAsync("hr-manager", tpl.Id, default));

            var refreshed = await db.Set<CompanyOfferLetterTemplate>().AsNoTracking().SingleAsync(t => t.Id == tpl.Id);
            Assert.Equal("v2.0", refreshed.VersionLabel);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Company_Master_Offer_Template_Supports_Inline_Preview_And_Metadata_Only_Edit()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hrms_offer_tpl_preview_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var db = fixture.NewContext();
            var s = await SeedAsync(db);
            var storage = CreateStorage(tempDir, db);
            var docxBytes = MakeMinimalDocxBytes();
            var pdfBytes = MakeValidPdfBytes("Sample Master PDF Offer");

            OfferLetterTemplatesModel BuildPage(long companyId)
            {
                var http = new FixedHttpContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                        [
                            new Claim(ClaimTypes.NameIdentifier, s.HrUserId.ToString()),
                            new Claim(ClaimTypes.Role, "HR_MANAGER"),
                            new Claim(CompanyClaims.CompanyId, companyId.ToString())
                        ], "test"))
                    }
                };
                var nav = new AllowNavigation();
                var companyCtx = new CurrentCompanyContext(http);
                var audit = new HrmsAuditWriter(db, http);
                var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, new SystemParameterService(db, companyCtx));
                var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
                var model = new OfferLetterTemplatesModel(db, security, nav, storage, audit, lifecycle)
                {
                    TempData = new TempDataDictionary(http.HttpContext, new FakeTempDataProvider())
                };
                model.PageContext.HttpContext = http.HttpContext;
                return model;
            }

            var page = BuildPage(s.CompanyId);

            // Upload a DOCX template and a PDF template
            await page.OnPostUploadAsync(
                "hr-manager",
                "DOCX Template",
                "Permanent",
                "v1.0",
                "Word version",
                MakeFormFile("MasterOffer.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", docxBytes),
                default);
            await page.OnPostUploadAsync(
                "hr-manager",
                "PDF Template",
                "Contract",
                "v1.0",
                "PDF version",
                MakeFormFile("MasterOffer.pdf", "application/pdf", pdfBytes),
                default);

            var docxTpl = await db.Set<CompanyOfferLetterTemplate>().SingleAsync(t => t.CompanyId == s.CompanyId && t.Title == "DOCX Template");
            var pdfTpl = await db.Set<CompanyOfferLetterTemplate>().SingleAsync(t => t.CompanyId == s.CompanyId && t.Title == "PDF Template");

            // 1. DOCX preview renders safe A4 HTML with document text + CSP header
            var docxPreview = Assert.IsType<ContentResult>(await page.OnGetPreviewAsync("hr-manager", docxTpl.Id, default));
            Assert.Equal("text/html; charset=utf-8", docxPreview.ContentType);
            Assert.Contains("Master Offer", docxPreview.Content);
            Assert.True(page.Response.Headers.ContainsKey("Content-Security-Policy"));

            // 2. PDF preview streams inline application/pdf
            var pdfPreview = Assert.IsType<FileContentResult>(await page.OnGetPreviewAsync("hr-manager", pdfTpl.Id, default));
            Assert.Equal("application/pdf", pdfPreview.ContentType);
            Assert.Equal(pdfBytes, pdfPreview.FileContents);
            Assert.StartsWith("inline;", page.Response.Headers["Content-Disposition"].ToString());

            // 3. Other company cannot preview Company A's template
            var otherCompanyPage = BuildPage(s.OtherCompanyId);
            Assert.IsType<NotFoundResult>(await otherCompanyPage.OnGetPreviewAsync("hr-manager", pdfTpl.Id, default));

            // 4. Edit modal can update metadata without uploading a replacement file
            var originalKey = docxTpl.FileObjectKey;
            var originalChecksum = docxTpl.Checksum;
            await page.OnPostReplaceAsync(
                "hr-manager",
                docxTpl.Id,
                "v1.2",
                "Updated metadata without re-upload",
                templateFile: null,
                title: "DOCX Template Updated",
                employmentTypeLabel: "Executive",
                ct: default);

            var edited = await db.Set<CompanyOfferLetterTemplate>().AsNoTracking().SingleAsync(t => t.Id == docxTpl.Id);
            Assert.Equal("DOCX Template Updated", edited.Title);
            Assert.Equal("Executive", edited.EmploymentTypeLabel);
            Assert.Equal("v1.2", edited.VersionLabel);
            Assert.Equal("Updated metadata without re-upload", edited.Description);
            Assert.Equal(originalKey, edited.FileObjectKey);
            Assert.Equal(originalChecksum, edited.Checksum);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Signed_Offer_Reuploads_Supersede_Prior_Docs_And_Transfer_Latest_As_Employment_Letter_On_Conversion()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hrms_offer_convert_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var db = fixture.NewContext();
            var s = await SeedAsync(db);
            var storage = CreateStorage(tempDir, db);
            var sender = new RecordingEmailSender();
            var hrSvc = CreateService(db, s.CompanyId, s.HrUserId, sender, storage);
            var approverSvc = CreateService(db, s.CompanyId, s.ApproverUserId, sender, storage);
            var publicSvc = CreateService(db, s.CompanyId, null, sender, storage);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var now = DateTimeOffset.UtcNow;

            async Task<long> EnsureRefAsync(string typeCode, string valueCode, string valueName)
            {
                var rt = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == typeCode);
                if (rt == null)
                {
                    rt = new ReferenceType { TypeCode = typeCode, Name = typeCode, IsActive = true, CreatedAt = now };
                    db.ReferenceTypes.Add(rt);
                    await db.SaveChangesAsync();
                }
                var rv = await db.ReferenceValues.SingleOrDefaultAsync(v => v.ReferenceTypeId == rt.Id && v.ValueCode == valueCode && v.CompanyId == null);
                if (rv == null)
                {
                    rv = new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = valueCode, ValueName = valueName, IsActive = true, CreatedAt = now };
                    db.ReferenceValues.Add(rv);
                    await db.SaveChangesAsync();
                }
                return rv.Id;
            }

            var empLetterTypeId = await EnsureRefAsync("DOCUMENT_TYPE", "EMPLOYMENT_LETTER", "Employment Letter");
            await EnsureRefAsync("DOCUMENT_TYPE", "SUPPORTING", "Supporting");
            await EnsureRefAsync("DOCUMENT_TYPE", "CV", "Cv");
            await EnsureRefAsync("EMPLOYMENT_STATUS", "PROBATION", "Probation");
            await EnsureRefAsync("EMPLOYMENT_STATUS", "CONFIRMED", "Confirmed");
            await EnsureRefAsync("SALARY_TYPE", "MONTHLY", "Monthly");
            var bankId = await EnsureRefAsync("BANK", "MAYBANK", "Maybank");
            var relId = await EnsureRefAsync("RELATIONSHIP", "OTHER", "Other");

            var branch = new BranchSite
            {
                Id = s.CompanyId,
                CompanyId = s.CompanyId,
                SiteCode = "BR-" + s.CompanyId,
                SiteName = "HQ Branch",
                IsActive = true,
                CreatedAt = now
            };
            db.BranchSites.Add(branch);

            var empRole = await db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "EMPLOYEE" && r.DeletedAt == null);
            if (empRole == null)
            {
                empRole = new Role { RoleCode = "EMPLOYEE", RoleName = "Employee", IsActive = true, CreatedAt = now };
                db.Roles.Add(empRole);
            }

            // Populate pre-employment fill-up data required by ConvertAsync
            var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new TestWebHostEnvironment(Path.GetTempPath()));
            var personal = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == s.ApplicationId);
            personal.DateOfBirth = new DateOnly(1996, 5, 15);
            personal.EncryptedNricOrPassport = protector.Encrypt("960515-10-1234");
            personal.NricOrPassportBlindIndex = protector.BlindIndex("960515-10-1234");
            personal.Address = "12 Jalan Test";

            db.Add(new ApplicantStatutoryInfo
            {
                ApplicationId = s.ApplicationId,
                BankId = bankId,
                AccountHolderName = personal.FullName,
                EncryptedBankAccountNo = protector.Encrypt("1122334455"),
                BankAccountNoLast4 = "4455",
                CreatedAt = now
            });
            db.Add(new ApplicantDeclaration
            {
                ApplicationId = s.ApplicationId,
                DataConsent = true,
                PrivacyNoticeVersion = "v1.0",
                SubmittedAt = now,
                CreatedAt = now
            });
            db.Add(new ApplicantEmergencyContact
            {
                ApplicationId = s.ApplicationId,
                ContactName = "Emergency Contact",
                RelationshipId = relId,
                ContactNo = "0198887777",
                IsPrimary = true,
                CreatedAt = now
            });
            await db.SaveChangesAsync();

            // Prepare, approve, and send offer with formal PDF
            var formalPdf = MakeValidPdfBytes("Formal Offer PDF");
            var storedFormal = await storage.StoreOfferPdfAsync(MakeFormFile("FormalOffer.pdf", "application/pdf", formalPdf), default);
            var offerId = await hrSvc.SaveAsync("job-offers", new RecruitmentInput
            {
                ApplicationId = s.ApplicationId,
                PositionId = s.PositionId,
                EmploymentTypeId = s.PermanentTypeId,
                OfferDate = today,
                ProposedStartDate = today.AddDays(14),
                ExpiryDate = today.AddDays(7),
                BasicSalary = 5500m,
                SalaryFrequency = "MONTHLY",
                ProbationMonths = 3,
                OfferTemplateCode = "UPLOADED_PDF",
                OfferAction = "submit",
                OfferPdfFileKey = storedFormal.Key,
                OfferPdfFileName = storedFormal.Name,
                OfferPdfChecksum = storedFormal.Checksum
            }, default);

            var offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
            {
                OfferId = offerId,
                RowVersion = Version(offer.RowVersion),
                Decision = "APPROVE",
                Comment = "Approved for test"
            }, default);
            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            await hrSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default);

            var sentMsg = Assert.Single(sender.Messages);
            var offerTokenMatch = System.Text.RegularExpressions.Regex.Match(sentMsg.Text, @"\?token=([^\s&]+)");
            Assert.True(offerTokenMatch.Success);
            var offerToken = Uri.UnescapeDataString(offerTokenMatch.Groups[1].Value);
            var candView = await publicSvc.CandidateViewAsync(offerToken, _protection, default);

            // 1. Candidate accepts with Signed PDF #1
            var signed1Bytes = MakeValidPdfBytes("Candidate Signed PDF #1");
            var storedSigned1 = await storage.StoreOfferPdfAsync(MakeFormFile("Signed1.pdf", "application/pdf", signed1Bytes), default);
            var acceptInput = candView.Input;
            acceptInput.DataConsent = true;
            await publicSvc.SubmitCandidateAsync(offerToken, acceptInput, "accept", _protection, "127.0.0.1", default, storedSigned1);

            // 2. HR replaces with Signed PDF #2
            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            var signed2Bytes = MakeValidPdfBytes("HR Replaced Signed PDF #2");
            var storedSigned2 = await storage.StoreOfferPdfAsync(MakeFormFile("Signed2.pdf", "application/pdf", signed2Bytes), default);
            await hrSvc.ReplaceSignedOfferPdfAsync(offerId, Version(offer.RowVersion), storedSigned2, "Replacing illegible scan", default);

            // 3. HR requests re-upload & candidate uploads Signed PDF #3
            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            await hrSvc.RequestSignedOfferReuploadAsync(offerId, Version(offer.RowVersion), "Please upload all pages", default);
            var reuploadMailRow = await db.Set<RecruitmentEmail>().AsNoTracking()
                .SingleAsync(m => m.ApplicationId == s.ApplicationId && m.TemplateCode == "OFFER_SIGNED_REUPLOAD");
            var reuploadPayload = JsonSerializer.Deserialize<RecruitmentMail>(_protection.CreateProtector("Recruitment.Email.v1").Unprotect(reuploadMailRow.Payload))!;
            var reuploadTokenMatch = System.Text.RegularExpressions.Regex.Match(reuploadPayload.Body, @"\?token=([^\s&]+)");
            Assert.True(reuploadTokenMatch.Success);
            var reuploadToken = Uri.UnescapeDataString(reuploadTokenMatch.Groups[1].Value);
            var reuploadView = await publicSvc.CandidateViewAsync(reuploadToken, _protection, default);

            var signed3Bytes = MakeValidPdfBytes("Candidate Final Signed PDF #3");
            var storedSigned3 = await storage.StoreOfferPdfAsync(MakeFormFile("Signed3.pdf", "application/pdf", signed3Bytes), default);
            var reuploadInput = reuploadView.Input;
            reuploadInput.DataConsent = true;
            await publicSvc.SubmitCandidateAsync(reuploadToken, reuploadInput, "reupload-signed", _protection, "127.0.0.1", default, storedSigned3);

            // Only 1 active SIGNED_OFFER_LETTER ApplicantDocument remains (PDF #3); PDF #1 & #2 were soft-deleted
            var activeSignedAppDocs = await db.Set<ApplicantDocument>().AsNoTracking()
                .Where(d => d.ApplicationId == s.ApplicationId && d.DeletedAt == null)
                .ToListAsync();
            Assert.Single(activeSignedAppDocs);
            Assert.Equal(storedSigned3.Key, activeSignedAppDocs[0].FileObjectKey);

            // 4. Convert accepted offer to employee
            offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
            var conversion = await hrSvc.ConvertAsync(new RecruitmentInput
            {
                Id = offerId,
                RowVersion = Version(offer.RowVersion),
                LoginEmail = $"aina.emp.{s.CompanyId}@oriq.test",
                UserGroupId = empRole.Id,
                BranchId = branch.Id,
                SuperiorId = s.HrUserId,
                ProbationMonths = 3
            }, default);

            // Exactly 1 EmployeeDocument transferred, categorized as EMPLOYMENT_LETTER, isolated key, matching Signed PDF #3 bytes
            var empDocs = await db.EmployeeDocuments.AsNoTracking()
                .Where(d => d.EmployeeId == conversion.EmployeeId && d.DeletedAt == null)
                .ToListAsync();
            Assert.Single(empDocs);
            Assert.Equal(empLetterTypeId, empDocs[0].DocumentTypeId);
            Assert.NotEqual(storedSigned3.Key, empDocs[0].FileObjectKey);

            var isolatedStored = await db.Set<RecruitmentStoredFile>().AsNoTracking()
                .SingleOrDefaultAsync(f => f.FileKey == empDocs[0].FileObjectKey);
            Assert.NotNull(isolatedStored);
            Assert.Equal(signed3Bytes, isolatedStored.FileData);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FakeTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object?> LoadTempData(HttpContext context) => new Dictionary<string, object?>();
        public void SaveTempData(HttpContext context, IDictionary<string, object?> values) { }
    }
}
