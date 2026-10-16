using System.Text;
using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CandidateInvitationView(string Purpose, string Name, string Vacancy, string Company, RecruitmentInput Input,
    decimal? Salary, DateOnly? StartDate, DateOnly? OfferExpiry, string? EmploymentType, int DocumentCount,
    string? WorkflowStatus = null, string? CorrectionReason = null, DateTimeOffset? LinkExpiresAt = null, int SubmissionVersion = 0,
    RecruitmentInput? ApplicationInput = null, bool IsPreview = false, long CompanyId = 0);

public sealed class CandidateSubmitResult
{
    public bool Success { get; init; } = true;
    public string? NextToken { get; init; }
    public static implicit operator bool(CandidateSubmitResult? r) => r?.Success ?? false;
}

public sealed partial class RecruitmentService
{
    private sealed record PublicFillUpPreviewToken(long CompanyId, long FormId, long ApplicationId, long ExpiresAtUnix);
    private const string PublicFillUpPreviewPurpose = "Recruitment.FillUpPreview.v1";

    public async Task<string> CreateFillUpPreviewTokenAsync(long formId, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct);
            await security.RequireAsync("sensitive", ct);
        }
        var form = await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.Id == formId && f.DeletedAt == null
            && db.Set<JobApplication>().Any(a => a.Id == f.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException("Employee fill-up form is unavailable in this company.");
        var expiry = DateTimeOffset.UtcNow.AddDays(7);
        var payload = JsonSerializer.Serialize(new PublicFillUpPreviewToken(Company, form.Id, form.ApplicationId, expiry.ToUnixTimeSeconds()));
        return WebEncoders.Base64UrlEncode(protection.CreateProtector(PublicFillUpPreviewPurpose).Protect(Encoding.UTF8.GetBytes(payload)));
    }

    public async Task<string> CreateFillUpPreviewTokenForApplicationAsync(long applicationId, IDataProtectionProvider protection, CancellationToken ct)
    {
        if (security != null)
        {
            await security.RequireAsync("view", ct);
            await security.RequireAsync("sensitive", ct);
        }
        var app = await db.Set<JobApplication>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == applicationId && a.AppliedCompanyId == Company && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("This application is unavailable in this company.");
        var form = await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleOrDefaultAsync(f => f.ApplicationId == applicationId && f.DeletedAt == null, ct);
        var expiry = DateTimeOffset.UtcNow.AddDays(7);
        var payload = JsonSerializer.Serialize(new PublicFillUpPreviewToken(Company, form?.Id ?? 0, app.Id, expiry.ToUnixTimeSeconds()));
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
            await security.RequireAsync("view", ct);
        }
        var currentCompany = security?.Company ?? Company;
        var interview = await db.Set<ApplicationInterview>().AsNoTracking()
            .SingleOrDefaultAsync(i => i.Id == interviewId && i.DeletedAt == null && i.ArchivedAt == null
                && db.Set<JobApplication>().Any(a => a.Id == i.ApplicationId && a.AppliedCompanyId == currentCompany && a.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException("Interview is unavailable in this company.");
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
            ?? throw new EmployeeRuleException("This interview scheduling link is invalid or expired. Please contact the hiring team for a new invitation.");
        
        var interview = await db.Set<ApplicationInterview>().AsNoTracking()
            .SingleOrDefaultAsync(i => i.Id == payload.InterviewId && i.ApplicationId == payload.ApplicationId && i.DeletedAt == null && i.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("Interview is no longer available.");
        
        var app = await db.Set<JobApplication>().AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == interview.ApplicationId && a.AppliedCompanyId == payload.CompanyId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("Application is unavailable.");
        
        var person = await db.Set<ApplicantPersonalDetail>().AsNoTracking()
            .SingleOrDefaultAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Applicant details are unavailable.");
        
        var vacancy = await db.Set<JobVacancy>().AsNoTracking().SingleOrDefaultAsync(v => v.Id == app.VacancyId && v.DeletedAt == null, ct);
        var position = await db.Positions.AsNoTracking().SingleOrDefaultAsync(p => p.Id == app.AppliedPositionId, ct);
        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(c => c.Id == payload.CompanyId, ct);
        
        var interviewerEmployeeId = interview.InterviewerEmployeeId
            ?? await db.Set<ApplicationInterviewer>().Where(p => p.InterviewId == interview.Id && p.IsLeadInterviewer && p.DeletedAt == null).Select(p => p.InterviewerEmployeeId).FirstOrDefaultAsync(ct);
        
        var interviewerName = interviewerEmployeeId.HasValue
            ? await db.Employees.Where(e => e.Id == interviewerEmployeeId.Value).Select(e => e.FullName).FirstOrDefaultAsync(ct) ?? "Hiring Interviewer"
            : "Hiring Team";
        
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
            VacancyTitle = vacancy?.Title ?? "Position",
            PositionTitle = position?.PositionTitle ?? "Position",
            CompanyName = company?.CompanyName ?? "Company",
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

                    // Skip slots that are in the past or within 1 hour
                    if (slotStartOffset <= DateTimeOffset.UtcNow.AddHours(1)) continue;

                    // Double-booking check against confirmed interviews
                    if (busyInterviews.Any(i => i.ScheduledStart < slotEndOffset && i.ScheduledEnd > slotStartOffset)) continue;

                    // Avoid duplicate slot if multiple windows overlap
                    if (daySlots.Any(s => s.StartTime == slotStart)) continue;

                    daySlots.Add(new CandidateBookingSlotItem(slotStart, slotEnd, $"{slotStart:HH\\:mm} - {slotEnd:HH\\:mm} ({duration} mins)", duration));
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
            ?? throw new EmployeeRuleException("This scheduling invitation link is invalid or expired. Please contact HR for assistance.");
        
        using var scope = lifecycle.ScopedContext(payload.CompanyId);
        publicCompany = payload.CompanyId;
        try
        {
            return await lifecycle.TransactionAsync(async () =>
            {
                var interview = await db.Set<ApplicationInterview>().SingleOrDefaultAsync(i => i.Id == payload.InterviewId && i.ApplicationId == payload.ApplicationId && i.DeletedAt == null && i.ArchivedAt == null, ct)
                    ?? throw new EmployeeRuleException("Interview is unavailable.");
                
                var currentStatus = await CodeAsync(interview.StatusId, ct);
                if (currentStatus is not "PENDING_SLOT_SELECTION")
                    throw new EmployeeRuleException("This interview has already been scheduled or is no longer awaiting slot selection.");
                
                var company = await db.Companies.SingleAsync(c => c.Id == payload.CompanyId, ct);
                var zone = CompanyTimeService.Resolve(company.Timezone);
                
                var interviewerEmployeeId = interview.InterviewerEmployeeId
                    ?? await db.Set<ApplicationInterviewer>().Where(p => p.InterviewId == interview.Id && p.IsLeadInterviewer && p.DeletedAt == null).Select(p => p.InterviewerEmployeeId).FirstOrDefaultAsync(ct)
                    ?? throw new EmployeeRuleException("No interviewer is assigned to this session.");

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
                    throw new EmployeeRuleException("The selected time slot is not part of the interviewer's declared availability.");
                
                var localStart = date.ToDateTime(slotStartTime);
                var localEnd = localStart.AddMinutes(slotDurationMinutes);
                var slotStartOffset = new DateTimeOffset(localStart, zone.GetUtcOffset(localStart)).ToUniversalTime();
                var slotEndOffset = new DateTimeOffset(localEnd, zone.GetUtcOffset(localEnd)).ToUniversalTime();
                
                // Double-booking check:
                var clash = await (from other in db.Set<ApplicationInterview>()
                                   where other.Id != interview.Id && other.DeletedAt == null
                                   && (other.InterviewerEmployeeId == interviewerEmployeeId || db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == other.Id && p.InterviewerEmployeeId == interviewerEmployeeId && p.DeletedAt == null))
                                   && other.ScheduledStart < slotEndOffset && other.ScheduledEnd > slotStartOffset
                                   && db.ReferenceValues.Any(r => r.Id == other.StatusId && (r.ValueCode == "SCHEDULED" || r.ValueCode == "RESCHEDULED"))
                                   select other.Id).AnyAsync(ct);
                if (clash)
                    throw new EmployeeRuleException("This time slot is no longer available. Please select another slot.");
                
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
                if (appStatus == "READY_FOR_INTERVIEW")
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
        if (token.Length is < 32 or > 128) throw new EmployeeRuleException("This link is invalid or expired. Please contact HR for a new invitation.");
        var hash = RecruitmentMessaging.Hash(token);
        var now=DateTimeOffset.UtcNow;
        var invitation = await db.Set<ApplicationInvitation>().SingleOrDefaultAsync(x => x.TokenHash == hash && x.DeletedAt == null && x.ConsumedAt == null && x.RevokedAt == null && x.ExpiresAt > now, ct)
            ?? throw new EmployeeRuleException("This link is invalid, expired or already submitted. Please contact HR for help.");
        if (invitation.Purpose is not ("APPLICATION" or "FILLUP" or "OFFER" or "PREHIRE"))
            throw new EmployeeRuleException("This link does not permit access to candidate details or document changes.");
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == invitation.ApplicationId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("This application is unavailable.");
        var vacancy=await db.Set<JobVacancy>().SingleOrDefaultAsync(v=>v.Id==app.VacancyId&&v.CompanyId==app.AppliedCompanyId&&v.DeletedAt==null,ct);
        if(!await db.Companies.AnyAsync(c=>c.Id==app.AppliedCompanyId&&c.IsActive&&c.DeletedAt==null,ct)||vacancy==null||vacancy.ArchivedAt!=null)
            throw new EmployeeRuleException("This invitation is no longer available. Please contact HR.");
        var stage = await CodeAsync(app.StatusId, ct);
        if (RecruitmentRules.IsClosed(stage) || (invitation.Purpose == "APPLICATION" && stage != "INVITED")) throw new EmployeeRuleException("This invitation is no longer available.");
        if(invitation.Purpose=="APPLICATION")
        {
            var today=companyTime==null?DateOnly.FromDateTime(DateTime.UtcNow):await companyTime.GetTodayForCompanyAsync(app.AppliedCompanyId,ct);
            var vacancyStatus=await db.ReferenceValues.Where(r=>r.Id==vacancy.StatusId).Select(r=>r.ValueCode).SingleAsync(ct);
            if(!vacancy.IsActive||vacancyStatus!="OPEN"||vacancy.ClosingDate<today)
                throw new EmployeeRuleException("This vacancy is closed and is no longer accepting applications. Please contact HR.");
        }
        if (invitation.Purpose is "OFFER" or "PREHIRE")
        {
            var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == invitation.OfferId && o.ApplicationId == app.Id && o.DeletedAt == null, ct);
            if (offer == null || offer.ArchivedAt != null || await CodeAsync(offer.StatusId, ct) != (invitation.Purpose == "OFFER" ? "SENT" : "ACCEPTED")) throw new EmployeeRuleException("This invitation is no longer available.");
        }
        if (invitation.Purpose == "FILLUP")
        {
            if (stage != "SHORTLISTED") throw new EmployeeRuleException("This employee fill-up invitation is no longer available.");
            var form = await db.Set<ApplicantFillUpForm>().SingleOrDefaultAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct);
            if (form == null || form.ArchivedAt != null || !FillUpOpenStatuses.Contains(form.Status) || form.LatestInvitationId != invitation.Id)
                throw new EmployeeRuleException("This employee fill-up invitation is no longer available. Please contact HR for a fresh link.");
        }
        return (invitation, app);
    }
    private async Task<CandidateInvitationView> FillUpPreviewCandidateViewAsync(PublicFillUpPreviewToken preview, IDataProtectionProvider dataProtection, CancellationToken ct)
    {
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == preview.ApplicationId && a.AppliedCompanyId == preview.CompanyId && a.DeletedAt == null && a.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("This application is unavailable.");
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
            if (latestInv?.DraftCiphertext != null)
            {
                try { input = JsonSerializer.Deserialize<RecruitmentInput>(dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(latestInv.DraftCiphertext)) ?? input; }
                catch { }
            }
        }
        input.RowVersion = form != null ? Convert.ToBase64String(form.RowVersion) : "";
        if (input.PreInterview == null) { input.PreInterview = new(); input.InformationDeclaration = false; }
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
        var input = inv.Purpose == "FILLUP" ? await BuildFillUpInputAsync(app, ct)
            : new RecruitmentInput { FullName = p.FullName, PersonalEmail = p.PersonalEmail, MobileNo = p.MobileNo, Status = "NEW", PrivacyNoticeVersion = "RECRUITMENT_V1" };
        var applicationInput = inv.Purpose == "FILLUP" ? input : null;
        if (inv.DraftCiphertext != null)
        {
            try { input = JsonSerializer.Deserialize<RecruitmentInput>(dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(inv.DraftCiphertext)) ?? input; }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException)
            { throw new EmployeeRuleException("The saved draft cannot be opened safely. Contact HR to review the record and encryption keys; your saved information has not been overwritten."); }
        }
        input.RowVersion=Convert.ToBase64String(inv.RowVersion);
        if (inv.Purpose == "FILLUP" && input.PreInterview == null) { input.PreInterview = new(); input.InformationDeclaration = false; }
        if (inv.Purpose == "PREHIRE")
        {
            if (input.EmergencyContacts.Count == 0)
            {
                var emergency = await db.Set<ApplicantEmergencyContact>().AsNoTracking()
                    .Where(e => e.ApplicationId == app.Id && e.DeletedAt == null)
                    .Select(e => new EmergencyContactInput { Id = e.Id, ContactName = e.ContactName, Relationship = e.Relationship, RelationshipId = e.RelationshipId, ContactNo = e.ContactNo, Email = e.Email, IsPrimary = e.IsPrimary })
                    .ToListAsync(ct);
                input.EmergencyContacts = emergency.Count > 0 ? emergency : [new EmergencyContactInput { IsPrimary = true }];
            }
            if (string.IsNullOrWhiteSpace(input.BankAccountHolderName))
            {
                input.BankAccountHolderName = p.FullName;
            }
        }
        var offer = inv.OfferId.HasValue ? await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == app.Id, ct) : null;
        var targetEmpTypeId = offer?.EmploymentTypeId ?? v.EmploymentTypeId;
        var employment = await db.ReferenceValues.Where(r => r.Id == targetEmpTypeId).Select(r => r.ValueName).SingleOrDefaultAsync(ct);
        var documentCount=await db.Set<ApplicantDocument>().CountAsync(d=>d.ApplicationId==app.Id&&d.DeletedAt==null,ct);
        var fillUp = inv.Purpose == "FILLUP" ? await db.Set<ApplicantFillUpForm>().AsNoTracking().SingleAsync(f => f.ApplicationId == app.Id && f.DeletedAt == null, ct) : null;
        long? targetPosId = offer?.PositionId ?? (v.PositionId > 0 ? v.PositionId : null);
        var positionTitle = (targetPosId.HasValue
            ? await db.Positions.Where(p => p.Id == targetPosId.Value).Select(p => p.PositionTitle).FirstOrDefaultAsync(ct)
            : null) ?? v.Title;
        return new(inv.Purpose, p.FullName, positionTitle, companyName, input, offer?.BasicSalary, offer?.ProposedStartDate, offer?.ExpiryDate,
            employment, documentCount, fillUp?.Status, fillUp?.CorrectionReason, inv.ExpiresAt, fillUp?.CurrentSubmissionVersion ?? 0, applicationInput, CompanyId: app.AppliedCompanyId);
    }
    public Task<CandidateSubmitResult> SubmitCandidateAsync(string token, RecruitmentInput i, string operation, IDataProtectionProvider dataProtection, string? ip, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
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
                if (operation is not ("draft" or "submit")) throw new EmployeeRuleException("Use Save draft or Submit to HR for this questionnaire. Your application details are already on file.");
                var existing = await CandidateViewAsync(token, dataProtection, ct);
                var answers = i.PreInterview; var confirmed = i.InformationDeclaration;
                // Reuse the server-owned input, preserving legacy drafts and all
                // application data. Posted copies of name/history/email are ignored.
                i = existing.Input;
                i.PreInterview = answers ?? new();
                i.InformationDeclaration = confirmed;
                i.PersonalEmail = existing.ApplicationInput!.PersonalEmail;
                i.DataConsent = existing.ApplicationInput.DataConsent;
                i.PrivacyNoticeVersion = PreInterviewQuestionnaire.Version;
                var errors = PreInterviewQuestionnaire.Errors(i, operation == "submit");
                if (errors.Count > 0) throw new RecruitmentFieldRuleException(errors.First().Key, errors.First().Value);
            }
            if (inv.Purpose is "APPLICATION" or "FILLUP")
            {
                var applicationEmail = await db.Set<ApplicantPersonalDetail>().Where(p => p.ApplicationId == a.Id && p.DeletedAt == null).Select(p => p.PersonalEmail).SingleAsync(ct);
                if (RecruitmentRules.Email(i.PersonalEmail) != RecruitmentRules.Email(applicationEmail))
                    throw new EmployeeRuleException("The application email cannot be changed through this link. Contact HR.");
            }
            if (operation == "draft" && inv.Purpose != "OFFER")
            {
                if (inv.Purpose is "APPLICATION" or "FILLUP") ClearPreHire(i);
                var json = JsonSerializer.SerializeToUtf8Bytes(i);
                if (json.Length > 100000) throw new EmployeeRuleException("The draft is too large. Please shorten the text.");
                inv.DraftCiphertext = dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(json); inv.UpdatedAt = Now;
                if (inv.Purpose == "FILLUP")
                {
                    if (i.EmergencyContacts.Count > 10 || i.Education.Count > 30 || i.Employment.Count > 30 || i.References.Count > 20)
                        throw new EmployeeRuleException("The repeating-section limit has been reached.");
                    var form = await db.Set<ApplicantFillUpForm>().SingleAsync(f => f.ApplicationId == a.Id && f.DeletedAt == null, ct);
                    var hasDocument = await db.Set<ApplicantDocument>().AnyAsync(d => d.ApplicationId == a.Id && d.DeletedAt == null && d.Metadata != null && d.Metadata.Contains("CV"), ct);
                    form.Status = "FILLUP_IN_PROGRESS";
                    form.StartedAt ??= Now;
                    form.ProgressPercent = FillUpProgress(i, hasDocument);
                    Stamp(form, false);
                    AddHistory(a.Id, null, "FILLUP_INVITED", "FILLUP_IN_PROGRESS", "Candidate saved the employee fill-up draft.");
                }
                audit.Record("Recruitment draft",AuditAction.Update,a.Id,"Candidate draft saved",new{companyId=Company,purpose=inv.Purpose});return new CandidateSubmitResult { Success = true };
            }
            if (inv.Purpose == "APPLICATION")
            {
                if (operation != "submit") throw new EmployeeRuleException("Choose a valid action.");
                ClearPreHire(i); i.Id = a.Id; i.VacancyId = a.VacancyId; i.RowVersion = Convert.ToBase64String(a.RowVersion); i.Status = "NEW"; i.Reopen = false;
                if(string.IsNullOrWhiteSpace(i.MobileNo)||!System.Text.RegularExpressions.Regex.IsMatch(i.MobileNo,@"^[0-9+()\- ]{6,50}$"))throw new EmployeeRuleException("Enter a valid mobile number.");
                i.PrivacyNoticeVersion = "RECRUITMENT_V1";
                if (!await db.Set<ApplicantDocument>().AnyAsync(d => d.ApplicationId == a.Id && d.DeletedAt == null && d.Metadata != null && d.Metadata.Contains("CV"), ct))
                    throw new EmployeeRuleException("Upload your CV before submitting.");
                await ApplicantAsync(i, ct);
                await db.SaveChangesAsync(ct);
                var declaration=await db.Set<ApplicantDeclaration>().SingleAsync(d=>d.ApplicationId==a.Id&&d.DeletedAt==null,ct);
                declaration.SubmittedIpAddress=ip is null?null:ip[..Math.Min(ip.Length,45)];
                if(messaging!=null)await messaging.ApplicationReceivedAsync(Company,a,ct);
            }
            else if (inv.Purpose == "OFFER")
            {
                if (operation is not ("accept" or "decline") || !i.DataConsent) throw new EmployeeRuleException("Confirm you have reviewed the offer and choose your response.");
                var o = await db.Set<JobOffer>().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == a.Id && o.DeletedAt == null, ct);
                var offerOutcome = operation == "accept" ? "ACCEPTED" : "DECLINED";
                var preHireToken = await DecideOfferAsync(a, o, offerOutcome, i.Reason, ct);
                AddHistory(a.Id, o.Id, "SENT", offerOutcome, i.Reason);
                nextToken = preHireToken;
            }
            else if (inv.Purpose == "PREHIRE")
            {
                if (operation != "submit" || !i.DataConsent || string.IsNullOrWhiteSpace(i.IdentityNumber)||!i.DateOfBirth.HasValue) throw new EmployeeRuleException("Identity, date of birth and consent are required to submit pre-employment details.");
                if(!System.Text.RegularExpressions.Regex.IsMatch(i.IdentityNumber,"^[A-Za-z0-9-]{5,30}$"))throw new EmployeeRuleException("Use 5–30 letters, numbers or hyphens for your identity number.");
                var p = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == a.Id && p.DeletedAt == null, ct);
                i.Id = a.Id; i.VacancyId = a.VacancyId; await ValidateDuplicatesAsync(i, ct);
                if (i.DateOfBirth >= await TodayAsync(ct)) throw new EmployeeRuleException("Review your date of birth.");
                p.EncryptedNricOrPassport = protector.Encrypt(i.IdentityNumber); p.NricOrPassportBlindIndex = protector.BlindIndex(i.IdentityNumber);
                p.DateOfBirth = i.DateOfBirth; p.PassportExpiryDate = i.PassportExpiryDate; p.WorkPassType = i.WorkPassType; p.WorkPassExpiryDate = i.WorkPassExpiryDate; Stamp(p, false);
                foreach(var pair in new[]{(i.GenderId,"GENDER"),(i.RaceId,"RACE"),(i.ReligionId,"RELIGION"),(i.NationalityId,"NATIONALITY"),(i.MaritalStatusId,"MARITAL_STATUS"),(i.TaxResidencyId,"TAX_RESIDENCY")})await OptionalReference(pair.Item1,pair.Item2,ct);
                p.GenderId=i.GenderId;p.RaceId=i.RaceId;p.ReligionId=i.ReligionId;p.NationalityId=i.NationalityId;p.MaritalStatusId=i.MaritalStatusId;
                var s = await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s => s.ApplicationId == a.Id && s.DeletedAt == null, ct);
                var create = s == null; s ??= new ApplicantStatutoryInfo { ApplicationId = a.Id }; if (create) db.Add(s);
                if (!string.IsNullOrWhiteSpace(i.EpfNo)) s.EncryptedEpfNo = protector.Encrypt(i.EpfNo);
                if (!string.IsNullOrWhiteSpace(i.SocsoNo)) s.EncryptedSocsoNo = protector.Encrypt(i.SocsoNo);
                if (!string.IsNullOrWhiteSpace(i.EisNo)) s.EncryptedEisNo = protector.Encrypt(i.EisNo);
                if (!string.IsNullOrWhiteSpace(i.IncomeTaxNo)) s.EncryptedIncomeTaxNo = protector.Encrypt(i.IncomeTaxNo);
                s.TaxResidencyId=i.TaxResidencyId;Stamp(s, create);

                var declaration = await db.Set<ApplicantDeclaration>().SingleOrDefaultAsync(d => d.ApplicationId == a.Id && d.DeletedAt == null, ct);
                var newDec = declaration == null;
                declaration ??= new ApplicantDeclaration { ApplicationId = a.Id };
                if (newDec) db.Add(declaration);
                declaration.DataConsent = i.DataConsent;
                declaration.PrivacyNoticeVersion = "RECRUITMENT_PREHIRE_V1";
                declaration.SubmittedIpAddress = string.IsNullOrWhiteSpace(ip) ? null : ip[..Math.Min(ip.Length, 45)];
                declaration.SubmittedAt = Now;
                Stamp(declaration, newDec);

                if (i.EmergencyContacts.Count > 0)
                {
                    var retained = i.EmergencyContacts.Where(x => x.Id.HasValue && !string.IsNullOrWhiteSpace(x.ContactName)).Select(x => x.Id!.Value).ToArray();
                    foreach (var removed in await db.Set<ApplicantEmergencyContact>().Where(x => x.ApplicationId == a.Id && x.DeletedAt == null && !retained.Contains(x.Id)).ToListAsync(ct))
                    {
                        removed.DeletedAt = Now;
                        Stamp(removed, false);
                    }
                    var primarySet = false;
                    foreach (var row in i.EmergencyContacts.Where(x => !string.IsNullOrWhiteSpace(x.ContactName)))
                    {
                        if (row.RelationshipId.HasValue) await OptionalReference(row.RelationshipId, "RELATIONSHIP", ct);
                        var entity = row.Id.HasValue
                            ? await db.Set<ApplicantEmergencyContact>().SingleOrDefaultAsync(x => x.Id == row.Id && x.ApplicationId == a.Id && x.DeletedAt == null, ct)
                                ?? throw new EmployeeRuleException("An emergency contact entry is unavailable.")
                            : new ApplicantEmergencyContact { ApplicationId = a.Id };
                        if (!row.Id.HasValue) db.Add(entity);
                        entity.ContactName = row.ContactName!.Trim();
                        entity.RelationshipId = row.RelationshipId;
                        entity.Relationship = row.RelationshipId.HasValue ? await db.ReferenceValues.Where(r => r.Id == row.RelationshipId).Select(r => r.ValueName).FirstOrDefaultAsync(ct) : row.Relationship;
                        entity.ContactNo = row.ContactNo?.Trim();
                        entity.Email = row.Email?.Trim();
                        entity.IsPrimary = row.IsPrimary && !primarySet;
                        primarySet |= entity.IsPrimary;
                        Stamp(entity, !row.Id.HasValue);
                    }
                    if (!primarySet && await db.Set<ApplicantEmergencyContact>().AnyAsync(e => e.ApplicationId == a.Id && e.DeletedAt == null, ct))
                    {
                        var first = db.ChangeTracker.Entries<ApplicantEmergencyContact>().Select(e => e.Entity)
                            .FirstOrDefault(e => e.ApplicationId == a.Id && e.DeletedAt == null)
                            ?? await db.Set<ApplicantEmergencyContact>().FirstAsync(e => e.ApplicationId == a.Id && e.DeletedAt == null, ct);
                        first.IsPrimary = true;
                    }
                }

                if (i.BankId.HasValue)
                {
                    await OptionalReference(i.BankId, "BANK", ct);
                    if (string.IsNullOrWhiteSpace(i.BankAccountNumber)) throw new EmployeeRuleException("Enter a bank account number.");
                    if (string.IsNullOrWhiteSpace(i.BankAccountHolderName)) i.BankAccountHolderName = p.FullName;
                    await db.SaveChangesAsync(ct);
                    await AutoConvertPreHireToOnboardingAsync(a, inv.OfferId, i, ct);
                }

                AddHistory(a.Id, inv.OfferId, "ACCEPTED", "ACCEPTED", "Candidate submitted pre-employment details.");
            }
            else if (inv.Purpose == "FILLUP")
            {
                if (operation != "submit") throw new EmployeeRuleException("Choose a valid action.");
                var submittedDraft = JsonSerializer.SerializeToUtf8Bytes(i);
                if (submittedDraft.Length > 250000) throw new EmployeeRuleException("The submitted form is too large. Please shorten the text.");
                inv.DraftCiphertext = dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(submittedDraft);
                var form = await db.Set<ApplicantFillUpForm>().SingleAsync(f => f.ApplicationId == a.Id && f.DeletedAt == null, ct);
                var prior = form.Status;
                await SaveFillUpDataAsync(a, form, i, dataProtection, ip, ct);
                AddHistory(a.Id, null, prior, "FILLUP_SUBMITTED", $"Candidate submitted employee fill-up version {form.CurrentSubmissionVersion}.");
                if (messaging != null)
                {
                    await messaging.RecruiterNoticeAsync(Company, a, "FILLUP_SUBMITTED", $"fillup-submitted:{form.Id}:{form.CurrentSubmissionVersion}",
                        $"Employee fill-up form version {form.CurrentSubmissionVersion} was submitted for {a.ApplicationNo}. Review it in Recruitment Management.", ct);
                    await messaging.FillUpSubmittedAsync(Company, a, form.CurrentSubmissionVersion, ct);
                }
            }
            else throw new EmployeeRuleException("Invitation purpose is unavailable.");
            inv.ConsumedAt = Now;
            if(inv.Purpose != "FILLUP")inv.DraftCiphertext = null;
            inv.UpdatedAt = Now;
            return new CandidateSubmitResult { Success = true, NextToken = nextToken };
        }
        finally { publicCompany = null; }
    }, ct);

    private async Task AutoConvertPreHireToOnboardingAsync(JobApplication a, long? offerId, RecruitmentInput i, CancellationToken ct)
    {
        if (a.ConvertedEmployeeId.HasValue) return;
        var offer = offerId.HasValue
            ? await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.Id == offerId && o.ApplicationId == a.Id && o.DeletedAt == null, ct)
            : await db.Set<JobOffer>().SingleOrDefaultAsync(o => o.ApplicationId == a.Id && o.AcceptedAt != null && o.DeletedAt == null, ct);
        if (offer == null || !offer.ProposedStartDate.HasValue) return;

        var vacancy = await db.Set<JobVacancy>().SingleOrDefaultAsync(v => v.Id == a.VacancyId && v.CompanyId == a.AppliedCompanyId && v.DeletedAt == null, ct);
        if (vacancy == null) return;
        var filled = await db.Set<JobApplication>().CountAsync(app => app.VacancyId == vacancy.Id && app.ConvertedEmployeeId != null && app.DeletedAt == null, ct);
        if (filled >= vacancy.Openings) return;

        var personal = await db.Set<ApplicantPersonalDetail>().SingleOrDefaultAsync(p => p.ApplicationId == a.Id && p.DeletedAt == null, ct);
        if (personal == null || personal.EncryptedNricOrPassport == null || personal.NricOrPassportBlindIndex == null || !personal.DateOfBirth.HasValue) return;

        using var scope = lifecycle.ScopedContext(a.AppliedCompanyId, offer.CreatedBy ?? 1);

        var statutory = await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s => s.ApplicationId == a.Id && s.DeletedAt == null, ct);
        var effectiveProbation = offer.ProbationMonths;
        var statusId = await lifecycle.ReferenceAsync("EMPLOYMENT_STATUS", effectiveProbation == 0 ? "CONFIRMED" : "PROBATION", ct);
        var effectiveEmpType = offer.EmploymentTypeId ?? vacancy.EmploymentTypeId ?? await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "EMPLOYMENT_TYPE" && r.IsActive).Select(r => r.Id).FirstOrDefaultAsync(ct);
        var branchId = vacancy.BranchId ?? await db.BranchSites.Where(b => b.CompanyId == a.AppliedCompanyId && b.IsActive && b.DeletedAt == null).Select(b => b.Id).FirstOrDefaultAsync(ct);

        var education = await db.Set<ApplicantEducation>().AsNoTracking().Where(e => e.ApplicationId == a.Id && e.DeletedAt == null).ToListAsync(ct);
        var employment = await db.Set<ApplicantEmploymentHistory>().AsNoTracking().Where(e => e.ApplicationId == a.Id && e.DeletedAt == null).ToListAsync(ct);
        var emergency = await db.Set<ApplicantEmergencyContact>().AsNoTracking().Where(e => e.ApplicationId == a.Id && e.DeletedAt == null).OrderByDescending(e => e.IsPrimary).ToListAsync(ct);
        var address = string.Join(", ", new[] { personal.Address, personal.AddressCity, personal.AddressPostcode, personal.AddressState, personal.AddressCountry }.Where(v => !string.IsNullOrWhiteSpace(v)));

        var position = await db.Positions.AsNoTracking().SingleOrDefaultAsync(p => p.Id == offer.PositionId && p.CompanyId == a.AppliedCompanyId, ct);
        long? superiorId = null;
        if (position?.ReportsToPositionId != null)
        {
            superiorId = await db.Employees.Where(e => e.CompanyId == a.AppliedCompanyId && e.PositionId == position.ReportsToPositionId.Value && e.IsActive && e.DeletedAt == null).Select(e => (long?)e.Id).FirstOrDefaultAsync(ct);
        }
        if (!superiorId.HasValue && vacancy.HiringManagerId.HasValue)
        {
            var hm = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == vacancy.HiringManagerId.Value && e.CompanyId == a.AppliedCompanyId && e.IsActive && e.DeletedAt == null, ct);
            if (hm != null && (!position.ReportsToPositionId.HasValue || hm.PositionId == position.ReportsToPositionId.Value))
            {
                superiorId = hm.Id;
            }
        }
        if (!superiorId.HasValue)
        {
            superiorId = await db.Employees.Where(e => e.CompanyId == a.AppliedCompanyId && e.SuperiorId == null && e.IsActive && e.DeletedAt == null).Select(e => (long?)e.Id).FirstOrDefaultAsync(ct);
            if (!superiorId.HasValue)
            {
                superiorId = await db.Employees.Where(e => e.CompanyId == a.AppliedCompanyId && e.IsActive && e.DeletedAt == null).OrderByDescending(e => e.JobGrade.GradeLevel).Select(e => (long?)e.Id).FirstOrDefaultAsync(ct);
            }
        }

        var creationInput = new EmployeeCreationInput
        {
            Employment = new NewEmployeeEmployment
            {
                FullName = personal.FullName,
                PreferredName = personal.PreferredName,
                BranchId = branchId,
                PositionId = offer.PositionId,
                SuperiorId = superiorId,
                EmploymentTypeId = effectiveEmpType,
                DateOfJoining = offer.ProposedStartDate,
                StatusId = statusId,
                BasicSalary = offer.BasicSalary,
                ProbationEndDate = effectiveProbation == 0 ? null : offer.ProposedStartDate.Value.AddMonths(effectiveProbation),
                ConfirmationDate = effectiveProbation == 0 ? offer.ProposedStartDate : null
            },
            Personal = new NewEmployeePersonal
            {
                PassportExpiryDate = personal.PassportExpiryDate,
                WorkPassType = personal.WorkPassType,
                WorkPassExpiryDate = personal.WorkPassExpiryDate,
                DateOfBirth = personal.DateOfBirth,
                GenderId = personal.GenderId,
                RaceId = personal.RaceId,
                ReligionId = personal.ReligionId,
                NationalityId = personal.NationalityId,
                MaritalStatusId = personal.MaritalStatusId
            },
            Contact = new NewEmployeeContact
            {
                PersonalEmail = personal.PersonalEmail,
                MobileNumber = personal.MobileNo,
                CurrentAddress = address,
                PermanentAddress = personal.PermanentAddress ?? address,
                PermanentSameAsCurrent = string.IsNullOrWhiteSpace(personal.PermanentAddress) || personal.PermanentAddress == address
            },
            Bank = new NewEmployeeBank
            {
                BankId = i.BankId,
                AccountHolder = i.BankAccountHolderName ?? personal.FullName,
                AccountNumber = i.BankAccountNumber
            },
            EmergencyContacts = emergency.Select(val => new NewEmployeeEmergencyContact
            {
                ContactName = val.ContactName,
                RelationshipId = val.RelationshipId,
                ContactNumber = val.ContactNo,
                Email = val.Email
            }).ToList(),
            PrimaryEmergencyContact = emergency.FindIndex(val => val.IsPrimary) is var pri && pri >= 0 ? pri : 0,
            Education = education.Select(val => new NewEmployeeEducation
            {
                SourceApplicantEducationId = val.Id,
                EducationLevelId = val.EducationLevelId,
                Institution = val.Institution,
                FieldOfStudy = val.FieldOfStudy,
                GradeOrCgpa = val.GradeOrCgpa,
                StartYear = val.StartYear,
                EndYear = val.EndYear
            }).ToList(),
            EmploymentHistory = employment.Select(val => new NewEmployeePreviousEmployment
            {
                SourceApplicantEmploymentHistoryId = val.Id,
                CompanyName = val.CompanyName,
                Position = val.Position,
                StartDate = val.StartDate,
                EndDate = val.EndDate,
                LastSalary = val.LastSalary,
                ReasonForLeaving = val.ReasonForLeaving
            }).ToList(),
            AcknowledgeDuplicate = i.AcknowledgeDuplicate,
            DuplicateAcknowledgementToken = i.DuplicateAcknowledgementToken
        };

        EmployeeCreationResult result;
        try
        {
            result = await employeeCreation.CreateAsync(creationInput, ct, new EmployeeCreationOptions(
                "Candidate pre-hire self-service conversion", "PREHIRE_PORTAL",
                new PreparedIdentity(personal.EncryptedNricOrPassport, personal.NricOrPassportBlindIndex),
                statutory is null ? null : new PreparedStatutory(statutory.EncryptedEpfNo, statutory.EncryptedSocsoNo, statutory.EncryptedEisNo, statutory.EncryptedIncomeTaxNo, statutory.TaxResidencyId)));
        }
        catch (Exception ex)
        {
            audit.Record("Recruitment", AuditAction.Update, a.Id,
                $"Candidate pre-employment details saved; employee conversion pending HR review: {ex.Message}",
                new { companyId = a.AppliedCompanyId, applicationId = a.Id, error = ex.Message });
            return;
        }

        var onboarding = await db.Set<OnboardingCase>().Where(val => val.ApplicationId == a.Id && val.DeletedAt == null).ToListAsync(ct);
        var onboardingCase = onboarding.SingleOrDefault();
        if (onboardingCase == null)
        {
            onboardingCase = new OnboardingCase
            {
                ApplicationId = a.Id,
                OnboardingNo = await lifecycle.NumberAsync("ONBOARDING_NO", "ONB", ct),
                AssignedHrUserId = offer.CreatedBy ?? 1,
                StatusId = await lifecycle.ReferenceAsync("ONBOARDING_STATUS", "IN_PROGRESS", ct)
            };
            db.Add(onboardingCase);
            Stamp(onboardingCase, true);
        }
        else
        {
            Stamp(onboardingCase, false);
        }

        onboardingCase.EmployeeId = result.EmployeeId;
        onboardingCase.StartDate = offer.ProposedStartDate.Value;
        a.ConvertedEmployeeId = result.EmployeeId;
        a.ConvertedAt = Now;
        await MoveApplicationAsync(a, "HIRED", null, ct);
        Stamp(a, false);
        Stamp(offer, false);
        await db.SaveChangesAsync(ct);
        await EnsureOnboardingTasksAsync(onboardingCase, ct);
        await FulfilRequisitionAsync(vacancy.RequisitionId, ct);
        if (filled + 1 >= vacancy.Openings)
        {
            vacancy.StatusId = await lifecycle.ReferenceAsync("VACANCY_STATUS", "CLOSED", ct);
            vacancy.IsActive = false;
            Stamp(vacancy, false);
        }
        audit.Record("JobApplication", AuditAction.Update, a.Id,
            "Candidate completed pre-hire information and was automatically converted to employee and transferred to onboarding.",
            new { employeeId = result.EmployeeId, offerId = offer.Id, companyId = a.AppliedCompanyId, vacancyId = vacancy.Id });
    }
    private static void ClearPreHire(RecruitmentInput i)
    { i.IdentityNumber = i.EpfNo = i.SocsoNo = i.EisNo = i.IncomeTaxNo = i.WorkPassType = null; i.DateOfBirth = i.PassportExpiryDate = i.WorkPassExpiryDate = null; i.TaxResidencyId = i.GenderId = i.RaceId = i.ReligionId = i.NationalityId = i.MaritalStatusId = null; i.BankId = null; i.BankAccountNumber = i.BankAccountHolderName = null; }

    public Task<bool> AddCandidateDocumentAsync(string token, StoredRecruitmentFile file, string? documentKind, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        var (inv, app) = await InvitationAsync(token, ct);
        publicCompany=app.AppliedCompanyId;
        try
        {
            if (inv.Purpose is not ("APPLICATION" or "FILLUP")) throw new EmployeeRuleException("Document uploads are unavailable for this invitation.");
            var limit = inv.Purpose == "FILLUP" ? 10 : 5;
            if (await db.Set<ApplicantDocument>().CountAsync(d => d.ApplicationId == app.Id && d.DeletedAt == null, ct) >= limit) throw new EmployeeRuleException($"At most {limit} documents are allowed. Contact HR for replacements.");
            var kind=(documentKind??"").Trim().ToUpperInvariant();
            if(kind is not ("CV" or "SUPPORTING"))throw new EmployeeRuleException("Choose whether this file is the current CV or a supporting document.");
            db.Add(new ApplicantDocument { ApplicationId = app.Id, FileObjectKey = file.Key, Checksum = file.Checksum,
                Metadata = JsonSerializer.Serialize(new { kind, fileName=file.Name, contentType=file.ContentType, scan=file.Scan }), UploadedAt = Now, CreatedAt = Now });
            audit.Record("Applicant document",AuditAction.Create,app.Id,"Candidate uploaded a document",new{companyId=app.AppliedCompanyId,kind,scan=file.Scan});
            return true;
        }
        finally { publicCompany=null; }
    }, ct);
}
