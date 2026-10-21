using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentVacanciesModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    RecruitmentPipelineService pipeline,
    RecruitmentSettings settings,
    IDataProtectionProvider? protection = null,
    ICompanyTimeService? companyTime = null,
    IHrmsAuditWriter? audit = null,
    Microsoft.AspNetCore.OutputCaching.IOutputCacheStore? outputCacheStore = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public List<PipelineStageItem> PipelineStages { get; private set; } = [];

    [BindProperty(SupportsGet = true)] public string? Tab { get; set; } = "vacancies";
    [BindProperty(SupportsGet = true)] public string? Filter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }

    [BindProperty(SupportsGet=true)] public int PageNumber {get;set;}=1;
    public const int PageSize=25;
    public int TotalCount {get;private set;}
    public int TotalPages=>Math.Max(1,(int)Math.Ceiling(TotalCount/(double)PageSize));

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public string PublicApplicationUrl => settings.PublicUrl("");
    public string? CompanyCareerPageUrl { get; private set; }

    public sealed record VacancyRow(
        long Id,
        string VacancyCode,
        string Title,
        string PositionTitle,
        string DepartmentName,
        string? RequisitionNo,
        int Openings,
        int ApplicantCount,
        int ActivePostingsCount,
        string Status,
        string Stage,
        string NextStep,
        DateOnly OpeningDate,
        DateOnly? ClosingDate,
        bool IsArchived,
        string? PublicSlug,
        string? PublicSummary,
        string? PublicBenefits,
        bool ShowSalaryOnCareerPage,
        bool HasCompanySitePosting,
        string VisibilityCode,
        string VisibilityReason,
        string? PublicJobUrl,
        string? PreviewUrl);

    public sealed record PostingRow(
        long Id,
        long VacancyId,
        string VacancyTitle,
        string PlatformName,
        string PostingUrl,
        string Status,
        DateOnly PostedDate,
        DateOnly? ExpiryDate);

    public List<VacancyRow> Vacancies { get; private set; } = [];
    public List<PostingRow> Postings { get; private set; } = [];

    public bool CanPublishPosting => Access.IsSystemAccount || Access.CanDo("vacancies.publish_posting") || Access.CanEdit;
    public bool CanCloseVacancy => Access.IsSystemAccount || Access.CanDo("vacancies.close") || Access.CanEdit;

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Vacancies, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, Tab, Filter, Search, PageNumber });
        }

        var companyId = security.Company;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "vacancies", ct);

        var currentTab = (Tab ?? "vacancies").ToLowerInvariant();
        if (currentTab == "postings")
        {
            var postingsQuery = from p in db.Set<JobPosting>().AsNoTracking()
                                join v in db.Set<JobVacancy>().AsNoTracking() on p.VacancyId equals v.Id
                                join rv in db.ReferenceValues.AsNoTracking() on p.PlatformId equals rv.Id into rvs
                                from rv in rvs.DefaultIfEmpty()
                                where v.CompanyId == companyId && p.DeletedAt == null && v.DeletedAt == null
                                orderby p.Id descending
                                select new PostingRow(
                                    p.Id,
                                    p.VacancyId,
                                    v.Title,
                                    rv != null ? rv.ValueName : "Platform",
                                    p.AdUrl ?? "",
                                    p.Status,
                                    p.PostedDate,
                                    p.ExpiryDate
                                );
            TotalCount=await postingsQuery.CountAsync(ct);PageNumber=Math.Clamp(PageNumber,1,TotalPages);
            Postings = await postingsQuery.Skip((PageNumber-1)*PageSize).Take(PageSize).ToListAsync(ct);
        }
        else
        {
            var today = companyTime != null ? await companyTime.GetTodayAsync(ct) : DateOnly.FromDateTime(DateTime.UtcNow);

            var company = await db.Companies.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId && c.DeletedAt == null, ct);
            var isCompanyActive = company != null && company.IsActive;

            var careerSettings = await db.Set<CompanyCareerSettings>().AsNoTracking()
                .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.DeletedAt == null, ct);
            var isCompanyCareerEnabled = careerSettings != null && careerSettings.IsEnabled;
            var companySlug = careerSettings?.PublicSlug ?? "";
            if (!string.IsNullOrWhiteSpace(companySlug))
            {
                CompanyCareerPageUrl = $"/careers/{companySlug}";
            }

            var companySitePlatformId = await db.ReferenceValues.AsNoTracking()
                .Where(r => r.ReferenceType.TypeCode == "JOB_PLATFORM" && r.ValueCode == "COMPANY_SITE")
                .Select(r => (long?)r.Id)
                .FirstOrDefaultAsync(ct);

            var query = from v in db.Set<JobVacancy>().AsNoTracking()
                        join pos in db.Positions.AsNoTracking() on v.PositionId equals pos.Id into poss
                        from pos in poss.DefaultIfEmpty()
                        join dept in db.Departments.AsNoTracking() on pos.DepartmentId equals dept.Id into depts
                        from dept in depts.DefaultIfEmpty()
                        join req in db.Set<JobRequisition>().AsNoTracking() on v.RequisitionId equals req.Id into reqs
                        from req in reqs.DefaultIfEmpty()
                        join reqSt in db.ReferenceValues.AsNoTracking() on req != null ? req.StatusId : 0 equals reqSt.Id into reqSts
                        from reqSt in reqSts.DefaultIfEmpty()
                        join st in db.ReferenceValues.AsNoTracking() on v.StatusId equals st.Id into sts
                        from st in sts.DefaultIfEmpty()
                        where v.CompanyId == companyId && v.DeletedAt == null
                            && (v.RequisitionId == null || req != null && req.CompanyId == companyId && req.DeletedAt == null
                                && db.ReferenceValues.Any(status => status.Id == req.StatusId
                                    && (status.ValueCode == "APPROVED" || status.ValueCode == "FULFILLED")))
                        select new
                        {
                            v.Id,
                            v.VacancyCode,
                            v.Title,
                            PositionTitle = pos != null ? pos.PositionTitle : "Unspecified Position",
                            DepartmentName = dept != null ? dept.DepartmentName : "Unspecified Dept",
                            RequisitionNo = req != null ? req.RequisitionNo : null,
                            RequisitionStatusCode = reqSt != null ? reqSt.ValueCode : null,
                            v.Openings,
                            StatusCode = st != null ? st.ValueCode : "OPEN",
                            v.OpeningDate,
                            v.ClosingDate,
                            v.ArchivedAt,
                            v.PublicSlug,
                            v.PublicSummary,
                            v.PublicBenefits,
                            v.ShowSalaryOnCareerPage
                        };

            if (!string.IsNullOrWhiteSpace(Search))
            {
                var s = Search.Trim().ToLower();
                query = query.Where(x => x.VacancyCode.ToLower().Contains(s) || x.Title.ToLower().Contains(s));
            }

            var filter = (Filter ?? "all").ToLowerInvariant();
            if (filter == "archived")
            {
                query = query.Where(x => x.ArchivedAt != null);
            }
            else
            {
                query = query.Where(x => x.ArchivedAt == null);
                if (filter == "draft")
                {
                    query = query.Where(x => x.StatusCode == "DRAFT");
                }
                else if (filter == "open")
                {
                    query = query.Where(x => x.StatusCode == "OPEN");
                }
                else if (filter == "closed")
                {
                    query = query.Where(x => x.StatusCode == "CLOSED" || x.StatusCode == "CANCELLED");
                }
            }

            TotalCount=await query.CountAsync(ct);PageNumber=Math.Clamp(PageNumber,1,TotalPages);
        var items = await query.OrderByDescending(x=>x.Id).Skip((PageNumber-1)*PageSize).Take(PageSize).ToListAsync(ct);
            var vacancyIds = items.Select(x => x.Id).ToList();

            var applicantCounts = await db.Set<JobApplication>().AsNoTracking()
                .Where(a => vacancyIds.Contains(a.VacancyId) && a.DeletedAt == null)
                .GroupBy(a => a.VacancyId)
                .Select(g => new { VacancyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.VacancyId, x => x.Count, ct);

            var activePostingCounts = await db.Set<JobPosting>().AsNoTracking()
                .Where(p => vacancyIds.Contains(p.VacancyId) && p.DeletedAt == null && p.Status == "ACTIVE")
                .GroupBy(p => p.VacancyId)
                .Select(g => new { VacancyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.VacancyId, x => x.Count, ct);

            var reservedCounts = await db.Set<JobApplication>().AsNoTracking()
                .Where(a => vacancyIds.Contains(a.VacancyId) && a.DeletedAt == null
                    && db.ReferenceValues.Any(st => st.Id == a.StatusId && (st.ValueCode == "HIRED" || st.ValueCode == "OFFER")))
                .GroupBy(a => a.VacancyId)
                .Select(g => new { VacancyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.VacancyId, x => x.Count, ct);

            var companySitePostings = companySitePlatformId.HasValue
                ? await db.Set<JobPosting>().AsNoTracking()
                    .Where(p => vacancyIds.Contains(p.VacancyId) && p.PlatformId == companySitePlatformId.Value && p.DeletedAt == null && p.Status == "ACTIVE")
                    .ToListAsync(ct)
                : [];

            var vacancyRows = new List<VacancyRow>(items.Count);
            foreach (var x in items)
            {
                var appCount = applicantCounts.GetValueOrDefault(x.Id, 0);
                var postCount = activePostingCounts.GetValueOrDefault(x.Id, 0);
                var reservedCount = reservedCounts.GetValueOrDefault(x.Id, 0);
                var sitePosting = companySitePostings.FirstOrDefault(p => p.VacancyId == x.Id);
                var hasSitePosting = sitePosting != null && (sitePosting.ExpiryDate == null || sitePosting.ExpiryDate >= today);
                var next = RecruitmentNextStep.ForVacancy(x.RequisitionNo, appCount, postCount, x.StatusCode);

                var visibility = RecruitmentRules.GetPublicVisibilityStatus(
                    isCompanyActive: isCompanyActive,
                    isCompanyCareerEnabled: isCompanyCareerEnabled,
                    isVacancyActive: x.StatusCode == "OPEN",
                    vacancyStatusCode: x.StatusCode,
                    isArchived: x.ArchivedAt != null,
                    openingDate: x.OpeningDate,
                    closingDate: x.ClosingDate,
                    openings: x.Openings,
                    reservedOpenings: reservedCount,
                    requisitionStatusCode: x.RequisitionStatusCode,
                    hasActiveCompanySitePosting: hasSitePosting,
                    postingExpiryDate: sitePosting?.ExpiryDate,
                    today: today,
                    publicSlug: x.PublicSlug);

                string? previewUrl = null;
                if (protection != null)
                {
                    try
                    {
                        var previewToken = await service.CreatePublicVacancyPreviewTokenAsync(x.Id, protection, ct);
                        previewUrl = Url.Page("/Recruitment/Apply", null, new { token = previewToken }, Request.Scheme);
                    }
                    catch { }
                }

                string? publicJobUrl = (!string.IsNullOrWhiteSpace(companySlug) && !string.IsNullOrWhiteSpace(x.PublicSlug))
                    ? $"/careers/{companySlug}/{x.PublicSlug}"
                    : null;

                vacancyRows.Add(new VacancyRow(
                    x.Id,
                    x.VacancyCode,
                    x.Title,
                    x.PositionTitle,
                    x.DepartmentName,
                    x.RequisitionNo,
                    x.Openings,
                    appCount,
                    postCount,
                    x.StatusCode,
                    next.Stage,
                    next.NextStep,
                    x.OpeningDate,
                    x.ClosingDate,
                    x.ArchivedAt != null,
                    x.PublicSlug,
                    x.PublicSummary,
                    x.PublicBenefits,
                    x.ShowSalaryOnCareerPage,
                    sitePosting != null,
                    visibility.Code,
                    visibility.Reason,
                    publicJobUrl,
                    previewUrl
                ));
            }

            Vacancies = vacancyRows;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostToggleCareerPostingAsync(long vacancyId, bool publish, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !CanPublishPosting) return Forbid();

        var companyId = security.Company;
        var vacancy = await db.Set<JobVacancy>()
            .FirstOrDefaultAsync(v => v.Id == vacancyId && v.CompanyId == companyId && v.DeletedAt == null, ct);

        if (vacancy == null)
        {
            ErrorMessage = "Vacancy not found.";
            return RedirectToPage(new { roleDashboard = Definition.Slug, Tab, Filter, Search });
        }

        if (string.IsNullOrWhiteSpace(vacancy.PublicSlug))
        {
            vacancy.PublicSlug = await CareerSlugHelper.GenerateJobSlugAsync(db, companyId, vacancy.Title, vacancy.VacancyCode, vacancy.Id, ct);
        }

        var careerSettings = await db.Set<CompanyCareerSettings>()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.DeletedAt == null, ct);
        var companySlug = careerSettings?.PublicSlug ?? "company";

        var companySitePlatform = await db.ReferenceValues
            .Include(r => r.ReferenceType)
            .FirstOrDefaultAsync(r => r.ReferenceType.TypeCode == "JOB_PLATFORM" && r.ValueCode == "COMPANY_SITE", ct);

        if (companySitePlatform == null)
        {
            ErrorMessage = "COMPANY_SITE platform reference is not configured.";
            return RedirectToPage(new { roleDashboard = Definition.Slug, Tab, Filter, Search });
        }

        var today = companyTime != null ? await companyTime.GetTodayAsync(ct) : DateOnly.FromDateTime(DateTime.UtcNow);
        var now = DateTimeOffset.UtcNow;
        var actorId = long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : (long?)null;

        var existingPosting = await db.Set<JobPosting>()
            .FirstOrDefaultAsync(p => p.VacancyId == vacancy.Id && p.PlatformId == companySitePlatform.Id && p.DeletedAt == null, ct);

        if (publish)
        {
            var targetExpiry = vacancy.ClosingDate;
            var adUrl = $"/careers/{companySlug}/{vacancy.PublicSlug}";

            if (existingPosting != null)
            {
                existingPosting.Status = "ACTIVE";
                existingPosting.ExpiryDate = targetExpiry;
                existingPosting.AdUrl = adUrl;
                existingPosting.UpdatedAt = now;
                existingPosting.UpdatedBy = actorId;
            }
            else
            {
                db.Set<JobPosting>().Add(new JobPosting
                {
                    VacancyId = vacancy.Id,
                    PlatformId = companySitePlatform.Id,
                    AdUrl = adUrl,
                    PostedDate = today,
                    ExpiryDate = targetExpiry,
                    Status = "ACTIVE",
                    Notes = "Published to company career page",
                    CreatedAt = now,
                    CreatedBy = actorId
                });
            }

            audit?.Record("JobPosting", AuditAction.Create, vacancy.Id,
                $"Published vacancy '{vacancy.Title}' ({vacancy.VacancyCode}) to company career page.",
                new { vacancy.Id, vacancy.VacancyCode, TargetExpiry = targetExpiry });

            if (vacancy.OpeningDate > today)
            {
                Message = $"Vacancy '{vacancy.Title}' is published for {vacancy.OpeningDate:d}. It is scheduled to go live publicly on {vacancy.OpeningDate:d}. (To make it live immediately, edit the vacancy and set Opening Date to today or earlier).";
            }
            else
            {
                Message = $"Vacancy '{vacancy.Title}' is now live on the career page.";
            }
        }
        else
        {
            if (existingPosting != null && existingPosting.Status == "ACTIVE")
            {
                existingPosting.Status = "EXPIRED";
                existingPosting.ExpiryDate = today;
                existingPosting.UpdatedAt = now;
                existingPosting.UpdatedBy = actorId;

                audit?.Record("JobPosting", AuditAction.Update, vacancy.Id,
                    $"Unpublished vacancy '{vacancy.Title}' ({vacancy.VacancyCode}) from company career page.",
                    new { vacancy.Id, vacancy.VacancyCode });
            }

            Message = $"Vacancy '{vacancy.Title}' was removed from the career page.";
        }

        await db.SaveChangesAsync(ct);
        if (outputCacheStore != null)
        {
            await outputCacheStore.EvictByTagAsync("careers-cache", ct);
        }
        return RedirectToPage(new { roleDashboard = Definition.Slug, Tab, Filter, Search });
    }

    public async Task<IActionResult> OnPostUpdateCareerDetailsAsync(
        long vacancyId,
        string? publicSummary,
        string? publicBenefits,
        bool showSalaryOnCareerPage,
        CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !CanPublishPosting) return Forbid();

        var companyId = security.Company;
        var vacancy = await db.Set<JobVacancy>()
            .FirstOrDefaultAsync(v => v.Id == vacancyId && v.CompanyId == companyId && v.DeletedAt == null, ct);

        if (vacancy == null)
        {
            ErrorMessage = "Vacancy not found.";
            return RedirectToPage(new { roleDashboard = Definition.Slug, Tab, Filter, Search });
        }

        if (string.IsNullOrWhiteSpace(vacancy.PublicSlug))
        {
            vacancy.PublicSlug = await CareerSlugHelper.GenerateJobSlugAsync(db, companyId, vacancy.Title, vacancy.VacancyCode, vacancy.Id, ct);
        }

        vacancy.PublicSummary = string.IsNullOrWhiteSpace(publicSummary) ? null : publicSummary.Trim();
        vacancy.PublicBenefits = string.IsNullOrWhiteSpace(publicBenefits) ? null : publicBenefits.Trim();
        vacancy.ShowSalaryOnCareerPage = showSalaryOnCareerPage;
        vacancy.UpdatedAt = DateTimeOffset.UtcNow;
        var actorId = long.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var uid) ? uid : (long?)null;
        vacancy.UpdatedBy = actorId;

        audit?.Record("JobVacancy", AuditAction.Update, vacancy.Id,
            $"Updated career details for vacancy '{vacancy.Title}'.",
            new { vacancy.Id, vacancy.PublicSlug, ShowSalary = showSalaryOnCareerPage });

        await db.SaveChangesAsync(ct);
        if (outputCacheStore != null)
        {
            await outputCacheStore.EvictByTagAsync("careers-cache", ct);
        }
        Message = $"Career details updated for '{vacancy.Title}'.";
        return RedirectToPage(new { roleDashboard = Definition.Slug, Tab, Filter, Search });
    }
}
