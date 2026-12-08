using System.Text;
using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record CandidateInvitationView(string Purpose, string Name, string Vacancy, string Company, RecruitmentInput Input,
    decimal? Salary, DateOnly? StartDate, DateOnly? OfferExpiry, string? EmploymentType, int DocumentCount,
    string? WorkflowStatus = null, string? CorrectionReason = null, DateTimeOffset? LinkExpiresAt = null, int SubmissionVersion = 0,
    RecruitmentInput? ApplicationInput = null, bool IsPreview = false, long CompanyId = 0,
    string? SalaryFrequency = null, int? ProbationMonths = null, DateOnly? ContractEndDate = null,
    string? SpecialTerms = null, string? OfferDocumentHtml = null,
    long? OfferId = null, string? OfferNo = null, bool HasOfferPdf = false, string? OfferPdfFileName = null,
    bool HasSignedOfferPdf = false, string? SignedOfferPdfFileName = null);

public sealed class CandidateSubmitResult
{
    public bool Success { get; init; } = true;
    public string? NextToken { get; init; }
    public static implicit operator bool(CandidateSubmitResult? r) => r?.Success ?? false;
}

public sealed partial class RecruitmentService
{
    private sealed record PublicFillUpPreviewToken(long CompanyId, long FormId, long ApplicationId, long ExpiresAtUnix, long? CreatedByUserId = null);
    private const string PublicFillUpPreviewPurpose = "Recruitment.FillUpPreview.v1";

