using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class CareerPortalService(
    HrmsDbContext db,
    RecruitmentService recruitmentService,
    ICompanyTimeService timeService)
{
    public async Task<(IReadOnlyList<PublicCareerJobView> Jobs, int TotalCount,
        IReadOnlyList<PublicCareerFilterOption> Companies,
        IReadOnlyList<PublicCareerFilterOption> Departments,
        IReadOnlyList<PublicCareerFilterOption> Locations,
        IReadOnlyList<PublicCareerFilterOption> EmploymentTypes,
        CompanyCareerSettings? CurrentCompanySettings)>
        GetPublicJobsAsync(
            string? companySlug,
            string? department,
            string? location,
            string? employmentType,
            string? search,
            int page,
            int pageSize,
            CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        CompanyCareerSettings? currentCompany = null;
        if (!string.IsNullOrWhiteSpace(companySlug))
        {
            var normalizedCompanySlug = CareerSlugHelper.ToSlug(companySlug);
            currentCompany = await db.CompanyCareerSettings.AsNoTracking()
                .SingleOrDefaultAsync(c => c.PublicSlug == normalizedCompanySlug && c.IsEnabled && c.DeletedAt == null, ct);

            if (currentCompany == null)
            {
                // Specified company does not exist or has career page disabled
                return ([], 0, [], [], [], [], null);
            }
        }

        var today = await timeService.GetTodayForCompanyAsync(currentCompany?.CompanyId ?? 0, ct);

        var platformId = await db.ReferenceValues.AsNoTracking()
            .Where(r => r.ReferenceType.TypeCode == "JOB_PLATFORM" && r.ValueCode == "COMPANY_SITE" && r.IsActive && r.DeletedAt == null)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(ct);

        var baseQuery = from v in db.Set<JobVacancy>().AsNoTracking()
                        join c in db.Companies.AsNoTracking() on v.CompanyId equals c.Id
                        join s in db.CompanyCareerSettings.AsNoTracking() on c.Id equals s.CompanyId
                        join pos in db.Positions.AsNoTracking() on v.PositionId equals pos.Id into poss
                        from pos in poss.DefaultIfEmpty()
                        join d in db.Departments.AsNoTracking() on pos.DepartmentId equals d.Id into depts
                        from d in depts.DefaultIfEmpty()
                        join site in db.BranchSites.AsNoTracking() on v.BranchId equals site.Id into sites
                        from site in sites.DefaultIfEmpty()
                        join emp in db.ReferenceValues.AsNoTracking() on v.EmploymentTypeId equals emp.Id into emps
                        from emp in emps.DefaultIfEmpty()
                        join vst in db.ReferenceValues.AsNoTracking() on v.StatusId equals vst.Id
                        join req in db.Set<JobRequisition>().AsNoTracking() on v.RequisitionId equals req.Id into reqs
                        from req in reqs.DefaultIfEmpty()
                        join post in db.Set<JobPosting>().AsNoTracking() on v.Id equals post.VacancyId
                        where v.DeletedAt == null && v.ArchivedAt == null && v.IsActive
                            && c.IsActive && c.DeletedAt == null
                            && s.IsEnabled && s.DeletedAt == null
                            && (v.PublicSlug != null && v.PublicSlug != "")
                            && vst.ValueCode == "OPEN"
                            && (v.RequisitionId == null || (req != null && req.DeletedAt == null && db.ReferenceValues.Any(rst => rst.Id == req.StatusId && (rst.ValueCode == "APPROVED" || rst.ValueCode == "FULFILLED"))))
                            && post.PlatformId == platformId
                            && post.Status == "ACTIVE" && post.DeletedAt == null
                            && (post.ExpiryDate == null || post.ExpiryDate >= today)
                            && v.OpeningDate <= today && (v.ClosingDate == null || v.ClosingDate >= today)
                            && v.Openings > 0
                        select new RawPublicVacancyRow
                        {
                            VacancyId = v.Id,
                            CompanyId = c.Id,
                            CompanyName = c.CompanyName,
                            CompanyLogoUrl = c.LogoUrl,
                            CompanySlug = s.PublicSlug,
                            AccentColour = s.AccentColour,
                            ContactEmail = s.ContactEmail,
                            PrivacyNoticeUrl = s.PrivacyNoticeUrl,
                            JobSlug = v.PublicSlug!,
                            Title = v.Title,
                            DepartmentName = d != null ? d.DepartmentName : "General",
                            SiteName = site != null ? site.SiteName : null,
                            EmploymentTypeName = emp != null ? emp.ValueName : null,
                            PublicSummary = v.PublicSummary,
                            Description = v.Description,
                            Requirements = v.Requirements,
                            PublicBenefits = v.PublicBenefits,
                            OpeningDate = v.OpeningDate,
                            ClosingDate = v.ClosingDate,
                            Openings = v.Openings,
                            SalaryMinimum = v.SalaryMinimum,
                            SalaryMaximum = v.SalaryMaximum,
                            ShowSalaryOnCareerPage = v.ShowSalaryOnCareerPage,
                            PostedDate = post.PostedDate
                        };

        if (currentCompany != null)
        {
            baseQuery = baseQuery.Where(x => x.CompanyId == currentCompany.CompanyId);
        }

        var rawList = await baseQuery.ToListAsync(ct);

        // Deduplicate in case a vacancy has multiple active postings
        var deduplicated = rawList
            .GroupBy(x => x.VacancyId)
            .Select(g => g.OrderByDescending(x => x.PostedDate).First())
            .ToList();

        // Batch-fetch reserved count (HIRED / OFFER) for matching vacancies
        Dictionary<long, int> reservedCounts = [];
        if (deduplicated.Count > 0)
        {
            var vacancyIds = deduplicated.Select(x => x.VacancyId).Distinct().ToList();
            var counts = await db.Set<JobApplication>().AsNoTracking()
                .Where(a => vacancyIds.Contains(a.VacancyId) && a.DeletedAt == null
                    && db.ReferenceValues.Any(st => st.Id == a.StatusId && (st.ValueCode == "HIRED" || st.ValueCode == "OFFER")))
                .GroupBy(a => a.VacancyId)
                .Select(g => new { VacancyId = g.Key, Count = g.Count() })
                .ToListAsync(ct);

            reservedCounts = counts.ToDictionary(c => c.VacancyId, c => c.Count);
        }

        // Filter out exhausted vacancies
        var allEligible = deduplicated
            .Where(x => reservedCounts.GetValueOrDefault(x.VacancyId, 0) < x.Openings)
            .ToList();

        // Facets calculation before user-selected text/facet filters
        var companiesFacet = allEligible
            .GroupBy(x => new { x.CompanySlug, x.CompanyName })
            .Select(g => new PublicCareerFilterOption(g.Key.CompanySlug, g.Key.CompanyName, g.Count()))
            .OrderBy(x => x.Name)
            .ToList();

        var departmentsFacet = allEligible
            .GroupBy(x => x.DepartmentName)
            .Select(g => new PublicCareerFilterOption(g.Key, g.Key, g.Count()))
            .OrderBy(x => x.Name)
            .ToList();

        var locationsFacet = allEligible
            .Where(x => !string.IsNullOrWhiteSpace(x.SiteName))
            .GroupBy(x => x.SiteName!)
            .Select(g => new PublicCareerFilterOption(g.Key, g.Key, g.Count()))
            .OrderBy(x => x.Name)
            .ToList();

        var employmentTypesFacet = allEligible
            .Where(x => !string.IsNullOrWhiteSpace(x.EmploymentTypeName))
            .GroupBy(x => x.EmploymentTypeName!)
            .Select(g => new PublicCareerFilterOption(g.Key, g.Key, g.Count()))
            .OrderBy(x => x.Name)
            .ToList();

        // Apply facet/search filters
        var filtered = allEligible.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(department))
        {
            var depTrim = department.Trim();
            filtered = filtered.Where(x => string.Equals(x.DepartmentName, depTrim, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(location))
        {
            var locTrim = location.Trim();
            filtered = filtered.Where(x => string.Equals(x.SiteName, locTrim, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(employmentType))
        {
            var empTrim = employmentType.Trim();
            filtered = filtered.Where(x => string.Equals(x.EmploymentTypeName, empTrim, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            filtered = filtered.Where(x =>
                x.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(x.PublicSummary) && x.PublicSummary.Contains(term, StringComparison.OrdinalIgnoreCase))
                || x.DepartmentName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var filteredList = filtered
            .OrderByDescending(x => x.PostedDate)
            .ThenByDescending(x => x.VacancyId)
            .ToList();

        var totalCount = filteredList.Count;

        var items = filteredList
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        var jobs = items.Select(x => new PublicCareerJobView(
            CompanySlug: x.CompanySlug,
            CompanyName: x.CompanyName,
            CompanyLogoUrl: x.CompanyLogoUrl,
            JobSlug: x.JobSlug,
            Title: x.Title,
            Department: x.DepartmentName,
            BranchOrSite: x.SiteName,
            EmploymentType: x.EmploymentTypeName,
            PublicSummary: x.PublicSummary,
            Description: x.Description,
            Requirements: x.Requirements,
            Benefits: x.PublicBenefits,
            OpeningDate: x.OpeningDate,
            ClosingDate: x.ClosingDate,
            Openings: x.Openings,
            SalaryMinimum: x.ShowSalaryOnCareerPage ? x.SalaryMinimum : null,
            SalaryMaximum: x.ShowSalaryOnCareerPage ? x.SalaryMaximum : null,
            ShowSalary: x.ShowSalaryOnCareerPage,
            AccentColour: x.AccentColour ?? "#0f766e",
            ContactEmail: x.ContactEmail,
            PrivacyNoticeUrl: x.PrivacyNoticeUrl,
            PostedDate: new DateTimeOffset(x.PostedDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
        )).ToList();

        return (jobs, totalCount, companiesFacet, departmentsFacet, locationsFacet, employmentTypesFacet, currentCompany);
    }

    public async Task<(PublicCareerJobView? Job, bool WasEverPublished)> GetPublicJobDetailAsync(
        string companySlug,
        string jobSlug,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(companySlug) || string.IsNullOrWhiteSpace(jobSlug))
            return (null, false);

        var normalizedCompany = CareerSlugHelper.ToSlug(companySlug);
        var normalizedJob = CareerSlugHelper.ToSlug(jobSlug);

        var companySettings = await db.CompanyCareerSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.PublicSlug == normalizedCompany && s.DeletedAt == null, ct);

        if (companySettings == null || !companySettings.IsEnabled)
            return (null, false);

        var vacancy = await (
            from v in db.Set<JobVacancy>().AsNoTracking()
            where v.CompanyId == companySettings.CompanyId
               && v.PublicSlug == normalizedJob
               && v.DeletedAt == null
            select v
        ).SingleOrDefaultAsync(ct);

        if (vacancy == null)
            return (null, false);

        var platformId = await db.ReferenceValues.AsNoTracking()
            .Where(r => r.ReferenceType.TypeCode == "JOB_PLATFORM" && r.ValueCode == "COMPANY_SITE" && r.IsActive && r.DeletedAt == null)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(ct);

        var wasEverPublished = await db.Set<JobPosting>().AsNoTracking()
            .AnyAsync(p => p.VacancyId == vacancy.Id && p.PlatformId == platformId && p.DeletedAt == null, ct);

        var today = await timeService.GetTodayForCompanyAsync(companySettings.CompanyId, ct);

        var activePosting = await db.Set<JobPosting>().AsNoTracking()
            .Where(p => p.VacancyId == vacancy.Id && p.PlatformId == platformId && p.Status == "ACTIVE" && p.DeletedAt == null
                     && (p.ExpiryDate == null || p.ExpiryDate.Value >= today))
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(ct);

        var vacancyStatus = await db.ReferenceValues.AsNoTracking()
            .Where(r => r.Id == vacancy.StatusId)
            .Select(r => r.ValueCode)
            .FirstOrDefaultAsync(ct);

        string? reqStatus = null;
        if (vacancy.RequisitionId.HasValue)
        {
            reqStatus = await (
                from r in db.Set<JobRequisition>().AsNoTracking()
                join st in db.ReferenceValues.AsNoTracking() on r.StatusId equals st.Id
                where r.Id == vacancy.RequisitionId.Value && r.DeletedAt == null
                select st.ValueCode
            ).FirstOrDefaultAsync(ct);
        }

        var reservedCount = await db.Set<JobApplication>().AsNoTracking()
            .CountAsync(a => a.VacancyId == vacancy.Id && a.DeletedAt == null
                && db.ReferenceValues.Any(st => st.Id == a.StatusId && (st.ValueCode == "HIRED" || st.ValueCode == "OFFER")), ct);

        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == companySettings.CompanyId, ct);

        var isVisible = RecruitmentRules.IsPubliclyVisible(
            isCompanyActive: company?.IsActive == true && company.DeletedAt == null,
            isCompanyCareerEnabled: companySettings.IsEnabled,
            isVacancyActive: vacancy.IsActive,
            vacancyStatusCode: vacancyStatus ?? "",
            isArchived: vacancy.ArchivedAt != null,
            openingDate: vacancy.OpeningDate,
            closingDate: vacancy.ClosingDate,
            openings: vacancy.Openings,
            reservedOpenings: reservedCount,
            requisitionStatusCode: reqStatus,
            hasActiveCompanySitePosting: activePosting != null,
            postingExpiryDate: activePosting?.ExpiryDate,
            today: today,
            publicSlug: vacancy.PublicSlug);

        if (!isVisible)
        {
            // If it was ever published, return WasEverPublished = true so caller can emit 410 Gone.
            return (null, wasEverPublished);
        }

        var posInfo = await (
            from pos in db.Positions.AsNoTracking()
            join d in db.Departments.AsNoTracking() on pos.DepartmentId equals d.Id into depts
            from d in depts.DefaultIfEmpty()
            where pos.Id == vacancy.PositionId
            select new { DepartmentName = d != null ? d.DepartmentName : "General" }
        ).FirstOrDefaultAsync(ct);

        string? siteName = null;
        if (vacancy.BranchId.HasValue)
        {
            siteName = await db.BranchSites.AsNoTracking()
                .Where(b => b.Id == vacancy.BranchId.Value && b.IsActive && b.DeletedAt == null)
                .Select(b => b.SiteName)
                .FirstOrDefaultAsync(ct);
        }

        string? employmentType = null;
        if (vacancy.EmploymentTypeId.HasValue)
        {
            employmentType = await db.ReferenceValues.AsNoTracking()
                .Where(r => r.Id == vacancy.EmploymentTypeId.Value && r.IsActive && r.DeletedAt == null)
                .Select(r => r.ValueName)
                .FirstOrDefaultAsync(ct);
        }

        var postedDate = activePosting != null
            ? new DateTimeOffset(activePosting.PostedDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero)
            : DateTimeOffset.UtcNow;

        var jobView = new PublicCareerJobView(
            CompanySlug: companySettings.PublicSlug,
            CompanyName: company?.CompanyName ?? "Company",
            CompanyLogoUrl: company?.LogoUrl,
            JobSlug: vacancy.PublicSlug!,
            Title: vacancy.Title,
            Department: posInfo?.DepartmentName ?? "General",
            BranchOrSite: siteName,
            EmploymentType: employmentType,
            PublicSummary: vacancy.PublicSummary,
            Description: vacancy.Description,
            Requirements: vacancy.Requirements,
            Benefits: vacancy.PublicBenefits,
            OpeningDate: vacancy.OpeningDate,
            ClosingDate: vacancy.ClosingDate,
            Openings: vacancy.Openings,
            SalaryMinimum: vacancy.ShowSalaryOnCareerPage ? vacancy.SalaryMinimum : null,
            SalaryMaximum: vacancy.ShowSalaryOnCareerPage ? vacancy.SalaryMaximum : null,
            ShowSalary: vacancy.ShowSalaryOnCareerPage,
            AccentColour: companySettings.AccentColour,
            ContactEmail: companySettings.ContactEmail,
            PrivacyNoticeUrl: companySettings.PrivacyNoticeUrl,
            PostedDate: postedDate
        );

        return (jobView, true);
    }

    public async Task<string?> CreateApplyRedirectTokenAsync(
        string companySlug,
        string jobSlug,
        IDataProtectionProvider protection,
        CancellationToken ct)
    {
        var (job, _) = await GetPublicJobDetailAsync(companySlug, jobSlug, ct);
        if (job == null) return null;

        var vacancy = await db.Set<JobVacancy>().AsNoTracking()
            .SingleOrDefaultAsync(v => v.PublicSlug == job.JobSlug && v.DeletedAt == null, ct);

        if (vacancy == null) return null;

        return await recruitmentService.CreatePublicCareerApplyTokenAsync(vacancy.CompanyId, vacancy.Id, protection, ct);
    }

    public async Task<IReadOnlyList<(string CompanySlug, string JobSlug, DateTimeOffset LastModified)>> GetAllPublicJobUrlsAsync(CancellationToken ct)
    {
        var platformId = await db.ReferenceValues.AsNoTracking()
            .Where(r => r.ReferenceType.TypeCode == "JOB_PLATFORM" && r.ValueCode == "COMPANY_SITE" && r.IsActive && r.DeletedAt == null)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var items = await (
            from v in db.Set<JobVacancy>().AsNoTracking()
            join c in db.Companies.AsNoTracking() on v.CompanyId equals c.Id
            join s in db.CompanyCareerSettings.AsNoTracking() on c.Id equals s.CompanyId
            join vst in db.ReferenceValues.AsNoTracking() on v.StatusId equals vst.Id
            join post in db.Set<JobPosting>().AsNoTracking() on v.Id equals post.VacancyId
            where v.DeletedAt == null && v.ArchivedAt == null && v.IsActive
               && c.IsActive && c.DeletedAt == null
               && s.IsEnabled && s.DeletedAt == null
               && (v.PublicSlug != null && v.PublicSlug != "")
               && vst.ValueCode == "OPEN"
               && post.PlatformId == platformId
               && post.Status == "ACTIVE" && post.DeletedAt == null
               && (post.ExpiryDate == null || post.ExpiryDate >= today)
               && v.OpeningDate <= today && (v.ClosingDate == null || v.ClosingDate >= today)
               && v.Openings > 0
            select new
            {
                CompanySlug = s.PublicSlug,
                JobSlug = v.PublicSlug!,
                LastModified = v.UpdatedAt ?? v.CreatedAt
            }
        ).ToListAsync(ct);

        return items.Select(x => (x.CompanySlug, x.JobSlug, x.LastModified)).ToList();
    }

    private sealed class RawPublicVacancyRow
    {
        public long VacancyId { get; set; }
        public long CompanyId { get; set; }
        public string CompanyName { get; set; } = "";
        public string? CompanyLogoUrl { get; set; }
        public string CompanySlug { get; set; } = "";
        public string? AccentColour { get; set; }
        public string? ContactEmail { get; set; }
        public string? PrivacyNoticeUrl { get; set; }
        public string JobSlug { get; set; } = "";
        public string Title { get; set; } = "";
        public string DepartmentName { get; set; } = "General";
        public string? SiteName { get; set; }
        public string? EmploymentTypeName { get; set; }
        public string? PublicSummary { get; set; }
        public string? Description { get; set; }
        public string? Requirements { get; set; }
        public string? PublicBenefits { get; set; }
        public DateOnly OpeningDate { get; set; }
        public DateOnly? ClosingDate { get; set; }
        public int Openings { get; set; }
        public decimal? SalaryMinimum { get; set; }
        public decimal? SalaryMaximum { get; set; }
        public bool ShowSalaryOnCareerPage { get; set; }
        public DateOnly PostedDate { get; set; }
    }
}

