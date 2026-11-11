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
    RecruitmentInput? ApplicationInput = null, bool IsPreview = false, long CompanyId = 0,
    string? SalaryFrequency = null, int? ProbationMonths = null, DateOnly? ContractEndDate = null,
    string? SpecialTerms = null, string? OfferDocumentHtml = null);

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
            ?? throw new EmployeeRuleException("Employee fill-up form is unavailable in this company.");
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
            ?? throw new EmployeeRuleException("This application is unavailable in this company.");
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

                    // Skip slots that are already in the past
                    if (slotStartOffset <= DateTimeOffset.UtcNow) continue;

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

                if (slotStartOffset <= DateTimeOffset.UtcNow)
                    throw new EmployeeRuleException("This time slot has already passed. Please select an upcoming slot.");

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
            if (latestInv == null || (latestInv.RevokedAt != null && form?.Status is not ("READY_FOR_INTERVIEW" or "FILLUP_READY")))
                throw new EmployeeRuleException("This preview link has been revoked or expired.");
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
        input.BankAccountNumber = MaskTrailing4(input.BankAccountNumber);
        input.EpfNo = MaskTrailing4(input.EpfNo);
        input.SocsoNo = MaskTrailing4(input.SocsoNo);
        input.IncomeTaxNo = MaskTrailing4(input.IncomeTaxNo);
        input.EisNo = MaskTrailing4(input.EisNo);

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
                PrivacyNoticeVersion = inv.Purpose == "PREHIRE" ? "RECRUITMENT_PREHIRE_V1" : "RECRUITMENT_V1"
            };
        var applicationInput = inv.Purpose == "FILLUP" ? await BuildFillUpInputAsync(app, ct) : null;
        if (inv.DraftCiphertext != null)
        {
            try { input = JsonSerializer.Deserialize<RecruitmentInput>(dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Unprotect(inv.DraftCiphertext)) ?? input; }
            catch (Exception e) when (e is System.Security.Cryptography.CryptographicException or JsonException)
            { throw new EmployeeRuleException("The saved draft cannot be opened safely. Contact HR to review the record and encryption keys; your saved information has not been overwritten."); }
        }
        else if (inv.Purpose == "FILLUP" && applicationInput != null)
        {
            input = applicationInput;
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
        if (inv.Purpose == "PREHIRE")
        {
            if (!input.DateOfBirth.HasValue) input.DateOfBirth = p.DateOfBirth;
            if (!input.PassportExpiryDate.HasValue) input.PassportExpiryDate = p.PassportExpiryDate;
            if (string.IsNullOrWhiteSpace(input.WorkPassType)) input.WorkPassType = p.WorkPassType;
            if (!input.WorkPassExpiryDate.HasValue) input.WorkPassExpiryDate = p.WorkPassExpiryDate;
            if (!input.GenderId.HasValue) input.GenderId = p.GenderId;
            if (!input.RaceId.HasValue) input.RaceId = p.RaceId;
            if (!input.ReligionId.HasValue) input.ReligionId = p.ReligionId;
            if (!input.NationalityId.HasValue) input.NationalityId = p.NationalityId;
            if (!input.MaritalStatusId.HasValue) input.MaritalStatusId = p.MaritalStatusId;

            static string? CleanDecrypted(string? val) =>
                string.IsNullOrWhiteSpace(val) || val == "Not provided" || val.StartsWith("Protected value unavailable", StringComparison.Ordinal)
                    ? null
                    : val;

            if (string.IsNullOrWhiteSpace(input.IdentityNumber) && p.EncryptedNricOrPassport != null)
            {
                input.IdentityNumber = CleanDecrypted(protector.DecryptForAuthorizedView(p.EncryptedNricOrPassport));
            }

            var statutory = await db.Set<ApplicantStatutoryInfo>().AsNoTracking()
                .SingleOrDefaultAsync(s => s.ApplicationId == app.Id && s.DeletedAt == null, ct);
            if (statutory != null)
            {
                if (!input.TaxResidencyId.HasValue) input.TaxResidencyId = statutory.TaxResidencyId;
                if (string.IsNullOrWhiteSpace(input.BankAccountHolderName)) input.BankAccountHolderName = statutory.AccountHolderName ?? p.FullName;
                if (string.IsNullOrWhiteSpace(input.EpfNo) && statutory.EncryptedEpfNo != null) input.EpfNo = CleanDecrypted(protector.DecryptForAuthorizedView(statutory.EncryptedEpfNo));
                if (string.IsNullOrWhiteSpace(input.SocsoNo) && statutory.EncryptedSocsoNo != null) input.SocsoNo = CleanDecrypted(protector.DecryptForAuthorizedView(statutory.EncryptedSocsoNo));
                if (string.IsNullOrWhiteSpace(input.EisNo) && statutory.EncryptedEisNo != null) input.EisNo = CleanDecrypted(protector.DecryptForAuthorizedView(statutory.EncryptedEisNo));
                if (string.IsNullOrWhiteSpace(input.IncomeTaxNo) && statutory.EncryptedIncomeTaxNo != null) input.IncomeTaxNo = CleanDecrypted(protector.DecryptForAuthorizedView(statutory.EncryptedIncomeTaxNo));
                if (!input.BankId.HasValue && statutory.BankId.HasValue)
                {
                    input.BankId = statutory.BankId;
                    input.BankName = await db.ReferenceValues.Where(r => r.Id == statutory.BankId.Value).Select(r => r.ValueName).FirstOrDefaultAsync(ct);
                }
                if (string.IsNullOrWhiteSpace(input.BankAccountNumber) && statutory.EncryptedBankAccountNo != null)
                {
                    input.BankAccountNumber = CleanDecrypted(protector.DecryptForAuthorizedView(statutory.EncryptedBankAccountNo));
                }
            }

            if (input.EmergencyContacts.Count == 0)
            {
                var emergency = await db.Set<ApplicantEmergencyContact>().AsNoTracking()
                    .Where(e => e.ApplicationId == app.Id && e.DeletedAt == null)
                    .Select(e => new EmergencyContactInput { Id = e.Id, ContactName = e.ContactName, Relationship = e.Relationship, RelationshipId = e.RelationshipId, ContactNo = e.ContactNo, Email = e.Email, IsPrimary = e.IsPrimary })
                    .ToListAsync(ct);
                input.EmergencyContacts = emergency.Count > 0 ? emergency : [new EmergencyContactInput { IsPrimary = true }];
            }
            if (input.Dependants.Count == 0)
            {
                var deps = await db.Set<ApplicantDependent>().AsNoTracking()
                    .Where(d => d.ApplicationId == app.Id && d.DeletedAt == null)
                    .Select(d => new DependantInput { Id = d.Id, FullName = d.FullName, RelationshipId = d.RelationshipId, DateOfBirth = d.DateOfBirth })
                    .ToListAsync(ct);
                input.Dependants = deps.Count > 0 ? deps : [new DependantInput()];
            }
            if (string.IsNullOrWhiteSpace(input.BankAccountHolderName))
            {
                input.BankAccountHolderName = p.FullName;
            }
        }
        var offer = inv.OfferId.HasValue ? await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == inv.OfferId && o.ApplicationId == app.Id, ct) : null;
        string? offerHtml = null;
        if (offer != null && inv.Purpose == "OFFER")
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
            employment, documentCount, fillUp?.Status, fillUp?.CorrectionReason, inv.ExpiresAt, fillUp?.CurrentSubmissionVersion ?? 0,
            applicationInput, CompanyId: app.AppliedCompanyId,
            SalaryFrequency: offer?.SalaryFrequency, ProbationMonths: offer?.ProbationMonths,
            ContractEndDate: offer?.ContractEndDate, SpecialTerms: offer?.SpecialTerms, OfferDocumentHtml: offerHtml);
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
                if (operation is not ("draft" or "submit")) throw new EmployeeRuleException("Use Save draft or Submit to HR for this application form.");
                i.PrivacyNoticeVersion = "RECRUITMENT_FILLUP_V1";
            }
            if (inv.Purpose is "APPLICATION")
            {
                var applicationEmail = await db.Set<ApplicantPersonalDetail>().Where(p => p.ApplicationId == a.Id && p.DeletedAt == null).Select(p => p.PersonalEmail).SingleAsync(ct);
                if (RecruitmentRules.Email(i.PersonalEmail) != RecruitmentRules.Email(applicationEmail))
                    throw new EmployeeRuleException("The application email cannot be changed through this link. Contact HR.");
            }
            if (operation == "draft" && inv.Purpose != "OFFER")
            {
                if (inv.Purpose == "APPLICATION") ClearPreHire(i);
                var json = JsonSerializer.SerializeToUtf8Bytes(i);
                if (json.Length > 250000) throw new EmployeeRuleException("The draft is too large. Please shorten the text.");
                inv.DraftCiphertext = dataProtection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(json); inv.UpdatedAt = Now;
                if (inv.Purpose == "FILLUP")
                {
                    if (i.EmergencyContacts.Count > 10 || i.Education.Count > 30 || i.Employment.Count > 30 || i.References.Count > 20)
                        throw new EmployeeRuleException("The repeating-section limit has been reached.");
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
                if (operation != "submit" || !i.DataConsent || string.IsNullOrWhiteSpace(i.IdentityNumber) || !i.DateOfBirth.HasValue)
                    throw new EmployeeRuleException("Identity, date of birth and consent are required to submit pre-employment details.");
                if (string.IsNullOrWhiteSpace(i.FullName) || string.IsNullOrWhiteSpace(i.MobileNo) || string.IsNullOrWhiteSpace(i.Address))
                    throw new EmployeeRuleException("Full name, mobile number, and current address are required.");
                if (!System.Text.RegularExpressions.Regex.IsMatch(i.IdentityNumber.Trim(), "^[A-Za-z0-9-]{5,30}$"))
                    throw new RecruitmentFieldRuleException("Input.IdentityNumber", "Use 5–30 letters, numbers or hyphens for your identity number.");
                var p = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == a.Id && p.DeletedAt == null, ct);
                i.Id = a.Id; i.VacancyId = a.VacancyId; i.PersonalEmail = p.PersonalEmail;
                await ValidateDuplicatesAsync(i, ct);
                var today = await TodayAsync(ct);
                if (i.DateOfBirth >= today || i.DateOfBirth < new DateOnly(1900, 1, 1))
                    throw new RecruitmentFieldRuleException("Input.DateOfBirth", "Review your date of birth.");

                var resolvedBankId = await ResolveBankIdAsync(i.BankName, i.BankId, a.AppliedCompanyId, ct);
                if (resolvedBankId <= 0)
                    throw new RecruitmentFieldRuleException("Input.BankId", "Enter your bank for salary disbursement.");
                i.BankId = resolvedBankId;
                await ValidateRefAsync(i.BankId, "BANK", ct);
                var rawBankNo = i.BankAccountNumber?.Trim() ?? "";
                var bankDigits = string.Concat(rawBankNo.Where(char.IsDigit));
                if (string.IsNullOrWhiteSpace(rawBankNo) || !System.Text.RegularExpressions.Regex.IsMatch(rawBankNo, "^[0-9 -]+$") || bankDigits.Length is < 4 or > 40)
                    throw new RecruitmentFieldRuleException("Input.BankAccountNumber", "Enter a valid bank account number (4–40 digits, spaces or hyphens).");

                var validEmergencyRows = i.EmergencyContacts.Where(x => !string.IsNullOrWhiteSpace(x.ContactName)).ToList();
                if (validEmergencyRows.Count == 0)
                    throw new RecruitmentFieldRuleException("Input.EmergencyContacts", "Add at least one emergency contact with a name, relationship, and valid phone number.");
                foreach (var row in validEmergencyRows)
                {
                    if (!row.RelationshipId.HasValue || row.RelationshipId.Value <= 0
                        || string.IsNullOrWhiteSpace(row.ContactNo)
                        || !System.Text.RegularExpressions.Regex.IsMatch(row.ContactNo.Trim(), @"^[0-9+()\- ]{6,50}$")
                        || row.ContactNo.Count(char.IsDigit) < 6)
                        throw new RecruitmentFieldRuleException("Input.EmergencyContacts", "Complete each emergency contact with a name, relationship and valid phone number.");
                    await ValidateRefAsync(row.RelationshipId, "RELATIONSHIP", ct);
                }

                var validDependantRows = i.Dependants.Where(x => !string.IsNullOrWhiteSpace(x.FullName)).ToList();
                foreach (var dep in validDependantRows)
                {
                    if (!dep.RelationshipId.HasValue || dep.RelationshipId.Value <= 0 || !dep.DateOfBirth.HasValue || dep.DateOfBirth.Value > today)
                        throw new EmployeeRuleException("Complete each dependant entry with a name, relationship, and valid date of birth.");
                    await ValidateRefAsync(dep.RelationshipId, "RELATIONSHIP", ct);
                    if (!string.IsNullOrWhiteSpace(dep.IcOrPassport) && !System.Text.RegularExpressions.Regex.IsMatch(dep.IcOrPassport.Trim(), "^[A-Za-z0-9-]{5,30}$"))
                        throw new EmployeeRuleException("A dependant's NRIC or passport number must be 5–30 letters, digits or hyphens.");
                }

                p.FullName = i.FullName.Trim();
                p.PreferredName = string.IsNullOrWhiteSpace(i.PreferredName) ? null : i.PreferredName.Trim();
                p.MobileNo = i.MobileNo.Trim();
                p.Address = i.Address.Trim();
                p.AddressCity = i.AddressCity?.Trim();
                p.AddressPostcode = i.AddressPostcode?.Trim();
                p.AddressState = i.AddressState?.Trim();
                p.AddressCountry = i.AddressCountry?.Trim();
                p.PermanentAddress = string.IsNullOrWhiteSpace(i.PermanentAddress) ? p.Address : i.PermanentAddress.Trim();
                p.EncryptedNricOrPassport = protector.Encrypt(i.IdentityNumber.Trim().ToUpperInvariant());
                p.NricOrPassportBlindIndex = protector.BlindIndex(i.IdentityNumber.Trim().ToUpperInvariant());
                p.DateOfBirth = i.DateOfBirth;
                p.PassportExpiryDate = i.PassportExpiryDate;
                p.WorkPassType = i.WorkPassType?.Trim();
                p.WorkPassExpiryDate = i.WorkPassExpiryDate;
                foreach (var pair in new[] { (i.GenderId, "GENDER"), (i.RaceId, "RACE"), (i.ReligionId, "RELIGION"), (i.NationalityId, "NATIONALITY"), (i.MaritalStatusId, "MARITAL_STATUS"), (i.TaxResidencyId, "TAX_RESIDENCY") })
                    await OptionalReference(pair.Item1, pair.Item2, ct);
                p.GenderId = i.GenderId; p.RaceId = i.RaceId; p.ReligionId = i.ReligionId; p.NationalityId = i.NationalityId; p.MaritalStatusId = i.MaritalStatusId;
                p.DependentsCount = validDependantRows.Count;
                Stamp(p, false);

                var s = await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s => s.ApplicationId == a.Id && s.DeletedAt == null, ct);
                var create = s == null; s ??= new ApplicantStatutoryInfo { ApplicationId = a.Id }; if (create) db.Add(s);
                if (!string.IsNullOrWhiteSpace(i.EpfNo)) s.EncryptedEpfNo = protector.Encrypt(i.EpfNo.Trim());
                if (!string.IsNullOrWhiteSpace(i.SocsoNo)) s.EncryptedSocsoNo = protector.Encrypt(i.SocsoNo.Trim());
                if (!string.IsNullOrWhiteSpace(i.EisNo)) s.EncryptedEisNo = protector.Encrypt(i.EisNo.Trim());
                if (!string.IsNullOrWhiteSpace(i.IncomeTaxNo)) s.EncryptedIncomeTaxNo = protector.Encrypt(i.IncomeTaxNo.Trim());
                s.TaxResidencyId = i.TaxResidencyId;
                s.BankId = i.BankId;
                s.AccountHolderName = string.IsNullOrWhiteSpace(i.BankAccountHolderName) ? p.FullName : i.BankAccountHolderName.Trim();
                s.EncryptedBankAccountNo = protector.Encrypt(bankDigits);
                s.BankAccountNoLast4 = bankDigits[^4..];
                s.PrehireSubmittedAt = Now;
                Stamp(s, create);

                var declaration = await db.Set<ApplicantDeclaration>().SingleOrDefaultAsync(d => d.ApplicationId == a.Id && d.DeletedAt == null, ct);
                var newDec = declaration == null;
                declaration ??= new ApplicantDeclaration { ApplicationId = a.Id };
                if (newDec) db.Add(declaration);
                declaration.DataConsent = i.DataConsent;
                declaration.PrivacyNoticeVersion = "RECRUITMENT_PREHIRE_V1";
                declaration.SubmittedIpAddress = string.IsNullOrWhiteSpace(ip) ? null : ip[..Math.Min(ip.Length, 45)];
                declaration.SubmittedAt = Now;
                Stamp(declaration, newDec);

                var retainedEmergency = validEmergencyRows.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToArray();
                foreach (var removed in await db.Set<ApplicantEmergencyContact>().Where(x => x.ApplicationId == a.Id && x.DeletedAt == null && !retainedEmergency.Contains(x.Id)).ToListAsync(ct))
                {
                    removed.DeletedAt = Now;
                    Stamp(removed, false);
                }
                var primarySet = false;
                foreach (var row in validEmergencyRows)
                {
                    var entity = row.Id.HasValue
                        ? await db.Set<ApplicantEmergencyContact>().SingleOrDefaultAsync(x => x.Id == row.Id && x.ApplicationId == a.Id && x.DeletedAt == null, ct)
                            ?? throw new EmployeeRuleException("An emergency contact entry is unavailable.")
                        : new ApplicantEmergencyContact { ApplicationId = a.Id };
                    if (!row.Id.HasValue) db.Add(entity);
                    entity.ContactName = row.ContactName!.Trim();
                    entity.RelationshipId = row.RelationshipId;
                    entity.Relationship = await db.ReferenceValues.Where(r => r.Id == row.RelationshipId).Select(r => r.ValueName).SingleAsync(ct);
                    entity.ContactNo = row.ContactNo!.Trim();
                    entity.Email = row.Email?.Trim();
                    entity.IsPrimary = row.IsPrimary && !primarySet;
                    primarySet |= entity.IsPrimary;
                    Stamp(entity, !row.Id.HasValue);
                }
                if (!primarySet)
                {
                    var first = db.ChangeTracker.Entries<ApplicantEmergencyContact>().Select(e => e.Entity)
                        .FirstOrDefault(e => e.ApplicationId == a.Id && e.DeletedAt == null)
                        ?? await db.Set<ApplicantEmergencyContact>().FirstAsync(e => e.ApplicationId == a.Id && e.DeletedAt == null, ct);
                    first.IsPrimary = true;
                }

                // Save Family / Dependants into dbo.applicant_dependents
                var retainedDeps = validDependantRows.Where(x => x.Id.HasValue).Select(x => x.Id!.Value).ToArray();
                foreach (var removedDep in await db.Set<ApplicantDependent>().Where(x => x.ApplicationId == a.Id && x.DeletedAt == null && !retainedDeps.Contains(x.Id)).ToListAsync(ct))
                {
                    removedDep.DeletedAt = Now;
                    Stamp(removedDep, false);
                }
                foreach (var dep in validDependantRows)
                {
                    var depEntity = dep.Id.HasValue
                        ? await db.Set<ApplicantDependent>().SingleOrDefaultAsync(x => x.Id == dep.Id && x.ApplicationId == a.Id && x.DeletedAt == null, ct)
                            ?? throw new EmployeeRuleException("A dependant entry is unavailable.")
                        : new ApplicantDependent { ApplicationId = a.Id };
                    if (!dep.Id.HasValue) db.Add(depEntity);
                    depEntity.FullName = dep.FullName!.Trim();
                    depEntity.RelationshipId = dep.RelationshipId;
                    depEntity.DateOfBirth = dep.DateOfBirth;
                    if (!string.IsNullOrWhiteSpace(dep.IcOrPassport))
                        depEntity.EncryptedIcOrPassport = protector.Encrypt(dep.IcOrPassport.Trim().ToUpperInvariant());
                    Stamp(depEntity, !dep.Id.HasValue);
                }

                await db.SaveChangesAsync(ct);
                AddHistory(a.Id, inv.OfferId, "ACCEPTED", "ACCEPTED", "Candidate submitted pre-employment details (ready for HR account creation and conversion).");
                if (messaging != null)
                {
                    await messaging.RecruiterNoticeAsync(a.AppliedCompanyId, a, "PREHIRE_SUBMITTED", $"prehire-submitted:{a.Id}:{inv.OfferId}",
                        $"Candidate {p.FullName} ({a.ApplicationNo}) has submitted their Pre-Employment Information Form (personal, address, bank, statutory, emergency contacts, and family/dependants). Open Job Offers -> Convert to employee to create their company email and HRMS account.", ct,new Dictionary<string,string>{{"CandidateName",p.FullName},{"ReviewInstructions","Open Job Offers → Convert to employee to create their company email and HRMS account."}});
                }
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
                        $"Employee fill-up form version {form.CurrentSubmissionVersion} was submitted for {a.ApplicationNo}. Review it in Recruitment Management.", ct,new Dictionary<string,string>{{"SubmissionVersion",form.CurrentSubmissionVersion.ToString()}});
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
