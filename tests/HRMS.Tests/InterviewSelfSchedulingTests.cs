using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed class InterviewSelfSchedulingTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 3800000;
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();

    private sealed record Scenario(long Company, long Hr, long Interviewer, long Position, long Vacancy, long Application, Dictionary<string, long> Ref);

    private sealed class Navigation(bool isSystem = false) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];
        public bool IsSystemRoleCode(string? code) => code is "SYSTEM_DEVELOPER" or "SUPER_ADMIN";
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(isSystem || user.IsInRole("SYSTEM_DEVELOPER") || user.IsInRole("SUPER_ADMIN"));
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default) =>
            Task.FromResult<ModuleAccess?>(new(1, "TEST", "Test", slug!, "Recruitment", true, true, false, true, false, true, "COMPANY"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class HostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedHttpContext : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }

    private (RecruitmentService Service, RecruitmentMessaging Messaging) Services(HrmsDbContext db, Scenario s, long actor)
    {
        var http = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(ClaimTypes.NameIdentifier, actor.ToString()),
                    new Claim(CompanyClaims.CompanyId, s.Company.ToString()),
                    new Claim(ClaimTypes.Role, "HR_MANAGER")
                ], "test"))
            }
        };
        var company = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var clock = new CompanyTimeService(db, company);
        var nav = new Navigation();
        var lifecycle = new EmployeeLifecycleService(db, audit, http, company, new SystemParameterService(db, company));
        var security = new RecruitmentSecurity(db, nav, http, company, new CompanyContextService(db));
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Recruitment:PublicBaseUrl"] = "https://hrms.invalid.test" }).Build());
        var personal = PersonalDataProtector.CreateForStandaloneVerifier(protection, new HostEnvironment());
        var messaging = new RecruitmentMessaging(db, protection, settings,templates:EmailTemplateTestSetup.Renderer(db));
        var service = new RecruitmentService(db, lifecycle, audit, personal, null!, security, messaging, settings, clock);
        return (service, messaging);
    }

    private async Task<Scenario> Seed(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref seed, 100);
        var now = DateTimeOffset.UtcNow;
        db.Companies.Add(new() { Id = id, CompanyCode = "SS" + id, CompanyName = "SelfSchedule Co", IsActive = true, Timezone = "Asia/Kuala_Lumpur" });
        db.Departments.Add(new() { Id = id, CompanyId = id, DepartmentCode = "TECH", DepartmentName = "Technology", IsActive = true });
        db.Positions.Add(new() { Id = id, CompanyId = id, DepartmentId = id, PositionCode = "DEV", PositionTitle = "Senior Engineer", IsActive = true });

        foreach (var actor in new[] { id, id + 1 })
        {
            db.Employees.Add(new() { Id = actor, CompanyId = id, FullName = "Interviewer " + actor, EmployeeNo = "EMP" + actor, IsActive = true });
            db.Users.Add(new() { Id = actor, EmployeeId = actor, Email = "interviewer" + actor + "@invalid.test", PasswordHash = "unused", IsActive = true, CreatedAt = now });
        }

        var references = new Dictionary<string, long>();
        foreach (var (type, codes) in new Dictionary<string, string[]>
        {
            ["APPLICATION_STATUS"] = ["READY_FOR_INTERVIEW", "INTERVIEW", "OFFER", "REJECTED"],
            ["INTERVIEW_STATUS"] = ["PENDING_SLOT_SELECTION", "SCHEDULED", "RESCHEDULED", "COMPLETED", "CANCELLED", "NO_SHOW"],
            ["INTERVIEW_RECOMMENDATION"] = ["HIRE", "NO_HIRE"],
            ["VACANCY_STATUS"] = ["OPEN"]
        })
        {
            var referenceType = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == type);
            if (referenceType == null) { referenceType = new() { TypeCode = type, Name = type, IsActive = true }; db.Add(referenceType); await db.SaveChangesAsync(); }
            foreach (var code in codes)
            {
                var value = await db.ReferenceValues.SingleOrDefaultAsync(r => r.ReferenceTypeId == referenceType.Id && r.ValueCode == code && r.CompanyId == null);
                if (value == null) { value = new() { ReferenceTypeId = referenceType.Id, ValueCode = code, ValueName = code, IsActive = true }; db.Add(value); await db.SaveChangesAsync(); }
                references[type + ":" + code] = value.Id;
            }
        }

        var vacancy = new JobVacancy { CompanyId = id, PositionId = id, VacancyCode = "VAC-SS" + id, Title = "Senior Engineer Vacancy", IsActive = true, Openings = 1, StatusId = references["VACANCY_STATUS:OPEN"], RecruiterUserId = id };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var application = new JobApplication { AppliedCompanyId = id, AppliedPositionId = id, VacancyId = vacancy.Id, ApplicationNo = "APP-SS" + id, StatusId = references["APPLICATION_STATUS:READY_FOR_INTERVIEW"], ApplicationDate = now };
        db.Add(application);
        await db.SaveChangesAsync();

        db.Add(new ApplicantPersonalDetail { ApplicationId = application.Id, FullName = "Alex Candidate", PersonalEmail = "alex" + id + "@invalid.test", MobileNo = "011223344" });
        await db.SaveChangesAsync();

        return new(id, id, id + 1, id, vacancy.Id, application.Id, references);
    }

    [Fact]
    public async Task Token_generation_and_validation_enforces_cryptographic_integrity_and_purpose()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var services = Services(db, s, s.Hr);

        var interview = new ApplicationInterview
        {
            ApplicationId = s.Application,
            RoundNo = 1,
            StatusId = s.Ref["INTERVIEW_STATUS:PENDING_SLOT_SELECTION"],
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(2),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(2).AddMinutes(30),
            InterviewMode = "VIRTUAL",
            InterviewerEmployeeId = s.Interviewer
        };
        db.Add(interview);
        await db.SaveChangesAsync();

        var token = await services.Service.CreateInterviewBookingTokenAsync(interview.Id, protection, default);
        Assert.NotEmpty(token);

        var payload = RecruitmentService.ReadInterviewBookingToken(token, protection);
        Assert.NotNull(payload);
        Assert.Equal(interview.Id, payload.InterviewId);
        Assert.Equal(s.Company, payload.CompanyId);
        Assert.Equal(s.Application, payload.ApplicationId);

        // Tampered token must fail to validate
        var tampered = token.Substring(0, token.Length - 4) + "XXXX";
        Assert.Null(RecruitmentService.ReadInterviewBookingToken(tampered, protection));
    }

    [Fact]
    public async Task Availability_is_partitioned_into_30min_slots_and_prevents_double_booking()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var interviewerServices = Services(db, s, s.Interviewer);
        var hrServices = Services(db, s, s.Hr);

        // 1. Declare availability from 10:00 to 12:00 tomorrow (4 30-minute slots: 10:00, 10:30, 11:00, 11:30)
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        var availId = await interviewerServices.Service.SaveInterviewerAvailabilityAsync(new InterviewerAvailabilityInput
        {
            Date = tomorrow,
            StartTime = new TimeOnly(10, 0),
            EndTime = new TimeOnly(12, 0),
            IsRecurring = false
        }, default);
        Assert.True(availId > 0);

        // 2. Create interview awaiting slot selection
        var interview = new ApplicationInterview
        {
            ApplicationId = s.Application,
            RoundNo = 1,
            StatusId = s.Ref["INTERVIEW_STATUS:PENDING_SLOT_SELECTION"],
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(5),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(5).AddMinutes(30),
            InterviewMode = "VIRTUAL",
            InterviewerEmployeeId = s.Interviewer
        };
        db.Add(interview);
        await db.SaveChangesAsync();

        db.Add(new ApplicationInterviewer { InterviewId = interview.Id, InterviewerEmployeeId = s.Interviewer, IsLeadInterviewer = true });
        await db.SaveChangesAsync();

        var token = await hrServices.Service.CreateInterviewBookingTokenAsync(interview.Id, protection, default);

        // 3. Candidate views booking portal
        var view = await hrServices.Service.GetCandidateBookingViewAsync(token, protection, default);
        Assert.Equal("Alex Candidate", view.CandidateName);
        Assert.Equal("PENDING_SLOT_SELECTION", view.Status);
        Assert.NotEmpty(view.AvailableDateGroups);

        var dateGroup = view.AvailableDateGroups.Single(g => g.Date == tomorrow);
        Assert.Equal(4, dateGroup.Slots.Count); // 10:00, 10:30, 11:00, 11:30

        // 4. Candidate books slot at 10:30
        var bookedView = await hrServices.Service.BookInterviewSlotAsync(token, tomorrow, new TimeOnly(10, 30), "192.168.1.100", protection, default);
        Assert.Equal("SCHEDULED", bookedView.Status);
        Assert.NotNull(bookedView.SlotBookedAt);

        // Verify database row
        var updatedInterview = await db.Set<ApplicationInterview>().SingleAsync(i => i.Id == interview.Id);
        Assert.Equal("192.168.1.100", updatedInterview.CandidateIpAddress);
        Assert.NotNull(updatedInterview.SlotBookedAt);
        Assert.Equal(s.Ref["INTERVIEW_STATUS:SCHEDULED"], updatedInterview.StatusId);

        // 5. Check interviewer slots: 10:30 slot must now be marked IsBooked == true
        var interviewerSlots = await interviewerServices.Service.GetInterviewerSlotsAsync(s.Interviewer, tomorrow, tomorrow, default);
        Assert.Equal(4, interviewerSlots.Count);
        var bookedSlot = interviewerSlots.Single(s => s.StartTime == new TimeOnly(10, 30));
        Assert.True(bookedSlot.IsBooked);
        Assert.Equal("Alex Candidate", bookedSlot.CandidateName);

        // 6. Double booking prevention: create a 2nd application and interview for the same interviewer
        var app2 = new JobApplication { AppliedCompanyId = s.Company, AppliedPositionId = s.Position, VacancyId = s.Vacancy, ApplicationNo = "APP2-" + s.Company, StatusId = s.Ref["APPLICATION_STATUS:READY_FOR_INTERVIEW"], ApplicationDate = DateTimeOffset.UtcNow };
        db.Add(app2);
        await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail { ApplicationId = app2.Id, FullName = "Jordan Candidate", PersonalEmail = "jordan@invalid.test" });
        var interview2 = new ApplicationInterview { ApplicationId = app2.Id, RoundNo = 1, StatusId = s.Ref["INTERVIEW_STATUS:PENDING_SLOT_SELECTION"], ScheduledStart = DateTimeOffset.UtcNow.AddDays(6), ScheduledEnd = DateTimeOffset.UtcNow.AddDays(6).AddMinutes(30), InterviewMode = "VIRTUAL", InterviewerEmployeeId = s.Interviewer };
        db.Add(interview2);
        await db.SaveChangesAsync();

        var token2 = await hrServices.Service.CreateInterviewBookingTokenAsync(interview2.Id, protection, default);

        // Attempting to book the already booked slot (10:30) must throw EmployeeRuleException
        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() =>
            hrServices.Service.BookInterviewSlotAsync(token2, tomorrow, new TimeOnly(10, 30), "192.168.1.101", protection, default));
        Assert.Contains("no longer available", ex.Message, StringComparison.OrdinalIgnoreCase);

        // 7. Deletion guard: Cannot delete availability block with a booked interview
        var deleteEx = await Assert.ThrowsAsync<EmployeeRuleException>(() =>
            interviewerServices.Service.DeleteInterviewerAvailabilityAsync(availId, default));
        Assert.Contains("Cannot delete availability that contains a booked interview", deleteEx.Message);
    }

    [Fact]
    public async Task MonthlyCalendar_ComputesPaddedGrid_CustomSlotDurations_AndDeduplicatesBookedInterviews()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var services = Services(db, s, s.Interviewer);

        var oct15 = new DateOnly(2030, 10, 15);
        await services.Service.SaveInterviewerAvailabilityAsync(new InterviewerAvailabilityInput
        {
            Date = oct15,
            StartTime = new TimeOnly(14, 0),
            EndTime = new TimeOnly(16, 0),
            SlotDurationMinutes = 30,
            IsRecurring = false
        }, default);

        // Also declare a 60-minute slot block on Oct 16 (14:00 to 16:00 -> 2 slots of 60m)
        var oct16 = new DateOnly(2030, 10, 16);
        await services.Service.SaveInterviewerAvailabilityAsync(new InterviewerAvailabilityInput
        {
            Date = oct16,
            StartTime = new TimeOnly(14, 0),
            EndTime = new TimeOnly(16, 0),
            SlotDurationMinutes = 60,
            IsRecurring = false
        }, default);

        // Schedule a 1-hour interview on Oct 15 from 14:00 to 15:00 (+08:00) over the 30-min availability block
        var startOct15 = new DateTimeOffset(2030, 10, 15, 14, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
        var endOct15 = startOct15.AddHours(1);
        db.Add(new ApplicationInterview
        {
            ApplicationId = s.Application,
            RoundNo = 1,
            StatusId = s.Ref["INTERVIEW_STATUS:SCHEDULED"],
            ScheduledStart = startOct15,
            ScheduledEnd = endOct15,
            InterviewMode = "VIRTUAL",
            InterviewerEmployeeId = s.Interviewer
        });
        await db.SaveChangesAsync();

        var calendar = await services.Service.GetInterviewerMonthlyCalendarAsync(s.Interviewer, 2030, 10, default);

        var oct16Cell = calendar.Days.Single(d => d.Date == oct16);
        Assert.Equal(2, oct16Cell.OpenSlotsCount);
        Assert.All(oct16Cell.Slots, slot => Assert.Equal(60, slot.DurationMinutes));

        // On Oct 15: 14:00-15:00 is 1 booked interview (consuming two 30m slices), leaving two 30m open slots (15:00-15:30, 15:30-16:00)
        var oct15BookedCell = calendar.Days.Single(d => d.Date == oct15);
        Assert.Equal(1, oct15BookedCell.BookedInterviewsCount);
        Assert.Equal(2, oct15BookedCell.OpenSlotsCount);
        Assert.Equal(3, oct15BookedCell.Slots.Count);

        Assert.Equal(2030, calendar.Year);
        Assert.Equal(10, calendar.Month);
        Assert.Equal("October 2030", calendar.MonthName);
        Assert.Equal(2030, calendar.PrevYear);
        Assert.Equal(9, calendar.PrevMonth);
        Assert.Equal(2030, calendar.NextYear);
        Assert.Equal(11, calendar.NextMonth);

        // Days must start on Monday and end on Sunday
        Assert.Equal(DayOfWeek.Monday, calendar.Days.First().Date.DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, calendar.Days.Last().Date.DayOfWeek);
        Assert.True(calendar.Days.Count % 7 == 0);

        var oct15Cell = calendar.Days.Single(d => d.Date == oct15);
        Assert.True(oct15Cell.IsCurrentMonth);

        var otherMonthCell = calendar.Days.First(d => d.Date.Month != 10);
        Assert.False(otherMonthCell.IsCurrentMonth);
    }

    [Fact]
    public async Task MyInterviews_Gating_RedirectsSystemAccountOrUnlinkedUser_ToRecruitment()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);

        // 1. System Account -> redirects to /Dashboard/Recruitment with section=interviews
        var systemNav = new Navigation(isSystem: true);
        var systemHttp = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(ClaimTypes.NameIdentifier, s.Hr.ToString()),
                    new Claim(CompanyClaims.CompanyId, s.Company.ToString()),
                    new Claim(ClaimTypes.Role, "SYSTEM_DEVELOPER")
                ], "test"))
            }
        };
        var systemCompany = new CurrentCompanyContext(systemHttp);
        var companyCtx = new CompanyContextService(db);
        var systemSecurity = new RecruitmentSecurity(db, systemNav, systemHttp, systemCompany, companyCtx);
        var pageModel1 = new HrmsLogin.Pages.Dashboard.MyInterviewsModel(systemNav, systemSecurity)
        {
            PageContext = new Microsoft.AspNetCore.Mvc.RazorPages.PageContext
            {
                HttpContext = systemHttp.HttpContext
            }
        };

        var result1 = await pageModel1.OnGetAsync(null, default);
        var redirect1 = Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectToPageResult>(result1);
        Assert.Equal("/Dashboard/Recruitment", redirect1.PageName);
        Assert.Equal("interviews", redirect1.RouteValues?["section"]);

        // 2. Regular employee with linked EmployeeId -> redirects to /Dashboard/Interviews with Mine=true
        var employeeNav = new Navigation(isSystem: false);
        var employeeHttp = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([
                    new Claim(ClaimTypes.NameIdentifier, s.Interviewer.ToString()),
                    new Claim(CompanyClaims.CompanyId, s.Company.ToString()),
                    new Claim(ClaimTypes.Role, "EMPLOYEE"),
                    new Claim("employee_id", s.Interviewer.ToString())
                ], "test"))
            }
        };
        var employeeCompany = new CurrentCompanyContext(employeeHttp);
        var employeeSecurity = new RecruitmentSecurity(db, employeeNav, employeeHttp, employeeCompany, companyCtx);
        var pageModel2 = new HrmsLogin.Pages.Dashboard.MyInterviewsModel(employeeNav, employeeSecurity)
        {
            PageContext = new Microsoft.AspNetCore.Mvc.RazorPages.PageContext
            {
                HttpContext = employeeHttp.HttpContext
            }
        };

        var result2 = await pageModel2.OnGetAsync("employee", default);
        var redirect2 = Assert.IsType<Microsoft.AspNetCore.Mvc.RedirectToPageResult>(result2);
        Assert.Equal("/Dashboard/Interviews", redirect2.PageName);
        Assert.Equal(true, redirect2.RouteValues?["Mine"]);
    }

    [Fact]
    public async Task Today_upcoming_slots_are_visible_and_bookable_in_candidate_portal()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var interviewerServices = Services(db, s, s.Interviewer);
        var hrServices = Services(db, s, s.Hr);

        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kuala_Lumpur");
        var nowLocal = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
        var today = DateOnly.FromDateTime(nowLocal.DateTime);

        var startLocal = TimeOnly.FromTimeSpan(nowLocal.AddMinutes(15).TimeOfDay);
        var endLocal = startLocal.AddMinutes(60);
        if (endLocal > startLocal)
        {
            await interviewerServices.Service.SaveInterviewerAvailabilityAsync(new InterviewerAvailabilityInput
            {
                Date = today,
                StartTime = startLocal,
                EndTime = endLocal,
                IsRecurring = false
            }, default);

            var interview = new ApplicationInterview
            {
                ApplicationId = s.Application,
                RoundNo = 1,
                StatusId = s.Ref["INTERVIEW_STATUS:PENDING_SLOT_SELECTION"],
                ScheduledStart = DateTimeOffset.UtcNow.AddDays(5),
                ScheduledEnd = DateTimeOffset.UtcNow.AddDays(5).AddMinutes(30),
                InterviewMode = "VIRTUAL",
                InterviewerEmployeeId = s.Interviewer
            };
            db.Add(interview);
            await db.SaveChangesAsync();
            db.Add(new ApplicationInterviewer { InterviewId = interview.Id, InterviewerEmployeeId = s.Interviewer, IsLeadInterviewer = true });
            await db.SaveChangesAsync();

            var token = await hrServices.Service.CreateInterviewBookingTokenAsync(interview.Id, protection, default);
            var view = await hrServices.Service.GetCandidateBookingViewAsync(token, protection, default);

            var todayGroup = view.AvailableDateGroups.FirstOrDefault(g => g.Date == today);
            Assert.NotNull(todayGroup);
            Assert.NotEmpty(todayGroup.Slots);

            // Candidate books today's slot
            var firstSlot = todayGroup.Slots[0];
            var bookedView = await hrServices.Service.BookInterviewSlotAsync(token, today, firstSlot.StartTime, "127.0.0.1", protection, default);
            Assert.Equal("SCHEDULED", bookedView.Status);
        }
    }

    [Fact]
    public async Task Manual_schedule_from_pending_slot_selection_transitions_to_scheduled_and_queues_email()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var hrServices = Services(db, s, s.Hr);

        var interview = new ApplicationInterview
        {
            ApplicationId = s.Application,
            RoundNo = 1,
            StatusId = s.Ref["INTERVIEW_STATUS:PENDING_SLOT_SELECTION"],
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(7),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(7).AddMinutes(30),
            InterviewMode = "VIRTUAL",
            InterviewerEmployeeId = s.Interviewer,
            MeetingUrl = "https://zoom.us/j/123456789"
        };
        db.Add(interview);
        await db.SaveChangesAsync();
        db.Add(new ApplicationInterviewer { InterviewId = interview.Id, InterviewerEmployeeId = s.Interviewer, IsLeadInterviewer = true });
        await db.SaveChangesAsync();

        var round = await db.Set<ApplicationInterview>().SingleAsync(i => i.Id == interview.Id);
        var input = new RecruitmentInput
        {
            Id = interview.Id,
            ApplicationId = s.Application,
            RoundNo = 1,
            RowVersion = Convert.ToBase64String(round.RowVersion),
            Status = "PENDING_SLOT_SELECTION", // Left as pending in form
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(3),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(3).AddMinutes(45),
            InterviewMode = "VIRTUAL",
            MeetingUrl = "https://zoom.us/j/123456789",
            InterviewerIds = [s.Interviewer],
            LeadInterviewerId = s.Interviewer
        };

        var savedId = await hrServices.Service.SaveAsync("interviews", input, default);
        var updated = await db.Set<ApplicationInterview>().SingleAsync(i => i.Id == savedId);
        Assert.Equal(s.Ref["INTERVIEW_STATUS:SCHEDULED"], updated.StatusId);

        // Verify email was queued for candidate
        var emails = await db.Set<RecruitmentEmail>().Where(e => e.ApplicationId == s.Application && e.TemplateCode == "INTERVIEW").ToListAsync();
        Assert.NotEmpty(emails);
    }

    [Fact]
    public async Task Manual_reschedule_updates_status_to_rescheduled_and_queues_reschedule_email()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var hrServices = Services(db, s, s.Hr);

        var interview = new ApplicationInterview
        {
            ApplicationId = s.Application,
            RoundNo = 1,
            StatusId = s.Ref["INTERVIEW_STATUS:SCHEDULED"],
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(3),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(3).AddMinutes(30),
            InterviewMode = "VIRTUAL",
            InterviewerEmployeeId = s.Interviewer,
            MeetingUrl = "https://zoom.us/j/123456789"
        };
        db.Add(interview);
        await db.SaveChangesAsync();
        db.Add(new ApplicationInterviewer { InterviewId = interview.Id, InterviewerEmployeeId = s.Interviewer, IsLeadInterviewer = true });
        await db.SaveChangesAsync();

        var round = await db.Set<ApplicationInterview>().SingleAsync(i => i.Id == interview.Id);
        var input = new RecruitmentInput
        {
            Id = interview.Id,
            ApplicationId = s.Application,
            RoundNo = 1,
            RowVersion = Convert.ToBase64String(round.RowVersion),
            Status = "SCHEDULED", // Kept as scheduled in form, but time changed
            ScheduledStart = DateTimeOffset.UtcNow.AddDays(4),
            ScheduledEnd = DateTimeOffset.UtcNow.AddDays(4).AddMinutes(30),
            InterviewMode = "VIRTUAL",
            MeetingUrl = "https://zoom.us/j/123456789",
            InterviewerIds = [s.Interviewer],
            LeadInterviewerId = s.Interviewer,
            Reason = "" // Left empty to test fallback reason
        };

        var savedId = await hrServices.Service.SaveAsync("interviews", input, default);
        var updated = await db.Set<ApplicationInterview>().SingleAsync(i => i.Id == savedId);
        Assert.Equal(s.Ref["INTERVIEW_STATUS:RESCHEDULED"], updated.StatusId);

        // Verify event was recorded
        var events = await db.Set<InterviewEvent>().Where(e => e.InterviewId == savedId).ToListAsync();
        Assert.Contains(events, e => e.Action == "RESCHEDULED");

        // Verify email was queued
        var emails = await db.Set<RecruitmentEmail>().Where(e => e.ApplicationId == s.Application && e.TemplateCode == "INTERVIEW").ToListAsync();
        Assert.NotEmpty(emails);
    }
}