    public async Task<string> CreateFillUpPreviewTokenAsync(long formId, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct, RecruitmentModuleSlugs.Candidates);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Candidates);
        }
        var form = await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == formId && f.DeletedAt == null
            && db.Set<JobApplication>().Any(a => a.Id == f.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException(Loc.T("Employee fill-up form is unavailable in this company."));
        var expiry = DateTimeOffset.UtcNow.AddDays(1);
        var payload = JsonSerializer.Serialize(new PublicFillUpPreviewToken(Company, form.Id, form.ApplicationId, expiry.ToUnixTimeSeconds(), Actor));
        audit.Record("ApplicantFillUpForm", AuditAction.Create, form.Id, $"Generated fill-up preview token for application #{form.ApplicationId}", new { formId = form.Id, applicationId = form.ApplicationId, companyId = Company, expiresAt = expiry, createdByUserId = Actor });
        return WebEncoders.Base64UrlEncode(protection.CreateProtector(PublicFillUpPreviewPurpose).Protect(Encoding.UTF8.GetBytes(payload)));
    }

    public async Task<string> CreateFillUpPreviewTokenForApplicationAsync(long applicationId, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct, RecruitmentModuleSlugs.Candidates);
            await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Candidates);
        }
        var app = await db.Set<JobApplication>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == applicationId && a.AppliedCompanyId == Company && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("This application is unavailable in this company."));
        var form = await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.ApplicationId == applicationId && f.DeletedAt == null, ct);
        var expiry = DateTimeOffset.UtcNow.AddDays(1);
        var payload = JsonSerializer.Serialize(new PublicFillUpPreviewToken(Company, form?.Id ?? 0, app.Id, expiry.ToUnixTimeSeconds(), Actor));
        audit.Record("JobApplication", AuditAction.Create, app.Id, $"Generated fill-up preview token for application #{app.Id}", new { applicationId = app.Id, companyId = Company, expiresAt = expiry, createdByUserId = Actor });
        return WebEncoders.Base64UrlEncode(protection.CreateProtector(PublicFillUpPreviewPurpose).Protect(Encoding.UTF8.GetBytes(payload)));
    }

    private PublicFillUpPreviewToken? ReadFillUpPreviewToken(string token, IDataProtectionProvider protection)
    {
        try
        {
            var bytes = WebEncoders.Base64UrlDecode(token);
            var json = Encoding.UTF8.GetString(protection.CreateProtector(PublicFillUpPreviewPurpose).Unprotect(bytes));
            var payload = JsonSerializer.Deserialize<PublicFillUpPreviewToken>(json);
            if (payload != null && payload.ExpiresAtUnix >= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                return payload;
        }
        catch
        {
        }
        return null;
    }

    public sealed record InterviewSelfScheduleToken(long CompanyId, long InterviewId, long ApplicationId, long ExpiresAtUnix);
    private const string InterviewSelfSchedulePurpose = "Recruitment.InterviewSelfSchedule.v1";

    public async Task<string> CreateInterviewBookingTokenAsync(long interviewId, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct, RecruitmentModuleSlugs.Interviews);
        }
        var currentCompany = security?.Company ?? Company;
        var interview = await db.Set<ApplicationInterview>().AsNoTracking()
            .SingleOrDefaultAsync(i => i.Id == interviewId && i.DeletedAt == null && i.ArchivedAt == null
                && db.Set<JobApplication>().Any(a => a.Id == i.ApplicationId && a.AppliedCompanyId == currentCompany && a.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException(Loc.T("Interview is unavailable in this company."));
        var expiryDays = settings == null ? 7 : await settings.NumberAsync(currentCompany, "INTERVIEW_SELF_SCHEDULE_EXPIRY_DAYS", 7, 1, 30, ct);
        var expiry = DateTimeOffset.UtcNow.AddDays(expiryDays);
        var payload = JsonSerializer.Serialize(new InterviewSelfScheduleToken(currentCompany, interview.Id, interview.ApplicationId, expiry.ToUnixTimeSeconds()));
        return WebEncoders.Base64UrlEncode(protection.CreateProtector(InterviewSelfSchedulePurpose).Protect(Encoding.UTF8.GetBytes(payload)));
    }

    public static InterviewSelfScheduleToken? ReadInterviewBookingToken(string token, IDataProtectionProvider protection)
    {
        try
        {
            var bytes = WebEncoders.Base64UrlDecode(token);
            var json = Encoding.UTF8.GetString(protection.CreateProtector(InterviewSelfSchedulePurpose).Unprotect(bytes));
            var payload = JsonSerializer.Deserialize<InterviewSelfScheduleToken>(json);
            if (payload != null && payload.ExpiresAtUnix >= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                return payload;
        }
        catch
        {
        }
        return null;
    }

    public async Task<CandidateBookingPortalView> GetCandidateBookingViewAsync(string token, IDataProtectionProvider protection, CancellationToken ct)
    {
        var payload = ReadInterviewBookingToken(token, protection)
            ?? throw new EmployeeRuleException(Loc.T("This interview scheduling link is invalid or expired. Please contact the hiring team for a new invitation."));

        var interview = await db.Set<ApplicationInterview>().AsNoTracking()
            .SingleOrDefaultAsync(i => i.Id == payload.InterviewId && i.ApplicationId == payload.ApplicationId && i.DeletedAt == null && i.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Interview is no longer available."));

        var app = await db.Set<JobApplication>().AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == interview.ApplicationId && a.AppliedCompanyId == payload.CompanyId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Application is unavailable."));

        var person = await db.Set<ApplicantPersonalDetail>().AsNoTracking()
            .SingleOrDefaultAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Applicant details are unavailable."));

        var vacancy = await db.Set<JobVacancy>().AsNoTracking().SingleOrDefaultAsync(v => v.Id == app.VacancyId && v.DeletedAt == null, ct);
        var position = await db.Positions.AsNoTracking().SingleOrDefaultAsync(p => p.Id == app.AppliedPositionId, ct);
        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == payload.CompanyId, ct);

        var interviewerEmployeeId = interview.InterviewerEmployeeId
            ?? await db.Set<ApplicationInterviewer>().Where(p => p.InterviewId == interview.Id && p.IsLeadInterviewer && p.DeletedAt == null).Select(p => p.InterviewerEmployeeId).FirstOrDefaultAsync(ct);

        var interviewerName = interviewerEmployeeId.HasValue
            ? await db.Employees.Where(e => e.Id == interviewerEmployeeId.Value).Select(e => e.FullName).FirstOrDefaultAsync(ct) ?? Loc.T("Hiring Interviewer")
            : Loc.T("Hiring Team");

        var status = await db.ReferenceValues.Where(r => r.Id == interview.StatusId).Select(r => r.ValueCode).FirstOrDefaultAsync(ct) ?? "PENDING_SLOT_SELECTION";

        var zone = CompanyTimeService.Resolve(company?.Timezone);
        var nowUtc = DateTimeOffset.UtcNow;
        var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, zone);
        var offset = zone.GetUtcOffset(nowLocal);
        var offsetFormatted = $"UTC{(offset >= TimeSpan.Zero ? "+" : "-")}{offset:hh\\:mm}";

        var view = new CandidateBookingPortalView
        {
            InterviewId = interview.Id,
            ApplicationId = app.Id,
            CandidateName = person.FullName,
            CandidateEmail = person.PersonalEmail ?? "",
            VacancyTitle = vacancy?.Title ?? Loc.T("Position"),
            PositionTitle = position?.PositionTitle ?? Loc.T("Position"),
            CompanyName = company?.CompanyName ?? Loc.T("Company"),
            RoundNo = interview.RoundNo,
            InterviewMode = interview.InterviewMode ?? "VIRTUAL",
            Location = interview.Location,
            MeetingUrl = interview.MeetingUrl,
            InterviewerName = interviewerName,
            Status = status,
            ScheduledStart = TimeZoneInfo.ConvertTime(interview.ScheduledStart, zone),
            ScheduledEnd = TimeZoneInfo.ConvertTime(interview.ScheduledEnd, zone),
            SlotBookedAt = interview.SlotBookedAt,
            TimezoneId = zone.Id,
            TimezoneOffsetFormatted = offsetFormatted
        };

        if (status == "PENDING_SLOT_SELECTION" && interviewerEmployeeId.HasValue)
        {
            view.AvailableDateGroups = await GetAvailableCandidateSlotsAsync(payload.CompanyId, interviewerEmployeeId.Value, interview.Id, zone, ct);
        }

        return view;
    }

    private async Task<List<CandidateBookingDateGroup>> GetAvailableCandidateSlotsAsync(long companyId, long interviewerEmployeeId, long interviewId, TimeZoneInfo zone, CancellationToken ct)
    {
        var nowLocal = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone);
        var today = DateOnly.FromDateTime(nowLocal.DateTime);
        var toDate = today.AddDays(21);

        var availabilities = await db.Set<InterviewerAvailability>().AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.EmployeeId == interviewerEmployeeId && a.DeletedAt == null
                && (a.IsRecurring || (a.Date >= today && a.Date <= toDate)))
            .ToListAsync(ct);

        var busyInterviews = await (from other in db.Set<ApplicationInterview>().AsNoTracking()
                                    where other.DeletedAt == null && other.Id != interviewId
                                    && (other.InterviewerEmployeeId == interviewerEmployeeId || db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == other.Id && p.InterviewerEmployeeId == interviewerEmployeeId && p.DeletedAt == null))
                                    && db.ReferenceValues.Any(r => r.Id == other.StatusId && (r.ValueCode == "SCHEDULED" || r.ValueCode == "RESCHEDULED"))
                                    select new { other.ScheduledStart, other.ScheduledEnd }).ToListAsync(ct);

        var groups = new List<CandidateBookingDateGroup>();

        for (var day = today; day <= toDate; day = day.AddDays(1))
        {
            var dayOfWeekIso = day.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
            var dayWindows = availabilities.Where(a => (!a.IsRecurring && a.Date == day) || (a.IsRecurring && a.DayOfWeek == dayOfWeekIso)).ToList();
            if (dayWindows.Count == 0) continue;

            var daySlots = new List<CandidateBookingSlotItem>();
            foreach (var win in dayWindows)
            {
                var duration = win.SlotDurationMinutes > 0 ? win.SlotDurationMinutes : 30;
                var cur = win.StartTime;
                while (cur.AddMinutes(duration) <= win.EndTime && cur < win.EndTime)
                {
                    var slotStart = cur;
                    var slotEnd = cur.AddMinutes(duration);
                    cur = slotEnd;

                    var localDt = day.ToDateTime(slotStart);
                    var slotStartOffset = new DateTimeOffset(localDt, zone.GetUtcOffset(localDt));
                    var slotEndOffset = slotStartOffset.AddMinutes(duration);

                    // Skip slots that are already in the past
                    if (slotStartOffset <= DateTimeOffset.UtcNow) continue;

                    // Double-booking check against confirmed interviews
                    if (busyInterviews.Any(i => i.ScheduledStart < slotEndOffset && i.ScheduledEnd > slotStartOffset)) continue;

                    // Avoid duplicate slot if multiple windows overlap
                    if (daySlots.Any(s => s.StartTime == slotStart)) continue;

                    daySlots.Add(new CandidateBookingSlotItem(slotStart, slotEnd, $"{slotStart:HH\\:mm} - {slotEnd:HH\\:mm} (" + Loc.T("{0} mins", duration) + ")", duration));
                }
            }

            if (daySlots.Count > 0)
            {
                var dayFormatted = day.ToDateTime(TimeOnly.MinValue).ToString("dddd, dd MMM yyyy");
                groups.Add(new CandidateBookingDateGroup(day, dayFormatted, daySlots.OrderBy(s => s.StartTime).ToList()));
            }
        }

        return groups.OrderBy(g => g.Date).ToList();
    }

    public async Task<CandidateBookingPortalView> BookInterviewSlotAsync(string token, DateOnly date, TimeOnly slotStartTime, string? candidateIp, IDataProtectionProvider protection, CancellationToken ct)
    {
        var payload = ReadInterviewBookingToken(token, protection)
            ?? throw new EmployeeRuleException(Loc.T("This scheduling invitation link is invalid or expired. Please contact HR for assistance."));

        using var scope = lifecycle.ScopedContext(payload.CompanyId);
        publicCompany = payload.CompanyId;
        try
        {
            return await lifecycle.TransactionAsync(async () =>
            {
                var interview = await db.Set<ApplicationInterview>().SingleOrDefaultAsync(i => i.Id == payload.InterviewId && i.ApplicationId == payload.ApplicationId && i.DeletedAt == null && i.ArchivedAt == null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("Interview is unavailable."));

                var currentStatus = await CodeAsync(interview.StatusId, ct);
                if (currentStatus is not "PENDING_SLOT_SELECTION")
                    throw new EmployeeRuleException(Loc.T("This interview has already been scheduled or is no longer awaiting slot selection."));

                var company = await db.Companies.SingleAsync(c => c.Id == payload.CompanyId, ct);
                var zone = CompanyTimeService.Resolve(company.Timezone);

                var interviewerEmployeeId = interview.InterviewerEmployeeId
                    ?? await db.Set<ApplicationInterviewer>().Where(p => p.InterviewId == interview.Id && p.IsLeadInterviewer && p.DeletedAt == null).Select(p => p.InterviewerEmployeeId).FirstOrDefaultAsync(ct)
                    ?? throw new EmployeeRuleException(Loc.T("No interviewer is assigned to this session."));

                var dayOfWeekIso = date.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;
                var dayWindows = await db.Set<InterviewerAvailability>().AsNoTracking()
                    .Where(a => a.CompanyId == payload.CompanyId && a.EmployeeId == interviewerEmployeeId && a.DeletedAt == null
                        && ((!a.IsRecurring && a.Date == date) || (a.IsRecurring && a.DayOfWeek == dayOfWeekIso)))
                    .ToListAsync(ct);

                var slotDurationMinutes = 30;
                var matchedWindowSlot = false;
                foreach (var win in dayWindows)
                {
                    var dur = win.SlotDurationMinutes > 0 ? win.SlotDurationMinutes : 30;
                    var cur = win.StartTime;
                    while (cur.AddMinutes(dur) <= win.EndTime && cur < win.EndTime)
                    {
                        if (cur == slotStartTime)
                        {
                            slotDurationMinutes = dur;
                            matchedWindowSlot = true;
                            break;
                        }
                        cur = cur.AddMinutes(dur);
                    }
                    if (matchedWindowSlot) break;
                }
                if (dayWindows.Count > 0 && !matchedWindowSlot)
                    throw new EmployeeRuleException(Loc.T("The selected time slot is not part of the interviewer's declared availability."));

                var localStart = date.ToDateTime(slotStartTime);
                var localEnd = localStart.AddMinutes(slotDurationMinutes);
                var slotStartOffset = new DateTimeOffset(localStart, zone.GetUtcOffset(localStart)).ToUniversalTime();
                var slotEndOffset = new DateTimeOffset(localEnd, zone.GetUtcOffset(localEnd)).ToUniversalTime();

                if (slotStartOffset <= DateTimeOffset.UtcNow)
                    throw new EmployeeRuleException(Loc.T("This time slot has already passed. Please select an upcoming slot."));

                // Double-booking check:
                var clash = await (from other in db.Set<ApplicationInterview>()
                                   where other.Id != interview.Id && other.DeletedAt == null
                                   && (other.InterviewerEmployeeId == interviewerEmployeeId || db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == other.Id && p.InterviewerEmployeeId == interviewerEmployeeId && p.DeletedAt == null))
                                   && other.ScheduledStart < slotEndOffset && other.ScheduledEnd > slotStartOffset
                                   && db.ReferenceValues.Any(r => r.Id == other.StatusId && (r.ValueCode == "SCHEDULED" || r.ValueCode == "RESCHEDULED"))
                                   select other.Id).AnyAsync(ct);
                if (clash)
                    throw new EmployeeRuleException(Loc.T("This time slot is no longer available. Please select another slot."));

                interview.InterviewerEmployeeId = interviewerEmployeeId;
                interview.ScheduledStart = slotStartOffset;
                interview.ScheduledEnd = slotEndOffset;
                interview.SlotBookedAt = DateTimeOffset.UtcNow;
                interview.CandidateIpAddress = candidateIp?.Length > 64 ? candidateIp[..64] : candidateIp;
                interview.StatusId = await RefAsync("INTERVIEW_STATUS", "SCHEDULED", ct);
                interview.CalendarSequence++;
                Stamp(interview, false);

                var app = await db.Set<JobApplication>().SingleAsync(a => a.Id == interview.ApplicationId, ct);
                var appStatus = await CodeAsync(app.StatusId, ct);
                if (appStatus is "READY_FOR_INTERVIEW" or "SHORTLISTED")
                {
                    await MoveApplicationAsync(app, "INTERVIEW", null, ct);
                }

                InterviewEvent(interview, "SCHEDULED", "Slot selected by candidate via online self-scheduling portal.");
                await db.SaveChangesAsync(ct);

                if (messaging != null)
                {
                    await messaging.InterviewAsync(company.Id, app, interview, [interviewerEmployeeId], ct);
                }

                return await GetCandidateBookingViewAsync(token, protection, ct);
            }, ct);
        }
        finally
        {
            publicCompany = null;
        }
    }


    public Task<List<ReferenceValue>> CandidateReferencesAsync(string token, CancellationToken ct) => CandidateReferencesAsync(token, null, ct);

    public async Task<List<ReferenceValue>> CandidateReferencesAsync(string token, IDataProtectionProvider? dataProtection, CancellationToken ct)
    {
        long companyId;
        if (dataProtection != null && ReadFillUpPreviewToken(token, dataProtection) is { } preview)
        {
            companyId = preview.CompanyId;
        }
        else if(dataProtection!=null&&ReadPublicApplicationPreviewToken(token,dataProtection) is{} applicationPreview)
        {
            companyId=applicationPreview.CompanyId;
        }
        else
        {
            var (_, a) = await InvitationAsync(token, ct);
            companyId = a.AppliedCompanyId;
        }
        return await db.ReferenceValues.AsNoTracking().Include(r => r.ReferenceType).Where(r => r.DeletedAt == null && r.IsActive && (r.CompanyId == null || r.CompanyId == companyId) && new[] { "EDUCATION_LEVEL", "GENDER", "RACE", "RELIGION", "NATIONALITY", "MARITAL_STATUS", "TAX_RESIDENCY", "RELATIONSHIP", "BANK" }.Contains(r.ReferenceType.TypeCode)).OrderBy(r => r.SortOrder).ToListAsync(ct);
    }
    private async Task<(ApplicationInvitation Invitation, JobApplication Application)> InvitationAsync(string token, CancellationToken ct)
    {
        if (token.Length is < 32 or > 128) throw new EmployeeRuleException(Loc.T("This link is invalid or expired. Please contact HR for a new invitation."));
        var hash = RecruitmentMessaging.Hash(token);
        var now=DateTimeOffset.UtcNow;
        var invitation = await db.Set<ApplicationInvitation>().SingleOrDefaultAsync(x => x.TokenHash == hash && x.DeletedAt == null && x.ConsumedAt == null && x.RevokedAt == null && x.ExpiresAt > now, ct)
            ?? throw new EmployeeRuleException(Loc.T("This link is invalid, expired or already submitted. Please contact HR for help."));
        if (invitation.Purpose is not ("APPLICATION" or "FILLUP" or "OFFER" or "OFFER_REUPLOAD"))
            throw new EmployeeRuleException(Loc.T("This link does not permit access to candidate details or document changes."));
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == invitation.ApplicationId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("This application is unavailable."));
        var vacancy=await db.Set<JobVacancy>().SingleOrDefaultAsync(v=>v.Id==app.VacancyId&&v.CompanyId==app.AppliedCompanyId&&v.DeletedAt==null,ct);
        if(!await db.Companies.AnyAsync(c=>c.Id==app.AppliedCompanyId&&c.IsActive&&c.DeletedAt==null,ct)||vacancy==null||vacancy.ArchivedAt!=null)
            throw new EmployeeRuleException(Loc.T("This invitation is no longer available. Please contact HR."));
        var stage = await CodeAsync(app.StatusId, ct);
        if (RecruitmentRules.IsClosed(stage) || (invitation.Purpose == "APPLICATION" && stage != "INVITED")) throw new EmployeeRuleException(Loc.T("This invitation is no longer available."));
        if(invitation.Purpose=="APPLICATION")
        {
            var today=companyTime==null?DateOnly.FromDateTime(DateTime.UtcNow):await companyTime.GetTodayForCompanyAsync(app.AppliedCompanyId,ct);
            var vacancyStatus=await db.ReferenceValues.Where(r=>r.Id==vacancy.StatusId).Select(r=>r.ValueCode).SingleAsync(ct);
            if(!vacancy.IsActive||vacancyStatus!="OPEN"||vacancy.ClosingDate<today)
                throw new EmployeeRuleException(Loc.T("This vacancy is closed and is no longer accepting applications. Please contact HR."));
        }
        if (invitation.Purpose is "OFFER")
        {
            var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == invitation.OfferId && o.ApplicationId == app.Id && o.DeletedAt == null, ct);
            if (offer == null || offer.ArchivedAt != null || await CodeAsync(offer.StatusId, ct) != "SENT") throw new EmployeeRuleException(Loc.T("This invitation is no longer available."));
        }
        if (invitation.Purpose is "OFFER_REUPLOAD")
        {
            var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == invitation.OfferId && o.ApplicationId == app.Id && o.DeletedAt == null, ct);
            if (offer == null || offer.ArchivedAt != null || app.ConvertedEmployeeId.HasValue || await CodeAsync(offer.StatusId, ct) != "ACCEPTED")
                throw new EmployeeRuleException(Loc.T("This signed-offer re-upload link is no longer available."));
        }
        if (invitation.Purpose == "FILLUP")
        {
            if (stage != "SHORTLISTED") throw new EmployeeRuleException(Loc.T("This employee fill-up invitation is no longer available."));
            var form = await db.Set<ApplicantFillUpForm>().SingleOrDefaultAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct);
            if (form == null || form.ArchivedAt != null || !FillUpOpenStatuses.Contains(form.Status) || form.LatestInvitationId != invitation.Id)
                throw new EmployeeRuleException(Loc.T("This employee fill-up invitation is no longer available. Please contact HR for a fresh link."));
        }
        return (invitation, app);
    }
    private async Task<CandidateInvitationView> FillUpPreviewCandidateViewAsync(PublicFillUpPreviewToken preview, IDataProtectionProvider dataProtection, CancellationToken ct)
    {
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == preview.ApplicationId && a.AppliedCompanyId == preview.CompanyId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("This application is unavailable."));
        var form = preview.FormId > 0
            ? await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == preview.FormId && f.ApplicationId == app.Id && f.DeletedAt == null, ct)
            : await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct);
        var p = await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct);
        var v = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.Id == app.VacancyId && v.CompanyId == app.AppliedCompanyId && v.DeletedAt == null, ct);
        var companyName = await db.Companies.Where(c => c.Id == app.AppliedCompanyId && c.DeletedAt == null).Select(c => c.CompanyName).SingleAsync(ct);
        var input = await BuildFillUpInputAsync(app, ct);
        var applicationInput = input;
        if (form?.LatestInvitationId.HasValue == true)
        {
            var latestInv = await db.Set<ApplicationInvitation>().SingleOrDefaultAsync(i => i.Id == form.LatestInvitationId.Value && i.DeletedAt == null, ct);
            if (latestInv == null || (latestInv.RevokedAt != null && form?.Status is not ("READY_FOR_INTERVIEW" or "FILLUP_READY")))
                throw new EmployeeRuleException(Loc.T("This preview link has been revoked or expired."));
            if (latestInv.DraftCiphertext != null)
            {
                try { input = JsonSerializer.Deserialize<RecruitmentInput>(dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(latestInv.DraftCiphertext)) ?? input; }
                catch { }
            }
        }
        audit.Record("ApplicantFillUpForm", AuditAction.Update, form?.Id ?? app.Id, $"Viewed fill-up preview for application #{app.Id}", new { applicationId = app.Id, formId = form?.Id, createdByUserId = preview.CreatedByUserId });
        input.RowVersion = form != null ? Convert.ToBase64String(form.RowVersion) : "";
        if (input.PreInterview == null) { input.PreInterview = new(); input.InformationDeclaration = false; }

        static string? MaskTrailing4(string? val)
        {
            if (string.IsNullOrWhiteSpace(val)) return val;
            var t = val.Trim();
            return t.Length > 4 ? new string('*', t.Length - 4) + t[^4..] : new string('*', t.Length);
        }
        input.IdentityNumber = MaskTrailing4(input.IdentityNumber);
        input.PassportNumber = MaskTrailing4(input.PassportNumber);
        input.BankAccountNumber = MaskTrailing4(input.BankAccountNumber);
        input.EpfNo = MaskTrailing4(input.EpfNo);
        input.SocsoNo = MaskTrailing4(input.SocsoNo);
        input.IncomeTaxNo = MaskTrailing4(input.IncomeTaxNo);

        var employment = await db.ReferenceValues.Where(r => r.Id == v.EmploymentTypeId).Select(r => r.ValueName).SingleOrDefaultAsync(ct);
        var documentCount = await db.Set<ApplicantDocument>().CountAsync(d => d.ApplicationId == app.Id && d.DeletedAt == null, ct);
        return new("FILLUP", p.FullName, v.Title, companyName, input, null, null, null,
            employment, documentCount, form?.Status ?? "FILLUP_INVITED", form?.CorrectionReason, DateTimeOffset.FromUnixTimeSeconds(preview.ExpiresAtUnix), form?.CurrentSubmissionVersion ?? 0, applicationInput, IsPreview: true, CompanyId: preview.CompanyId);
    }

    public async Task<CandidateInvitationView> CandidateViewAsync(string token, IDataProtectionProvider dataProtection, CancellationToken ct)
    {
        if (ReadFillUpPreviewToken(token, dataProtection) is { } preview)
            return await FillUpPreviewCandidateViewAsync(preview, dataProtection, ct);

        if(ReadPublicApplicationPreviewToken(token,dataProtection) is{} applicationPreview)
        {
            // The second preview page only reads the vacancy and reference data.
            // It never creates an application, invitation, identity, draft or upload.
            var vacancy=await PublicVacancyAsync(token,dataProtection,ct);
            var previewInput=new RecruitmentInput{Status="NEW",PrivacyNoticeVersion="RECRUITMENT_V1",
                Education=[new()],Employment=[new()],References=[new()]};
            return new("APPLICATION","",vacancy.Title,vacancy.Company,previewInput,null,null,null,vacancy.EmploymentType,0,
                LinkExpiresAt:DateTimeOffset.FromUnixTimeSeconds(applicationPreview.ExpiresAtUnix),IsPreview:true, CompanyId: applicationPreview.CompanyId);
        }

        var (inv, app) = await InvitationAsync(token, ct);
        var p = await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct);
        var v = await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v => v.Id == app.VacancyId && v.CompanyId == app.AppliedCompanyId && v.DeletedAt == null, ct);
        var companyName = await db.Companies.Where(c => c.Id == app.AppliedCompanyId && c.DeletedAt == null).Select(c => c.CompanyName).SingleAsync(ct);
        var input = inv.Purpose == "FILLUP"
            ? new RecruitmentInput { PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1", Status = "NEW" }
            : new RecruitmentInput
            {
                FullName = p.FullName,
                PreferredName = p.PreferredName,
                PersonalEmail = p.PersonalEmail,
                MobileNo = p.MobileNo,
                Address = p.Address,
                AddressCity = p.AddressCity,
                AddressPostcode = p.AddressPostcode,
                AddressState = p.AddressState,
                AddressCountry = p.AddressCountry ?? "Malaysia",
                PermanentAddress = p.PermanentAddress,
                Status = "NEW",
                PrivacyNoticeVersion = "RECRUITMENT_V1"
            };
        var applicationInput = inv.Purpose == "FILLUP" ? await BuildFillUpInputAsync(app, ct) : null;
        if (inv.DraftCiphertext != null && inv.Purpose != "OFFER_REUPLOAD")
        {
            try { input = JsonSerializer.Deserialize<RecruitmentInput>(dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(inv.DraftCiphertext)) ?? input; }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException)
            { throw new EmployeeRuleException(Loc.T("The saved draft cannot be opened safely. Contact HR to review the record and encryption keys; your saved information has not been overwritten.")); }
        }
        else if (inv.Purpose == "FILLUP" && applicationInput != null)
        {
            input = applicationInput;
        }
        string? reuploadNote = null;
        if (inv.Purpose == "OFFER_REUPLOAD" && inv.DraftCiphertext != null)
        {
            try { reuploadNote = Encoding.UTF8.GetString(dataProtection.CreateProtector("Recruitment.OfferReuploadNote.v1").Unprotect(inv.DraftCiphertext)); }
            catch { }
        }
        input.RowVersion=Convert.ToBase64String(inv.RowVersion);
        if (inv.Purpose == "FILLUP")
        {
            input.PreInterview ??= new();
            input.PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1";
            if (input.EmergencyContacts.Count == 0) input.EmergencyContacts.Add(new EmergencyContactInput { IsPrimary = true });
            if (input.Dependants.Count == 0) input.Dependants.Add(new DependantInput());
            if (input.References.Count == 0) { input.References.Add(new RefereeInput()); input.References.Add(new RefereeInput()); }
            if (input.FamilyMembers.Count == 0)
            {
                input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Father" });
                input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Mother" });
                input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Spouse" });
            }
            if (input.LanguagesProficiency.Count == 0)
            {
                input.LanguagesProficiency.Add(new() { Language = "Bahasa Malaysia", WrittenRating = 2, SpokenRating = 2 });
                input.LanguagesProficiency.Add(new() { Language = "English Language", WrittenRating = 2, SpokenRating = 2 });
                input.LanguagesProficiency.Add(new() { Language = "Other", WrittenRating = 3, SpokenRating = 3 });
            }
        }
        var offer = inv.OfferId.HasValue ? await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == app.Id, ct) : null;
        string? offerHtml = null;
        var hasOfferPdf = offer != null && !string.IsNullOrWhiteSpace(offer.OfferPdfFileKey);
        if (offer != null && inv.Purpose == "OFFER" && !hasOfferPdf)
        {
            offerHtml = await db.Set<JobOfferDocumentVersion>().AsNoTracking()
                .Where(d => d.OfferId == offer.Id && d.DeletedAt == null)
                .OrderByDescending(d => d.VersionNo)
                .Select(d => d.DocumentHtml)
                .FirstOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(offerHtml))
            {
                var rendered = await RenderOfferLetterAsync(app, offer, ct);
                offerHtml = rendered.Html;
            }
        }
        var targetEmpTypeId = offer?.EmploymentTypeId ?? v.EmploymentTypeId;
        var employment = await db.ReferenceValues.Where(r => r.Id == targetEmpTypeId).Select(r => r.ValueName).SingleOrDefaultAsync(ct);
        var documentCount = await db.Set<ApplicantDocument>().CountAsync(d => d.ApplicationId == app.Id && d.DeletedAt == null, ct);
        var fillUp = inv.Purpose == "FILLUP" ? await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct) : null;
        long? targetPosId = offer?.PositionId ?? (v.PositionId > 0 ? v.PositionId : null);
        var positionTitle = (targetPosId.HasValue
            ? await db.Positions.Where(p => p.Id == targetPosId.Value).Select(p => p.PositionTitle).FirstOrDefaultAsync(ct)
            : null) ?? v.Title;
        return new(inv.Purpose, p.FullName, positionTitle, companyName, input, offer?.BasicSalary, offer?.ProposedStartDate, offer?.ExpiryDate,
            employment, documentCount, fillUp?.Status, inv.Purpose == "OFFER_REUPLOAD" ? reuploadNote : fillUp?.CorrectionReason, inv.ExpiresAt, fillUp?.CurrentSubmissionVersion ?? 0,
            applicationInput, CompanyId: app.AppliedCompanyId,
            SalaryFrequency: offer?.SalaryFrequency, ProbationMonths: offer?.ProbationMonths,
            ContractEndDate: offer?.ContractEndDate, SpecialTerms: offer?.SpecialTerms, OfferDocumentHtml: offerHtml,
            OfferId: offer?.Id, OfferNo: offer?.OfferNo, HasOfferPdf: hasOfferPdf, OfferPdfFileName: offer?.OfferPdfFileName,
            HasSignedOfferPdf: offer != null && !string.IsNullOrWhiteSpace(offer.SignedOfferPdfFileKey),
            SignedOfferPdfFileName: offer?.SignedOfferPdfFileName);
    }

    public async Task<(byte[] Bytes, string FileName)> GetCandidateOfferPdfAsync(
        string token,
        IRecruitmentFileStorage storage,
        CancellationToken ct)
    {
        var (inv, app) = await InvitationAsync(token, ct);
        if (inv.Purpose is not ("OFFER" or "OFFER_REUPLOAD") || !inv.OfferId.HasValue)
            throw new EmployeeRuleException(Loc.T("An offer letter PDF is not available for this invitation."));

        var offer = await db.Set<JobOffer>().AsNoTracking()
            .SingleOrDefaultAsync(o => o.Id == inv.OfferId.Value && o.ApplicationId == app.Id && o.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Job offer is unavailable."));
        if (string.IsNullOrWhiteSpace(offer.OfferPdfFileKey))
            throw new FileNotFoundException("Formal offer PDF is unavailable.");

        var bytes = await storage.ReadVerifiedBytesAsync(offer.OfferPdfFileKey, offer.OfferPdfChecksum, ct);
        var safeName = Path.GetFileName((offer.OfferPdfFileName ?? $"{offer.OfferNo}.pdf").Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = $"{offer.OfferNo}.pdf";
        return (bytes, safeName);
    }

    public Task<CandidateSubmitResult> SubmitCandidateAsync(string token, RecruitmentInput i, string operation, IDataProtectionProvider dataProtection, string? ip, CancellationToken ct, StoredRecruitmentFile? signedOfferPdf = null) => lifecycle.TransactionAsync(async () =>
    {
        var (inv, a) = await InvitationAsync(token, ct);
        Version(inv,i.RowVersion);
        publicCompany = a.AppliedCompanyId;
        using var scope = lifecycle.ScopedContext(a.AppliedCompanyId);
        string? nextToken = null;
        try
        {
            if (inv.Purpose == "FILLUP")
            {
                if (operation is not ("draft" or "submit")) throw new EmployeeRuleException(Loc.T("Use Save draft or Submit to HR for this application form."));
                i.PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1";
            }
            if (inv.Purpose is "APPLICATION")
            {
                var applicationEmail = await db.Set<ApplicantPersonalDetail>().Where(p => p.ApplicationId == a.Id && p.DeletedAt == null).Select(p => p.PersonalEmail).SingleAsync(ct);
                if (RecruitmentRules.Email(i.PersonalEmail) != RecruitmentRules.Email(applicationEmail))
                    throw new EmployeeRuleException(Loc.T("The application email cannot be changed through this link. Contact HR."));
            }
            if (operation == "draft" && inv.Purpose != "OFFER")
            {
                if (inv.Purpose == "APPLICATION") ClearPreHire(i);
                var json = JsonSerializer.SerializeToUtf8Bytes(i);
                if (json.Length > 250000) throw new EmployeeRuleException(Loc.T("The draft is too large. Please shorten the text."));
                inv.DraftCiphertext = dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(json); inv.UpdatedAt = Now;
                if (inv.Purpose == "FILLUP")
                {
                    if (i.EmergencyContacts.Count > 10 || i.Education.Count > 30 || i.Employment.Count > 30 || i.References.Count > 20)
                        throw new EmployeeRuleException(Loc.T("The repeating-section limit has been reached."));
                    var form = await db.Set<ApplicantFillUpForm>().SingleAsync(f => f.ApplicationId == a.Id && f.DeletedAt == null, ct);
                    form.Status = "FILLUP_IN_PROGRESS";
                    form.StartedAt ??= Now;
                    form.ProgressPercent = FillUpProgress(i, true);
                    Stamp(form, false);
                    AddHistory(a.Id, null, "FILLUP_INVITED", "FILLUP_IN_PROGRESS", "Candidate saved the employee fill-up draft.");
                }
                audit.Record("Recruitment draft",AuditAction.Update,a.Id,"Candidate draft saved",new{companyId=Company,purpose=inv.Purpose});return new CandidateSubmitResult { Success = true };
            }
            if (inv.Purpose == "APPLICATION")
            {
                if (operation != "submit") throw new EmployeeRuleException(Loc.T("Choose a valid action."));
                ClearPreHire(i); i.Id = a.Id; i.VacancyId = a.VacancyId; i.RowVersion = Convert.ToBase64String(a.RowVersion); i.Status = "NEW"; i.Reopen = false;
                if(string.IsNullOrWhiteSpace(i.MobileNo)||!System.Text.RegularExpressions.Regex.IsMatch(i.MobileNo,@"^[0-9+()\- ]{6,50}$"))throw new EmployeeRuleException(Loc.T("Enter a valid mobile number."));
                i.PrivacyNoticeVersion = "RECRUITMENT_V1";
                if (!await db.Set<ApplicantDocument>().AnyAsync(d => d.ApplicationId == a.Id && d.DeletedAt == null && d.Metadata != null && d.Metadata.Contains("CV"), ct))
                    throw new EmployeeRuleException(Loc.T("Upload your CV before submitting."));
                await ApplicantAsync(i, ct);
                await db.SaveChangesAsync(ct);
                var declaration=await db.Set<ApplicantDeclaration>().SingleAsync(d=>d.ApplicationId==a.Id&&d.DeletedAt==null,ct);
                declaration.SubmittedIpAddress=ip is null?null:ip[..Math.Min(ip.Length,45)];
                if(messaging!=null)await messaging.ApplicationReceivedAsync(Company,a,ct);
            }
            else if (inv.Purpose == "OFFER")
            {
                if (operation is not ("accept" or "decline") || !i.DataConsent) throw new EmployeeRuleException(Loc.T("Confirm you have reviewed the offer and choose your response."));
                var o = await db.Set<JobOffer>().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == a.Id && o.DeletedAt == null, ct);
                if (operation == "accept")
                {
                    if (signedOfferPdf == null)
                        throw new EmployeeRuleException(Loc.T("Upload your signed Offer Letter PDF before accepting this offer."));
                    if (!string.Equals(signedOfferPdf.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
                        throw new EmployeeRuleException(Loc.T("Only PDF files (.pdf) are accepted for signed offer letters."));

                    o.SignedOfferPdfFileKey = signedOfferPdf.Key;
                    o.SignedOfferPdfFileName = signedOfferPdf.Name;
                    o.SignedOfferPdfChecksum = signedOfferPdf.Checksum;
                    o.SignedOfferPdfUploadedAt = Now;
                    o.SignedOfferPdfUploadedBy = null;
                    o.SignedOfferPdfUploadedByKind = "CANDIDATE";

                    var latestDoc = await db.Set<JobOfferDocumentVersion>()
                        .Where(d => d.OfferId == o.Id && d.DeletedAt == null)
                        .OrderByDescending(d => d.VersionNo)
                        .FirstOrDefaultAsync(ct);
                    if (latestDoc != null)
                    {
                        latestDoc.SignedOfferPdfFileKey = signedOfferPdf.Key;
                        latestDoc.SignedOfferPdfFileName = signedOfferPdf.Name;
                        latestDoc.SignedOfferPdfChecksum = signedOfferPdf.Checksum;
                        latestDoc.SignedOfferPdfUploadedAt = Now;
                        Stamp(latestDoc, false);
                    }

                    db.Add(new ApplicantDocument
                    {
                        ApplicationId = a.Id,
                        FileObjectKey = signedOfferPdf.Key,
                        Checksum = signedOfferPdf.Checksum,
                        Metadata = JsonSerializer.Serialize(new
                        {
                            kind = "SIGNED_OFFER_LETTER",
                            offerId = o.Id,
                            offerNo = o.OfferNo,
                            fileName = signedOfferPdf.Name,
                            contentType = signedOfferPdf.ContentType,
                            scan = signedOfferPdf.Scan
                        }),
                        UploadedAt = Now,
                        CreatedAt = Now
                    });
                }

                var offerOutcome = operation == "accept" ? "ACCEPTED" : "DECLINED";
                var preHireToken = await DecideOfferAsync(a, o, offerOutcome, i.Reason, ct);
                AddHistory(a.Id, o.Id, "SENT", offerOutcome, i.Reason);
                nextToken = preHireToken;
            }
            else if (inv.Purpose == "OFFER_REUPLOAD")
            {
                if (operation != "reupload-signed" || !i.DataConsent)
                    throw new EmployeeRuleException(Loc.T("Confirm your declaration and upload the signed Offer Letter PDF."));
                if (signedOfferPdf == null || !string.Equals(signedOfferPdf.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
                    throw new EmployeeRuleException(Loc.T("Upload a valid signed Offer Letter PDF file (.pdf)."));

                var o = await db.Set<JobOffer>().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == a.Id && o.DeletedAt == null, ct);
                if (await CodeAsync(o.StatusId, ct) != "ACCEPTED" || a.ConvertedEmployeeId.HasValue)
                    throw new EmployeeRuleException(Loc.T("This signed-offer re-upload request is no longer active."));

                o.SignedOfferPdfFileKey = signedOfferPdf.Key;
                o.SignedOfferPdfFileName = signedOfferPdf.Name;
                o.SignedOfferPdfChecksum = signedOfferPdf.Checksum;
                o.SignedOfferPdfUploadedAt = Now;
                o.SignedOfferPdfUploadedBy = null;
                o.SignedOfferPdfUploadedByKind = "CANDIDATE";
                Stamp(o, false);
                Stamp(a, false);

                var latestDoc = await db.Set<JobOfferDocumentVersion>()
                    .Where(d => d.OfferId == o.Id && d.DeletedAt == null)
                    .OrderByDescending(d => d.VersionNo)
                    .FirstOrDefaultAsync(ct);
                if (latestDoc != null)
                {
                    latestDoc.SignedOfferPdfFileKey = signedOfferPdf.Key;
                    latestDoc.SignedOfferPdfFileName = signedOfferPdf.Name;
                    latestDoc.SignedOfferPdfChecksum = signedOfferPdf.Checksum;
                    latestDoc.SignedOfferPdfUploadedAt = Now;
                    Stamp(latestDoc, false);
                }

                await SupersedeSignedOfferApplicantDocumentsAsync(a.Id, o.Id, ct);

                db.Add(new ApplicantDocument
                {
                    ApplicationId = a.Id,
                    FileObjectKey = signedOfferPdf.Key,
                    Checksum = signedOfferPdf.Checksum,
                    Metadata = JsonSerializer.Serialize(new
                    {
                        kind = "SIGNED_OFFER_LETTER",
                        offerId = o.Id,
                        offerNo = o.OfferNo,
                        fileName = signedOfferPdf.Name,
                        contentType = signedOfferPdf.ContentType,
                        scan = signedOfferPdf.Scan,
                        reupload = true
                    }),
                    UploadedAt = Now,
                    CreatedAt = Now
                });

                AddHistory(a.Id, o.Id, "ACCEPTED", "ACCEPTED", "Candidate re-uploaded signed offer letter PDF.");
                audit.Record("Job offer", AuditAction.Update, o.Id, $"Candidate re-uploaded signed offer PDF ({o.OfferNo})",
                    new { companyId = Company, applicationId = a.Id, offerNo = o.OfferNo, fileName = signedOfferPdf.Name, checksum = signedOfferPdf.Checksum });

                if (messaging != null)
                {
                    await messaging.RecruiterNoticeAsync(Company, a, "OFFER_RESPONSE_RECEIVED", $"offer-reupload:{o.Id}:{Now.ToUnixTimeMilliseconds()}",
                        $"The candidate re-uploaded the signed offer letter PDF for {o.OfferNo}. Review it in HRMS.", ct, new Dictionary<string, string> { { "Decision", "SIGNED_PDF_REUPLOADED" } });
                    await messaging.OfferAcceptedConfirmationAsync(Company, a, o, ct);
                }
            }
            else if (inv.Purpose == "FILLUP")
            {
                if (operation != "submit") throw new EmployeeRuleException(Loc.T("Choose a valid action."));
                var submittedDraft = JsonSerializer.SerializeToUtf8Bytes(i);
                if (submittedDraft.Length > 250000) throw new EmployeeRuleException(Loc.T("The submitted form is too large. Please shorten the text."));
                inv.DraftCiphertext = dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(submittedDraft);
                var form = await db.Set<ApplicantFillUpForm>().SingleAsync(f => f.ApplicationId == a.Id && f.DeletedAt == null, ct);
                var prior = form.Status;
                await SaveFillUpDataAsync(a, form, i, dataProtection, ip, ct);
                AddHistory(a.Id, null, prior, "FILLUP_SUBMITTED", $"Candidate submitted employee fill-up version {form.CurrentSubmissionVersion}.");
                if (messaging != null)
                {
                    await messaging.RecruiterNoticeAsync(Company, a, "FILLUP_SUBMITTED", $"fillup-submitted:{form.Id}:{form.CurrentSubmissionVersion}",
                        $"Employee fill-up form version {form.CurrentSubmissionVersion} was submitted for {a.ApplicationNo}. Review it in Recruitment Management.", ct,new Dictionary<string,string>{{"SubmissionVersion",form.CurrentSubmissionVersion.ToString()}});
                    await messaging.FillUpSubmittedAsync(Company, a, form.CurrentSubmissionVersion, ct);
                }
            }
            else throw new EmployeeRuleException(Loc.T("Invitation purpose is unavailable."));
            inv.ConsumedAt = Now;
            if(inv.Purpose != "FILLUP")inv.DraftCiphertext = null;
            inv.UpdatedAt = Now;
            return new CandidateSubmitResult { Success = true, NextToken = nextToken };
        }
        finally { publicCompany = null; }
    }, ct);

    private static void ClearPreHire(RecruitmentInput i)
    { i.IdentityNumber = i.PassportNumber = i.EpfNo = i.SocsoNo = i.IncomeTaxNo = i.WorkPassType = null; i.DateOfBirth = i.PassportExpiryDate = i.WorkPassExpiryDate = null; i.TaxResidencyId = i.GenderId = i.RaceId = i.ReligionId = i.NationalityId = i.MaritalStatusId = null; i.BankId = null; i.BankAccountNumber = i.BankAccountHolderName = null; }

    public Task<bool> AddCandidateDocumentAsync(string token, StoredRecruitmentFile file, string? documentKind, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        var (inv, app) = await InvitationAsync(token, ct);
        publicCompany=app.AppliedCompanyId;
        try
        {
            if (inv.Purpose is not ("APPLICATION" or "FILLUP")) throw new EmployeeRuleException(Loc.T("Document uploads are unavailable for this invitation."));
            var limit = inv.Purpose == "FILLUP" ? 10 : 5;
            if (await db.Set<ApplicantDocument>().CountAsync(d => d.ApplicationId == app.Id && d.DeletedAt == null, ct) >= limit) throw new EmployeeRuleException(Loc.T("At most {0} documents are allowed. Contact HR for replacements.", limit));
            var kind=(documentKind??"").Trim().ToUpperInvariant();
            if(kind is not ("CV" or "SUPPORTING"))throw new EmployeeRuleException(Loc.T("Choose whether this file is the current CV or a supporting document."));
            db.Add(new ApplicantDocument { ApplicationId = app.Id, FileObjectKey = file.Key, Checksum = file.Checksum,
                Metadata = JsonSerializer.Serialize(new { kind, fileName=file.Name, contentType=file.ContentType, scan=file.Scan }), UploadedAt = Now, CreatedAt = Now });
            audit.Record("Applicant document",AuditAction.Create,app.Id,"Candidate uploaded a document",new{companyId=app.AppliedCompanyId,kind,scan=file.Scan});
            return true;
        }
        finally { publicCompany=null; }
    }, ct);
}
