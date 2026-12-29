using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record RecruitmentMail(string To, string Subject, string Body, string? Calendar = null, string? PasswordSetupEmail = null,
    long? NotificationUserId = null, string? NotificationEntityType = null, long? NotificationEntityId = null,
    string? NotificationState = null, bool NotificationAction = false,
    string? Html = null, IReadOnlyDictionary<string,string>? TemplateValues = null, string? TemplateKey = null, long? TemplateVersionId = null, bool TemplateResolved = false,
    string? Culture = null, IReadOnlyList<Guid>? InlineImageIds = null,
    string? AttachmentFileKey = null, string? AttachmentFileName = null, string? AttachmentChecksum = null);

// Coalesces outbox wake-ups so a newly queued message is picked up promptly without
// continuously polling the database. A periodic fallback in the worker still handles
// process restarts and notifications that arrive before their transaction commits.
public sealed class RecruitmentOutboxSignal
{
    private readonly Channel<byte> pending = Channel.CreateBounded<byte>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false
    });

    public void Notify() => pending.Writer.TryWrite(0);

    public async Task<bool> WaitAsync(TimeSpan fallback, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(fallback);
        try
        {
            await pending.Reader.ReadAsync(timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}

// Token-bearing messages are encrypted at rest. Neither tokens nor message bodies enter logs/audits.
public sealed class RecruitmentMessaging(HrmsDbContext db, IDataProtectionProvider protection,
    RecruitmentSettings settings, RecruitmentOutboxSignal? outboxSignal = null, IHrmsEmailSender? emailSender = null, EmailTemplateRenderer? templates = null,
    IHttpContextAccessor? http = null, IRecruitmentFileStorage? fileStorage = null)
{
    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
    public void NotifyOutbox() => outboxSignal?.Notify();

    public async Task QueueAsync(long company, long? application, string template, string key, RecruitmentMail mail, CancellationToken ct)
    {
        if (await db.Set<RecruitmentEmail>().AnyAsync(x => x.DeduplicationKey == key, ct)) return;
        if (mail.NotificationUserId.HasValue && await db.NotificationPreferences.AnyAsync(p => p.UserId == mail.NotificationUserId
            && p.CompanyId == company && p.Category == "recruitment" && (!p.EmailEnabled || (template == "DECISION_OVERDUE_REMINDER" && !p.RemindersEnabled)), ct)) return;
        mail=await ApplyTemplateAsync(template,mail,ct,company);
        db.Add(new RecruitmentEmail { CompanyId = company, ApplicationId = application, TemplateCode = template,
            DeduplicationKey = key, Payload = protection.CreateProtector("Recruitment.Email.v1").Protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(mail))),
            Status = mail.InlineImageIds is { Count: > 0 } ? "PENDING_INLINE" : "PENDING",
            NextAttemptAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
        outboxSignal?.Notify();
    }
    private async Task<RecruitmentMail> ApplyTemplateAsync(string code,RecruitmentMail mail,CancellationToken ct,long? company)
    {
        if(mail.TemplateResolved)return mail;
        var key=mail.TemplateKey??EmailTemplateCatalog.RecruitmentKey(code,mail.NotificationUserId.HasValue);
        if(templates!=null && EmailTemplateCatalog.All.Any(d=>d.Code==key))
        {
            // The message goes out in the recipient's language (their saved preference, or the
            // candidate's own browser language when they triggered it themselves); otherwise English.
            var culture=mail.Culture??await RecipientCultureAsync(mail,ct);
            var rendered=await templates.RenderAsync(key,mail.TemplateValues??new Dictionary<string,string>(),ct,company,culture);
            var imageIds=rendered.Images is{Count:>0}?rendered.Images.Select(x=>x.Id).ToArray():null;
            mail=mail with{Subject=rendered.Subject,Body=rendered.Text,Html=rendered.Html,TemplateVersionId=rendered.VersionId,TemplateKey=key,Culture=culture,InlineImageIds=imageIds};
        }
        // Never persist a second copy of runtime values; resolved text/HTML stays in the existing encrypted payload.
        return mail with{TemplateValues=null,TemplateResolved=true};
    }
    private async Task<string?> RecipientCultureAsync(RecruitmentMail mail,CancellationToken ct)
    {
        var saved=await EmailLanguage.ResolveAsync(db,mail.NotificationUserId,mail.To,ct);
        if(saved!=null||mail.NotificationUserId.HasValue)return saved;
        // External candidates have no account. When the candidate's own action on a public
        // recruitment page queues the message, that request's language is theirs.
        var path=http?.HttpContext?.Request.Path??PathString.Empty;
        return path.StartsWithSegments("/Recruitment")||path.StartsWithSegments("/careers")?EmailLanguage.NonDefault(AppCultures.Current):null;
    }
    public async Task<string> InviteAsync(long company, JobApplication app, string purpose, JobOffer? offer, CancellationToken ct)
    {
        // Validate before revoking an existing invitation. A localhost URL works only on
        // the HRMS host and must never be emailed to a candidate by mistake.
        _ = settings.PublicUrl(string.Empty);
        if (app.ArchivedAt != null) throw new EmployeeRuleException("Restore the application before sending an invitation.");
        var person = await db.Set<ApplicantPersonalDetail>().SingleAsync(x => x.ApplicationId == app.Id && x.DeletedAt == null, ct);
        if (string.IsNullOrWhiteSpace(person.PersonalEmail)) throw new EmployeeRuleException("Record the candidate's personal email first.");
        var now = DateTimeOffset.UtcNow;
        var old = await db.Set<ApplicationInvitation>().Where(x => x.ApplicationId == app.Id && x.Purpose == purpose && x.RevokedAt == null && x.ConsumedAt == null).ToListAsync(ct);
        if (old.Any(x => x.LastSentAt > now.AddMinutes(-2))) throw new EmployeeRuleException("Please wait two minutes before resending this invitation.");
        foreach (var row in old) { row.RevokedAt = now; row.UpdatedAt = now; }
        foreach(var mail in await db.Set<RecruitmentEmail>().Where(m=>m.ApplicationId==app.Id&&m.TemplateCode==purpose&&(m.Status=="PENDING"||m.Status=="FAILED")).ToListAsync(ct)){mail.Status="CANCELLED";mail.UpdatedAt=now;}
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var url = "{{RECRUITMENT_PUBLIC_URL}}/Recruitment/Candidate?token=" + Uri.EscapeDataString(token);
        var days = await settings.NumberAsync(company, "RECRUITMENT_INVITATION_DAYS", 7, 1, 30, ct);
        var invitation = new ApplicationInvitation { ApplicationId = app.Id, OfferId = offer?.Id, Purpose = purpose,
            TokenHash = Hash(token), ExpiresAt = now.AddDays(days), LastSentAt = now, CreatedAt = now };
        if(purpose=="OFFER"&&offer?.ExpiryDate is {} expiry)
        {
            var zone=CompanyTimeService.Resolve(await db.Companies.Where(c=>c.Id==company).Select(c=>c.Timezone).SingleAsync(ct));
            var midnight=expiry.AddDays(1).ToDateTime(TimeOnly.MinValue);
            var deadline=new DateTimeOffset(midnight,zone.GetUtcOffset(midnight));
            if(deadline<invitation.ExpiresAt)invitation.ExpiresAt=deadline;
        }
        db.Add(invitation);
        string subject;
        string body;
        var fields=new Dictionary<string,string>{{"CandidateName",person.FullName??"Candidate"},{"ActionLink",url},{"ExpiryDays",days.ToString()}};
        if (purpose == "OFFER")
        {
            var targetPosId = offer?.PositionId;
            var positionTitle = targetPosId.HasValue
                ? await db.Positions.Where(p => p.Id == targetPosId.Value).Select(p => p.PositionTitle).FirstOrDefaultAsync(ct)
                : await (from v in db.Set<JobVacancy>() where v.Id == app.VacancyId join pos in db.Positions on v.PositionId equals pos.Id select pos.PositionTitle).FirstOrDefaultAsync(ct);
            positionTitle ??= "Position";
            var companyName = await db.Companies.Where(c => c.Id == company).Select(c => c.CompanyName).FirstOrDefaultAsync(ct) ?? "the company";
            fields["PositionTitle"]=positionTitle;fields["CompanyName"]=companyName;fields["LinkExpiryDate"]=invitation.ExpiresAt.ToString("dd MMM yyyy");
            subject = $"Employment Offer · {positionTitle} at {companyName}";
            body = $"Hello {person.FullName},\n\nWe are pleased to extend an employment offer for the position of {positionTitle} at {companyName}.\n\nPlease use your private link to review and respond to your offer:\n{url}\n\nThis link expires in {days} days. Do not forward it. Contact HR if you did not expect this message.";
        }
        else
        {
            subject = purpose == "FILLUP" ? "Complete your pre-interview questionnaire" : "Complete your job application";
            body = $"Hello {person.FullName},\n\nPlease use your private link to {(purpose == "FILLUP" ? "complete or correct your pre-interview questionnaire (your application details are already on file)" : "complete your details")}:\n{url}\n\nThis link expires in {days} days. Do not forward it. Contact HR if you did not expect this message.";
        }
        await QueueAsync(company, app.Id, purpose, "invite:" + Convert.ToHexString(invitation.TokenHash),
            new(person.PersonalEmail, subject, body, TemplateValues: fields,
                AttachmentFileKey: purpose == "OFFER" ? offer?.OfferPdfFileKey : null,
                AttachmentFileName: purpose == "OFFER" ? offer?.OfferPdfFileName : null,
                AttachmentChecksum: purpose == "OFFER" ? offer?.OfferPdfChecksum : null), ct);
        return token;
    }
    public async Task OfferAsync(long company, JobApplication a, JobOffer o, CancellationToken ct) => _ = await InviteAsync(company, a, "OFFER", o, ct);

    public async Task<string> OfferSignedReuploadRequestedAsync(long company, JobApplication app, JobOffer offer, string? hrNote, CancellationToken ct)
    {
        _ = settings.PublicUrl(string.Empty);
        if (app.ArchivedAt != null) throw new EmployeeRuleException("Restore the application before sending a link.");
        var person = await db.Set<ApplicantPersonalDetail>().SingleAsync(x => x.ApplicationId == app.Id && x.DeletedAt == null, ct);
        if (string.IsNullOrWhiteSpace(person.PersonalEmail)) throw new EmployeeRuleException("Record the candidate's personal email first.");

        var now = DateTimeOffset.UtcNow;
        var old = await db.Set<ApplicationInvitation>()
            .Where(x => x.ApplicationId == app.Id && x.Purpose == "OFFER_REUPLOAD" && x.RevokedAt == null && x.ConsumedAt == null)
            .ToListAsync(ct);
        foreach (var row in old) { row.RevokedAt = now; row.UpdatedAt = now; }

        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var url = "{{RECRUITMENT_PUBLIC_URL}}/Recruitment/Candidate?token=" + Uri.EscapeDataString(token);
        var days = await settings.NumberAsync(company, "RECRUITMENT_INVITATION_DAYS", 7, 1, 30, ct);
        var trimmedNote = string.IsNullOrWhiteSpace(hrNote) ? null : hrNote.Trim();
        byte[]? noteCiphertext = trimmedNote == null
            ? null
            : protection.CreateProtector("Recruitment.OfferReuploadNote.v1").Protect(Encoding.UTF8.GetBytes(trimmedNote));

        var invitation = new ApplicationInvitation
        {
            ApplicationId = app.Id,
            OfferId = offer.Id,
            Purpose = "OFFER_REUPLOAD",
            TokenHash = Hash(token),
            ExpiresAt = now.AddDays(days),
            LastSentAt = now,
            DraftCiphertext = noteCiphertext,
            CreatedAt = now
        };
        db.Add(invitation);

        var positionTitle = (offer.PositionId > 0
            ? await db.Positions.AsNoTracking().Where(p => p.Id == offer.PositionId).Select(p => p.PositionTitle).FirstOrDefaultAsync(ct)
            : null) ?? "Position";
        var companyName = await db.Companies.AsNoTracking().Where(c => c.Id == company).Select(c => c.CompanyName).FirstOrDefaultAsync(ct) ?? "Our Company";
        var candidateName = string.IsNullOrWhiteSpace(person.FullName) ? "Candidate" : person.FullName;
        var noteText = trimmedNote ?? "Please upload a clear, complete signed copy of your offer letter PDF.";

        var subject = $"Action Required: Re-upload Signed Offer Letter · {positionTitle} at {companyName} ({offer.OfferNo})";
        var body =
            $"Dear {candidateName},\n\n" +
            $"Thank you for accepting our employment offer for {positionTitle} at {companyName} (Reference: {offer.OfferNo}).\n\n" +
            $"Our HR team noticed an issue with the uploaded signed offer letter PDF and kindly asks you to re-upload your signed PDF copy:\n" +
            $"Note from HR: {noteText}\n\n" +
            $"Please upload the signed offer letter PDF using your private link:\n{url}\n\n" +
            $"This link expires on {invitation.ExpiresAt:dd MMM yyyy}. Do not forward it.\n\n" +
            $"Best regards,\nHR & Recruitment Team\n{companyName}";

        var fields = new Dictionary<string, string>
        {
            ["CandidateName"] = candidateName,
            ["PositionTitle"] = positionTitle,
            ["CompanyName"] = companyName,
            ["OfferNo"] = offer.OfferNo,
            ["HrNote"] = noteText,
            ["ActionLink"] = url,
            ["LinkExpiryDate"] = invitation.ExpiresAt.ToString("dd MMM yyyy")
        };

        await QueueAsync(company, app.Id, "OFFER_SIGNED_REUPLOAD", "offer-reupload:" + Convert.ToHexString(invitation.TokenHash),
            new RecruitmentMail(
                person.PersonalEmail.Trim(),
                subject,
                body,
                TemplateKey: "OFFER_SIGNED_REUPLOAD",
                TemplateValues: fields,
                AttachmentFileKey: offer.OfferPdfFileKey,
                AttachmentFileName: offer.OfferPdfFileName,
                AttachmentChecksum: offer.OfferPdfChecksum),
            ct);

        return token;
    }

    public async Task OfferAcceptedConfirmationAsync(long company, JobApplication app, JobOffer offer, CancellationToken ct)
    {
        var person = await db.Set<ApplicantPersonalDetail>().AsNoTracking()
            .SingleOrDefaultAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct);
        if (person == null || string.IsNullOrWhiteSpace(person.PersonalEmail)) return;

        var companyName = await db.Companies.AsNoTracking()
            .Where(c => c.Id == company)
            .Select(c => c.CompanyName)
            .FirstOrDefaultAsync(ct) ?? "Our Company";
        var positionTitle = (offer.PositionId > 0
            ? await db.Positions.AsNoTracking()
                .Where(p => p.Id == offer.PositionId)
                .Select(p => p.PositionTitle)
                .FirstOrDefaultAsync(ct)
            : null)
            ?? await (from v in db.Set<JobVacancy>().AsNoTracking()
                      where v.Id == app.VacancyId
                      join pos in db.Positions.AsNoTracking() on v.PositionId equals pos.Id into pj
                      from pos in pj.DefaultIfEmpty()
                      select pos != null ? pos.PositionTitle : v.Title).FirstOrDefaultAsync(ct)
            ?? "Position";
        var candidateName = string.IsNullOrWhiteSpace(person.FullName) ? "Candidate" : person.FullName;
        var offerNo = string.IsNullOrWhiteSpace(offer.OfferNo) ? $"OFF-{offer.Id}" : offer.OfferNo;
        var startDate = offer.ProposedStartDate?.ToString("dd MMM yyyy") ?? "TBD";

        var template = EmailTemplateCatalog.Find("OFFER_ACCEPTED_CONFIRMATION");
        var values = new Dictionary<string, string>
        {
            ["CandidateName"] = candidateName,
            ["PositionTitle"] = positionTitle,
            ["CompanyName"] = companyName,
            ["OfferNo"] = offerNo,
            ["StartDate"] = startDate
        };
        var fallback = EmailTemplateRenderer.Render(template, template.Subject, template.Body, values);

        await QueueAsync(
            company,
            app.Id,
            "OFFER_ACCEPTED_CONFIRMATION",
            $"offer-accepted:{offer.Id}",
            new RecruitmentMail(
                person.PersonalEmail.Trim(),
                fallback.Subject,
                fallback.Text,
                Html: fallback.Html,
                TemplateValues: values,
                AttachmentFileKey: offer.SignedOfferPdfFileKey,
                AttachmentFileName: offer.SignedOfferPdfFileName ?? $"{offer.OfferNo}-Signed.pdf",
                AttachmentChecksum: offer.SignedOfferPdfChecksum),
            ct);
    }

    public async Task FillUpSubmittedAsync(long company, JobApplication app, int version, CancellationToken ct)
    {
        var p = await db.Set<ApplicantPersonalDetail>().SingleOrDefaultAsync(p => p.ApplicationId == app.Id && p.DeletedAt == null, ct);
        if (p != null && !string.IsNullOrWhiteSpace(p.PersonalEmail))
        {
            var companyName = await db.Companies.Where(c => c.Id == company).Select(c => c.CompanyName).FirstOrDefaultAsync(ct) ?? "the company";
            await QueueAsync(company, app.Id, "FILLUP_RECEIVED", $"fillup-received:{app.Id}:{version}",
                new(p.PersonalEmail, "Thank you for completing your information",
                    $"Dear {p.FullName},\n\nThank you for completing and submitting your employee fill-up form for application {app.ApplicationNo} with {companyName}.\n\nOur recruitment team has received your information and will be in touch with the next steps.\n\nBest regards,\nRecruitment Team\n{companyName}",TemplateValues:new Dictionary<string,string>{{"CandidateName",p.FullName??"Candidate"},{"ApplicationNo",app.ApplicationNo},{"CompanyName",companyName}}), ct);
        }
    }

    public async Task OfferApprovalNoticeAsync(long company, JobApplication app, JobOffer offer, ApprovalRequest request, ApprovalTask task, IReadOnlyCollection<long> approverUserIds, CancellationToken ct)
    {
        if (approverUserIds.Count == 0) return;
        var personName = await db.Set<ApplicantPersonalDetail>().Where(p => p.ApplicationId == app.Id && p.DeletedAt == null).Select(p => p.FullName).FirstOrDefaultAsync(ct) ?? app.ApplicationNo;
        var positionTitle = await db.Positions.Where(p => p.Id == offer.PositionId).Select(p => p.PositionTitle).FirstOrDefaultAsync(ct) ?? "Position";
        var companyName = await db.Companies.Where(c => c.Id == company).Select(c => c.CompanyName).FirstOrDefaultAsync(ct) ?? "Company";
        var users = await db.Users.Where(u => approverUserIds.Contains(u.Id) && u.IsActive && u.DeletedAt == null).Select(u => new { u.Id, u.Email }).ToListAsync(ct);
        var languages = await EmailLanguage.ForUsersAsync(db, users.Select(u => u.Id), ct);
        foreach (var u in users)
        {
            var culture = languages.GetValueOrDefault(u.Id);
            var key = $"offer-approval:{request.Id}:step:{task.StepOrder}:user:{u.Id}";
            var subject = $"Job Offer Approval Required · {offer.OfferNo} ({personName})";
            var body = $"Hello,\n\nJob offer {offer.OfferNo} for {personName} ({positionTitle} at {companyName}) requires your approval at Step {task.StepOrder} ({task.StepName}).\n\nProposed Start Date: {offer.ProposedStartDate?.ToString("dd MMM yyyy") ?? "TBD"}\nOffer Expiry Date: {offer.ExpiryDate?.ToString("dd MMM yyyy") ?? "TBD"}\n\nPlease sign in to HRMS Recruitment Management (Job Offers) to review the full employment terms and record your decision.";
            await QueueAsync(company, app.Id, "OFFER_APPROVAL_REQUIRED", key,
                new(u.Email, subject, body,
                    NotificationUserId: u.Id,
                    NotificationEntityType: nameof(JobApplication),
                    NotificationEntityId: app.Id,
                    NotificationState: "job-offers:" + offer.Id,
                    NotificationAction: true,TemplateValues:new Dictionary<string,string>{{"OfferNo",offer.OfferNo},{"CandidateName",personName},{"PositionTitle",positionTitle},{"CompanyName",companyName},
                        {"StepOrder",task.StepOrder.ToString()},{"StepName",task.StepName},{"StartDate",offer.ProposedStartDate?.ToString("dd MMM yyyy")??Loc.For(culture,"TBD")},{"ExpiryDate",offer.ExpiryDate?.ToString("dd MMM yyyy")??Loc.For(culture,"TBD")}},Culture:culture), ct);
        }
    }

    public async Task<(bool Success, string? Error, long OutboxId, string? Token)> DeliverApprovedOfferAsync(
        long company,
        JobApplication app,
        JobOffer offer,
        JobOfferDocumentVersion docVersion,
        CancellationToken ct)
    {
        var baseUrl = settings.PublicUrl(string.Empty).TrimEnd('/');
        if (app.ArchivedAt != null)
            throw new EmployeeRuleException("Restore the application before sending an offer.");

        var person = await db.Set<ApplicantPersonalDetail>().SingleAsync(x => x.ApplicationId == app.Id && x.DeletedAt == null, ct);
        if (string.IsNullOrWhiteSpace(person.PersonalEmail))
            throw new EmployeeRuleException("Record the candidate's verified personal email address before sending the offer.");

        // Prevent duplicate successful sends for the same offer version
        var dedupKey = $"offer-send:{offer.Id}:v{docVersion.VersionNo}";
        var existingSent = await db.Set<RecruitmentEmail>().AsNoTracking()
            .FirstOrDefaultAsync(m => m.DeduplicationKey == dedupKey && m.Status == "SENT" && m.DeletedAt == null, ct);
        if (existingSent != null)
            throw new EmployeeRuleException("This approved offer version has already been sent to the candidate.");

        var now = DateTimeOffset.UtcNow;
        var oldInvitations = await db.Set<ApplicationInvitation>()
            .Where(x => x.ApplicationId == app.Id && x.Purpose == "OFFER" && x.RevokedAt == null && x.ConsumedAt == null)
            .ToListAsync(ct);
        foreach (var inv in oldInvitations)
        {
            inv.RevokedAt = now;
            inv.UpdatedAt = now;
        }

        var oldPendingEmails = await db.Set<RecruitmentEmail>()
            .Where(m => m.ApplicationId == app.Id && m.TemplateCode == "OFFER" && m.DeduplicationKey != dedupKey && (m.Status == "PENDING" || m.Status == "FAILED"))
            .ToListAsync(ct);
        foreach (var oldMail in oldPendingEmails)
        {
            oldMail.Status = "CANCELLED";
            oldMail.UpdatedAt = now;
        }

        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var relativeUrl = "/Recruitment/Candidate?token=" + Uri.EscapeDataString(token);
        var templateUrl = "{{RECRUITMENT_PUBLIC_URL}}" + relativeUrl;
        var resolvedUrl = baseUrl + relativeUrl;

        var days = await settings.NumberAsync(company, "RECRUITMENT_INVITATION_DAYS", 7, 1, 30, ct);
        var invitation = new ApplicationInvitation
        {
            ApplicationId = app.Id,
            OfferId = offer.Id,
            Purpose = "OFFER",
            TokenHash = Hash(token),
            ExpiresAt = now.AddDays(days),
            LastSentAt = now,
            CreatedAt = now
        };
        if (offer.ExpiryDate is { } expiry)
        {
            var zone = CompanyTimeService.Resolve(await db.Companies.Where(c => c.Id == company).Select(c => c.Timezone).SingleAsync(ct));
            var midnight = expiry.AddDays(1).ToDateTime(TimeOnly.MinValue);
            var deadline = new DateTimeOffset(midnight, zone.GetUtcOffset(midnight));
            if (deadline < invitation.ExpiresAt) invitation.ExpiresAt = deadline;
        }
        db.Add(invitation);

        var positionTitle = await db.Positions.Where(p => p.Id == offer.PositionId).Select(p => p.PositionTitle).FirstOrDefaultAsync(ct) ?? "Position";
        var companyName = await db.Companies.Where(c => c.Id == company).Select(c => c.CompanyName).FirstOrDefaultAsync(ct) ?? "Company";
        var subject = $"Employment Offer · {positionTitle} at {companyName} ({offer.OfferNo})";
        var probationText = offer.ProbationMonths == 0 ? "No probation" : $"{offer.ProbationMonths} month(s)";
        var salaryText = $"RM {offer.BasicSalary:N2} ({offer.SalaryFrequency.ToLowerInvariant()})";
        var body =
            $"Dear {person.FullName},\n\n" +
            $"We are pleased to extend an offer of employment for the position of {positionTitle} at {companyName} (Reference: {offer.OfferNo}).\n\n" +
            $"Key Offer Summary:\n" +
            $"- Position: {positionTitle}\n" +
            $"- Employing Company: {companyName}\n" +
            $"- Basic Salary: {salaryText}\n" +
            $"- Probation Period: {probationText}\n" +
            $"- Proposed Start Date: {offer.ProposedStartDate?.ToString("dd MMM yyyy") ?? "TBD"}\n" +
            $"- Offer Expiry Date: {offer.ExpiryDate?.ToString("dd MMM yyyy") ?? "TBD"}\n\n" +
            $"Please review your full offer letter and record your acceptance or decline using your secure link:\n{templateUrl}\n\n" +
            $"Upon accepting the offer, you will be prompted to complete your pre-employment information form.\n\n" +
            $"This private link expires on {invitation.ExpiresAt:dd MMM yyyy}. Please do not forward it.\n\n" +
            $"Best regards,\nHR & Recruitment Team\n{companyName}";

        var mailPayload = await ApplyTemplateAsync("OFFER",new RecruitmentMail(person.PersonalEmail, subject, body,TemplateKey:"OFFER_LETTER",TemplateValues:new Dictionary<string,string>{
            {"CandidateName",person.FullName??"Candidate"},{"PositionTitle",positionTitle},{"CompanyName",companyName},{"OfferNo",offer.OfferNo},{"Salary",salaryText},{"Probation",probationText},
            {"StartDate",offer.ProposedStartDate?.ToString("dd MMM yyyy")??"TBD"},{"ExpiryDate",offer.ExpiryDate?.ToString("dd MMM yyyy")??"TBD"},{"ActionLink",templateUrl},{"LinkExpiryDate",invitation.ExpiresAt.ToString("dd MMM yyyy")}},
            AttachmentFileKey: docVersion.OfferPdfFileKey,
            AttachmentFileName: docVersion.OfferPdfFileName,
            AttachmentChecksum: docVersion.OfferPdfChecksum),ct,company);
        subject=mailPayload.Subject;body=mailPayload.Body;
        var protectedPayload = protection.CreateProtector("Recruitment.Email.v1").Protect(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(mailPayload)));

        var outboxRow = await db.Set<RecruitmentEmail>()
            .FirstOrDefaultAsync(m => m.DeduplicationKey == dedupKey && m.DeletedAt == null, ct);
        if (outboxRow == null)
        {
            outboxRow = new RecruitmentEmail
            {
                CompanyId = company,
                ApplicationId = app.Id,
                TemplateCode = "OFFER",
                DeduplicationKey = dedupKey,
                Payload = protectedPayload,
                Status = mailPayload.InlineImageIds is { Count: > 0 } ? "PENDING_INLINE" : "PENDING",
                Attempts = 0,
                NextAttemptAt = now,
                CreatedAt = now
            };
            db.Add(outboxRow);
        }
        else
        {
            outboxRow.Payload = protectedPayload;
            outboxRow.UpdatedAt = now;
        }

        if (emailSender != null)
        {
            outboxRow.Attempts++;
            try
            {
                var liveBody = body.Replace("{{RECRUITMENT_PUBLIC_URL}}", baseUrl);
                var inlineImages = mailPayload.InlineImageIds is { Count: > 0 } && templates != null
                    ? (await templates.LoadInlineImagesAsync(mailPayload.InlineImageIds, company, ct)).Values.ToList()
                    : null;
                List<EmailAttachment>? offerAttachments = null;
                if (!string.IsNullOrWhiteSpace(docVersion.OfferPdfFileKey) && fileStorage != null)
                {
                    var pdfBytes = await fileStorage.ReadVerifiedBytesAsync(docVersion.OfferPdfFileKey, docVersion.OfferPdfChecksum, ct);
                    var pdfName = string.IsNullOrWhiteSpace(docVersion.OfferPdfFileName) ? $"{offer.OfferNo}.pdf" : Path.GetFileName(docVersion.OfferPdfFileName);
                    offerAttachments = [new EmailAttachment(pdfName, "application/pdf", pdfBytes)];
                }
                await emailSender.SendAsync(new EmailMessage(person.PersonalEmail, subject, liveBody, mailPayload.Html?.Replace("{{RECRUITMENT_PUBLIC_URL}}", baseUrl), Attachments: offerAttachments, InlineImages: inlineImages, CompanyId: company), ct);
                outboxRow.Status = "SENT";
                outboxRow.SentAt = now;
                outboxRow.LastError = null;
                outboxRow.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                return (true, null, outboxRow.Id, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outboxRow.Status = "FAILED";
                outboxRow.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                outboxRow.UpdatedAt = now;
                invitation.RevokedAt = now;
                invitation.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
                return (false, outboxRow.LastError, outboxRow.Id, null);
            }
        }

        // Background outbox pattern when no synchronous IHrmsEmailSender is injected
        await db.SaveChangesAsync(ct);
        outboxSignal?.Notify();
        return (true, null, outboxRow.Id, token);
    }
    public async Task ApplicationReceivedAsync(long company,JobApplication app,CancellationToken ct)
    {
        var p=await db.Set<ApplicantPersonalDetail>().SingleAsync(p=>p.ApplicationId==app.Id&&p.DeletedAt==null,ct);
        if(!string.IsNullOrWhiteSpace(p.PersonalEmail))await QueueAsync(company,app.Id,"APPLICATION_RECEIVED","received:"+app.Id,
            new(p.PersonalEmail,"Application received","Thank you. Your application has been received. The recruitment team will contact you about the next steps."),ct);
        await RecruiterNoticeAsync(company,app,"APPLICATION_RECEIVED","received-hr:"+app.Id,"A candidate has submitted application "+app.ApplicationNo+". Review it in Recruitment Management.",ct);
    }
    public async Task RecruiterNoticeAsync(long company,JobApplication app,string template,string key,string body,CancellationToken ct,IReadOnlyDictionary<string,string>? templateValues=null)
    {
        var userId=await db.Set<JobVacancy>().Where(v=>v.Id==app.VacancyId&&v.CompanyId==company).Select(v=>v.RecruiterUserId).SingleAsync(ct);
        var email=await db.Users.Where(u=>u.Id==userId&&u.IsActive&&u.DeletedAt==null).Select(u=>u.Email).SingleOrDefaultAsync(ct);
        var fields=new Dictionary<string,string>{{"ApplicationNo",app.ApplicationNo}};
        foreach(var field in templateValues??new Dictionary<string,string>())fields[field.Key]=field.Value;
        if(email!=null)await QueueAsync(company,app.Id,template,key,new(email,"Recruitment update · "+app.ApplicationNo,body,
            NotificationUserId:userId,NotificationEntityType:nameof(JobApplication),NotificationEntityId:app.Id,
            NotificationState:template=="DECISION_OVERDUE_REMINDER"?key:"",TemplateValues:fields),ct);
    }
    public async Task RequisitionNoticeAsync(long company,JobRequisition request,string action,CancellationToken ct)
    {
        long? target=action=="submit"?request.FirstApproverId:action=="next-level"?request.SecondApproverId:request.CreatedBy;
        var email=await db.Users.Where(u=>u.Id==target&&u.IsActive&&u.DeletedAt==null).Select(u=>u.Email).SingleOrDefaultAsync(ct);
        if(email!=null)await QueueAsync(company,null,action=="submit"?"REQUISITION_SUBMITTED":"REQUISITION_DECIDED",$"request:{request.Id}:{action}:{request.StatusId}",
            new(email,"Hiring request · "+request.RequisitionNo,$"Hiring request {request.RequisitionNo} has an update ({action}). Sign in to HRMS to review it.",
                NotificationUserId:target,NotificationEntityType:nameof(JobRequisition),NotificationEntityId:request.Id,
                NotificationState:action=="submit"?"FIRST":action=="next-level"?"FINAL":"UPDATE",NotificationAction:action is "submit" or "next-level",TemplateValues:new Dictionary<string,string>{
                    {"RequisitionNo",request.RequisitionNo},{"Stage",action}}),ct);
    }
    public async Task HrRequisitionNoticeAsync(JobRequisition request, RequisitionHrRoute route, string action, CancellationToken ct)
    {
        var target = action is "submit" or "return-hr" or "reassign" ? route.ReviewerUserId
            : action == "hr-complete" ? route.ManagementUserId : request.CreatedBy;
        var email = await db.Users.Where(u => u.Id == target && u.IsActive && u.DeletedAt == null).Select(u => u.Email).SingleOrDefaultAsync(ct);
        if (email == null) return;
        var actionable = action is "submit" or "return-hr" or "reassign" or "hr-complete" or "hr-return";
        var state = route.Stage + ":" + route.Revision;
        await QueueAsync(request.CompanyId, null, action is "submit" or "hr-complete" ? "REQUISITION_SUBMITTED" : "REQUISITION_DECIDED",
            $"hr-request:{request.Id}:{route.Revision}:{action}:{route.ReviewerUserId}",
            new(email, "Requisition update · " + request.RequisitionNo,
                $"Requisition {request.RequisitionNo} is {route.Stage.Replace('_',' ').ToLowerInvariant()}. Sign in to HRMS to review the details.",
                NotificationUserId: target, NotificationEntityType: nameof(JobRequisition), NotificationEntityId: request.Id,
                NotificationState: state, NotificationAction: actionable,TemplateValues:new Dictionary<string,string>{{"RequisitionNo",request.RequisitionNo},
                    {"Stage",route.Stage.Replace('_',' ').ToLowerInvariant()}}), ct);
    }

    public async Task CompanyEmailIssuedAsync(long company, long applicationId, string candidateName, string? personalEmail, string companyLoginEmail, string? loginInstructions = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(personalEmail)) return;
        var companyName = await db.Companies.Where(c => c.Id == company).Select(c => c.CompanyName).FirstOrDefaultAsync(ct) ?? "Our Company";
        var domain = "company.com";
        if (!string.IsNullOrWhiteSpace(companyLoginEmail))
        {
            var atIdx = companyLoginEmail.IndexOf('@');
            if (atIdx >= 0 && atIdx < companyLoginEmail.Length - 1)
                domain = companyLoginEmail[(atIdx + 1)..].Trim();
        }
        var sampleWebmail = $"https://mail.{domain}";
        var sampleHrms = $"https://hrms.{domain}";
        var stepsText = !string.IsNullOrWhiteSpace(loginInstructions)
            ? loginInstructions.Trim()
            : $"1. Corporate Email Portal ({sampleWebmail}):\n" +
              $"   Sign in with your new company email ({companyLoginEmail}) using the initial credentials provided by IT/HR.\n\n" +
              $"2. Company HRMS Portal ({sampleHrms}):\n" +
              $"   A welcome email containing your secure password setup link has been sent to your new company email.\n" +
              $"   Once logged into your company email, click the password setup link in that email to activate your HRMS account and access your employee profile.\n\n" +
              $"If you need assistance, please contact HR or IT Support.";

        var subject = $"Your New Company Email Account & Login Steps · {companyName}";
        var body =
            $"Dear {candidateName},\n\n" +
            $"Welcome to {companyName}! HR has processed your pre-employment information and created your official company email account.\n\n" +
            $"Your Company Email Account:\n" +
            $"- Company Email: {companyLoginEmail}\n\n" +
            $"Steps to Log In to Your Company Email:\n" +
            $"{stepsText}\n\n" +
            $"Next Step — Activate Your HRMS Account:\n" +
            $"Once you have signed in to your company email ({companyLoginEmail}), please check your inbox for the message titled \"Welcome to {companyName} — Set Up Your HRMS Account\" to set your HRMS password and access your employee portal.\n\n" +
            $"Best regards,\nHR & IT Team\n{companyName}";

        await QueueAsync(company, applicationId, "COMPANY_EMAIL_ISSUED", $"company-email-issued:{applicationId}:{companyLoginEmail.ToLowerInvariant()}",
            new RecruitmentMail(personalEmail.Trim(), subject, body,TemplateValues:new Dictionary<string,string>{{"CandidateName",candidateName},{"CompanyName",companyName},{"LoginEmail",companyLoginEmail},{"LoginInstructions",stepsText}}), ct);
    }

    public async Task WelcomeAsync(long company, long application, long? userId, string? delivery, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == userId && x.IsActive && x.DeletedAt == null, ct);
        if (user == null) throw new EmployeeRuleException("A login account is required for employee conversion.");
        // Password links go only to the account's own login email, read from the user record.
        // The applicant's personal email (the delivery argument) is deliberately not used.
        // Issue the password token at delivery, not while mail may be queued for days.
        var url = "{{RECRUITMENT_PUBLIC_URL}}/ResetPassword?email=" + Uri.EscapeDataString(user.Email) + "&token={{PASSWORD_SETUP_TOKEN}}";
        // Welcome credentials follow the recipient's home company, independently of the operator's workspace.
        var empInfo = user.EmployeeId.HasValue
            ? await db.Employees
                .Where(e => e.Id == user.EmployeeId.Value && e.DeletedAt == null)
                .Select(e => new { CompanyId = (long?)e.CompanyId, e.FullName })
                .SingleOrDefaultAsync(ct)
            : null;
        var homeCompany = empInfo?.CompanyId;
        var candidateName = !string.IsNullOrWhiteSpace(empInfo?.FullName)
            ? empInfo!.FullName.Trim()
            : await db.Set<ApplicantPersonalDetail>()
                .Where(p => p.ApplicationId == application && p.DeletedAt == null)
                .Select(p => p.FullName)
                .FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(candidateName))
            candidateName = "Team Member";
        else
            candidateName = candidateName.Trim();
        var effectiveCompanyId = homeCompany ?? company;
        var companyName = await db.Companies
            .Where(c => c.Id == effectiveCompanyId)
            .Select(c => c.CompanyName)
            .FirstOrDefaultAsync(ct) ?? "Our Company";

        var fallbackSubject = $"Welcome to {companyName} — Set Up Your HRMS Account";
        var fallbackBody =
            $"Dear {candidateName},\n\n" +
            $"Welcome to {companyName}! Your employee profile and HRMS login account have been created.\n\n" +
            $"Your HRMS Login Email:\n{user.Email}\n\n" +
            $"Activate Your HRMS Account:\nPlease use the secure link below to set your password and sign in to the HRMS portal:\n{url}\n\n" +
            $"If the setup link has expired, you can request a new one anytime using Forgot password on the sign-in page, or contact HR & IT Support for assistance.\n\n" +
            $"Best regards,\nHR & IT Team\n{companyName}";

        var welcome = new RecruitmentMail(user.Email, fallbackSubject, fallbackBody, PasswordSetupEmail: user.Email,
            TemplateValues: new Dictionary<string, string>
            {
                { "CandidateName", candidateName },
                { "CompanyName", companyName },
                { "LoginEmail", user.Email },
                { "ActionLink", url }
            });
        welcome=await ApplyTemplateAsync("WELCOME",welcome,ct,homeCompany);
        // QueueAsync must preserve the already resolved content, not resolve against the application company again.
        await QueueAsync(company, application, "WELCOME", "welcome:" + application,welcome,ct);
    }
    public async Task InterviewInvitationAsync(long company, JobApplication a, ApplicationInterview interview, string bookingUrl, CancellationToken ct)
    {
        if (a.ArchivedAt != null)
            throw new EmployeeRuleException("Restore the application before sending an invitation.");

        var person = await db.Set<ApplicantPersonalDetail>().SingleOrDefaultAsync(x => x.ApplicationId == a.Id && x.DeletedAt == null, ct);
        if (person == null || string.IsNullOrWhiteSpace(person.PersonalEmail))
            throw new EmployeeRuleException("The candidate does not have a personal email address recorded.");

        var vacancy = await db.Set<JobVacancy>().Where(v => v.Id == a.VacancyId).Select(v => v.Title).FirstOrDefaultAsync(ct) ?? "Position";
        var interviewerName = interview.InterviewerEmployeeId.HasValue
            ? await db.Employees.Where(e => e.Id == interview.InterviewerEmployeeId.Value).Select(e => e.FullName).FirstOrDefaultAsync(ct)
            : "Hiring Team";

        var url = bookingUrl;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!url.StartsWith("/")) url = "/" + url;
            url = "{{RECRUITMENT_PUBLIC_URL}}" + url;
        }

        var subject = $"Invitation to select your interview slot · {vacancy} (Round {interview.RoundNo})";
        var body = $"Dear {person.FullName},\n\nYou have been invited to schedule an interview for {vacancy} (Round {interview.RoundNo}) with {interviewerName ?? "the interviewer"}.\n\nPlease choose your preferred 30-minute interview slot using the following secure link:\n{url}\n\nThis link will expire according to recruitment policy. Once selected, your interview slot will be locked automatically.\n\nBest regards,\nRecruitment Team";

        var now = DateTimeOffset.UtcNow;
        var oldEmails = await db.Set<RecruitmentEmail>()
            .Where(m => m.ApplicationId == a.Id && m.TemplateCode == "INTERVIEW_INVITATION" && (m.Status == "PENDING" || m.Status == "FAILED"))
            .ToListAsync(ct);
        foreach (var mail in oldEmails)
        {
            mail.Status = "CANCELLED";
            mail.UpdatedAt = now;
        }

        var key = $"interview-invite:{interview.Id}:{now.ToUnixTimeMilliseconds()}:{Convert.ToHexString(Hash(person.PersonalEmail.ToUpperInvariant()))}";
        await QueueAsync(company, a.Id, "INTERVIEW_INVITATION", key,
            new(person.PersonalEmail, subject, body,TemplateValues:new Dictionary<string,string>{{"CandidateName",person.FullName??"Candidate"},{"VacancyTitle",vacancy},{"RoundNo",interview.RoundNo.ToString()},
                {"InterviewerName",interviewerName??"the interviewer"},{"ActionLink",url}},
                NotificationEntityType: nameof(ApplicationInterview), NotificationEntityId: interview.Id), ct);
    }
    public async Task InterviewAsync(long company, JobApplication a, ApplicationInterview interview, IReadOnlyCollection<long> employees, CancellationToken ct)
    {
        var person = await db.Set<ApplicantPersonalDetail>().SingleAsync(x => x.ApplicationId == a.Id && x.DeletedAt == null, ct);
        var status = await db.ReferenceValues.Where(r => r.Id == interview.StatusId).Select(r => r.ValueCode).SingleAsync(ct);
        if (status is not ("SCHEDULED" or "RESCHEDULED" or "CANCELLED")) return;
        var internalRecipients = await db.Users.Where(u => u.EmployeeId != null && employees.Contains(u.EmployeeId.Value) && u.IsActive && u.DeletedAt == null).Select(u => new {u.Id,u.Email}).ToListAsync(ct);
        var recipients = internalRecipients.Select(u=>u.Email).ToList();
        if (!string.IsNullOrWhiteSpace(person.PersonalEmail)) recipients.Add(person.PersonalEmail);
        var calendar = Calendar(interview, status == "CANCELLED");
        var zone=CompanyTimeService.Resolve(await db.Companies.Where(c=>c.Id==company).Select(c=>c.Timezone).SingleAsync(ct));
        var offset = zone.GetUtcOffset(interview.ScheduledStart);
        var offsetFormatted = $"UTC{(offset >= TimeSpan.Zero ? "+" : "-")}{offset:hh\\:mm}";
        foreach (var email in recipients.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // Candidate messages stay mandatory and retain their calendar/private links.
            var internalUser = string.Equals(email,person.PersonalEmail,StringComparison.OrdinalIgnoreCase)?(long?)null:internalRecipients.FirstOrDefault(u=>u.Email==email)?.Id;
            await QueueAsync(company, a.Id, "INTERVIEW", $"interview:{interview.Id}:{interview.CalendarSequence}:{Convert.ToHexString(Hash(email.ToUpperInvariant()))}",
                new(email, status == "CANCELLED" ? "Interview cancelled" : "Interview appointment",
                    $"Interview round {interview.RoundNo}.\nCompany timezone: {zone.Id} ({offsetFormatted})\nStart: {TimeZoneInfo.ConvertTime(interview.ScheduledStart,zone):dd MMM yyyy HH:mm} ({offsetFormatted})\nEnd: {TimeZoneInfo.ConvertTime(interview.ScheduledEnd,zone):dd MMM yyyy HH:mm} ({offsetFormatted})\nLocation: {interview.Location}\nMeeting: {interview.MeetingUrl}\n\nThe attached calendar (.ics) displays the time in your local timezone.", calendar,
                    NotificationUserId:internalUser,NotificationEntityType:nameof(ApplicationInterview),NotificationEntityId:interview.Id,
                    TemplateKey:status=="CANCELLED"?"INTERVIEW_CANCELLED":"INTERVIEW_APPOINTMENT",TemplateValues:new Dictionary<string,string>{{"RoundNo",interview.RoundNo.ToString()},
                        {"TimeZone",zone.Id+" ("+offsetFormatted+")"},{"StartTime",TimeZoneInfo.ConvertTime(interview.ScheduledStart,zone).ToString("dd MMM yyyy HH:mm")+" ("+offsetFormatted+")"},
                        {"EndTime",TimeZoneInfo.ConvertTime(interview.ScheduledEnd,zone).ToString("dd MMM yyyy HH:mm")+" ("+offsetFormatted+")"},{"Location",interview.Location??""},{"MeetingLink",interview.MeetingUrl??""}}), ct);
        }
    }

    public static string Calendar(ApplicationInterview i, bool cancel)
    {
        static string Escape(string? s) => (s ?? "").Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n").Replace(";", "\\;").Replace(",", "\\,");
        return string.Join("\r\n", new[] { "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//HQHRMS//Recruitment//EN", "METHOD:" + (cancel ? "CANCEL" : "PUBLISH"),
            "BEGIN:VEVENT", $"UID:recruitment-interview-{i.Id}@hqhrms", $"SEQUENCE:{i.CalendarSequence}", "DTSTAMP:" + DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'"),
            "DTSTART:" + i.ScheduledStart.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'"), "DTEND:" + i.ScheduledEnd.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'"),
            "SUMMARY:Recruitment interview", "LOCATION:" + Escape(i.Location), "DESCRIPTION:" + Escape(i.MeetingUrl), "STATUS:" + (cancel ? "CANCELLED" : "CONFIRMED"), "END:VEVENT", "END:VCALENDAR", "" });
    }
}

public sealed class RecruitmentOutboxWorker(IServiceScopeFactory scopes, IConfiguration config,
    RecruitmentOutboxSignal signal, ILogger<RecruitmentOutboxWorker> log) : BackgroundService
{
    private bool _loggedMissingSmtp;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not let the first remote database/SMTP attempt delay the web host from
        // opening its local port during development or after a watch restart.
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await DeliverAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { log.LogWarning("Recruitment outbox is temporarily unavailable; it will retry."); }

            // Wake immediately for newly queued mail. A small commit allowance avoids
            // racing the transaction that created the outbox row; the short fallback
            // guarantees eventual pickup even if that race still occurs.
            var notified = await signal.WaitAsync(TimeSpan.FromSeconds(3), stoppingToken);
            if (notified) await Task.Delay(TimeSpan.FromMilliseconds(300), stoppingToken);
        }
    }
    private async Task DeliverAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
        var now = DateTimeOffset.UtcNow;
        await db.Set<RecruitmentEmail>().Where(x=>x.Status=="SENDING"&&x.Attempts>=5&&x.UpdatedAt<now.AddMinutes(-10)&&x.DeletedAt==null)
            .ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Status,"FAILED").SetProperty(x=>x.LastError,"Delivery lease expired after the final attempt. Review delivery before retrying."),ct);
        var candidates = await db.Set<RecruitmentEmail>().Where(x => x.DeletedAt == null && x.Attempts < 5 && x.NextAttemptAt <= now
            && (x.Status == "PENDING" || x.Status == "PENDING_INLINE" || (x.Status == "SENDING" && x.UpdatedAt < now.AddMinutes(-10))))
            .OrderBy(x => x.Id).Take(10).Select(x => new { x.Id, x.CompanyId, IsInline = x.Status == "PENDING_INLINE" }).ToListAsync(ct);
        if (candidates.Count == 0) return;

        var hasServerSmtp = !string.IsNullOrWhiteSpace(config["Recruitment:Smtp:Host"]);
        var emailSettings = scope.ServiceProvider.GetService<ICompanyEmailSettingsService>();

        foreach (var candidate in candidates)
        {
            if (!hasServerSmtp && !(emailSettings?.HasConfiguredEmail(candidate.CompanyId) ?? false))
            {
                if (!_loggedMissingSmtp)
                {
                    log.LogWarning("SMTP is not configured in server settings or Global/Company Settings. Messages remain queued.");
                    _loggedMissingSmtp = true;
                }
                continue;
            }
            _loggedMissingSmtp = false;

            var id = candidate.Id;
            var retryStatus = candidate.IsInline ? "PENDING_INLINE" : "PENDING";
            // Atomic lease: multiple app instances cannot normally send the same row simultaneously.
            var claimed = await db.Set<RecruitmentEmail>().Where(x => x.Id == id && x.Attempts < 5 && x.NextAttemptAt <= now
                && (x.Status == "PENDING" || x.Status == "PENDING_INLINE" || (x.Status == "SENDING" && x.UpdatedAt < now.AddMinutes(-10))))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "SENDING").SetProperty(x => x.UpdatedAt, now).SetProperty(x => x.Attempts, x => x.Attempts + 1), ct);
            if (claimed == 0) continue;
            var row = await db.Set<RecruitmentEmail>().SingleAsync(x => x.Id == id, ct);
            try
            {
                // Verification has been retired. Retain old outbox rows, but never
                // deliver obsolete verification links after the workflow update.
                if(row.TemplateCode=="VERIFY_APPLICATION"||row.DeduplicationKey.StartsWith("application-verify:"))
                {row.Status="CANCELLED";row.UpdatedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);continue;}
                if(row.DeduplicationKey.StartsWith("invite:"))
                {
                    var tokenHash=Convert.FromHexString(row.DeduplicationKey[7..]);
                    var deliveryNow=DateTimeOffset.UtcNow;
                    if(!await db.Set<ApplicationInvitation>().AnyAsync(i=>i.TokenHash==tokenHash&&i.DeletedAt==null&&i.RevokedAt==null&&i.ConsumedAt==null&&i.ExpiresAt>deliveryNow,ct))
                    {row.Status="CANCELLED";row.UpdatedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);continue;}
                }
                if (row.DeduplicationKey.StartsWith("offer-send:"))
                {
                    var deliveryNow = DateTimeOffset.UtcNow;
                    if (!await db.Set<ApplicationInvitation>().AnyAsync(i => i.ApplicationId == row.ApplicationId && i.Purpose == "OFFER" && i.DeletedAt == null && i.RevokedAt == null && i.ConsumedAt == null && i.ExpiresAt > deliveryNow, ct))
                    {
                        row.Status = "CANCELLED";
                        row.UpdatedAt = DateTimeOffset.UtcNow;
                        await db.SaveChangesAsync(ct);
                        continue;
                    }
                }
                var protector = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector("Recruitment.Email.v1");
                var mail = JsonSerializer.Deserialize<RecruitmentMail>(protector.Unprotect(row.Payload))!;
                if(mail.NotificationUserId is long internalUser && mail.NotificationEntityId is long entityId)
                {
                    var notificationAccess=scope.ServiceProvider.GetRequiredService<NotificationAccess>();
                    var notification=new NotificationRecipient{UserId=internalUser,CompanyId=row.CompanyId,ModuleSlug=RecruitmentModuleSlugs.Canonical,
                        EntityType=mail.NotificationEntityType??"",EntityId=entityId,State=mail.NotificationState??"",RequiresAction=mail.NotificationAction};
                    if(await db.NotificationPreferences.AnyAsync(p=>p.UserId==internalUser&&p.CompanyId==row.CompanyId&&p.Category=="recruitment"
                        &&(!p.EmailEnabled||(row.TemplateCode=="DECISION_OVERDUE_REMINDER"&&!p.RemindersEnabled)),ct)
                        || !await notificationAccess.CanViewAsync(notification,ct)
                        || (notification.RequiresAction&&!await notificationAccess.IsOpenAsync(notification,ct)))
                    {row.Status="CANCELLED";row.LastError=null;row.UpdatedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);continue;}
                    if(row.TemplateCode=="DECISION_OVERDUE_REMINDER")
                    {
                        var parts=(mail.NotificationState??row.DeduplicationKey).Split(':');
                        var clock=scope.ServiceProvider.GetRequiredService<ICompanyTimeService>();
                        var today=await clock.GetTodayForCompanyAsync(row.CompanyId,ct);
                        if(parts.Length<2||!long.TryParse(parts[1],out var interviewId)||!await db.Set<ApplicationInterview>().AnyAsync(i=>i.Id==interviewId
                            &&i.ApplicationId==row.ApplicationId&&i.DeletedAt==null&&i.FeedbackLockedAt==null&&i.DecisionDueDate<today
                            &&!db.ReferenceValues.Any(r=>r.Id==i.StatusId&&r.ValueCode=="CANCELLED"),ct))
                        {row.Status="CANCELLED";row.LastError=null;row.UpdatedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);continue;}
                    }
                }
                if (HasPublicUrlPlaceholder(mail))
                    mail = ExpandPlaceholder(mail, "{{RECRUITMENT_PUBLIC_URL}}",
                        scope.ServiceProvider.GetRequiredService<RecruitmentSettings>().PublicUrl("").TrimEnd('/'));
                if(mail.PasswordSetupEmail is {} login)
                {
                    var token=await scope.ServiceProvider.GetRequiredService<IPasswordResetService>().CreateTokenAsync(login,null,ct,PasswordResetService.SetupLifetime);
                    if(token==null){row.Status="CANCELLED";row.UpdatedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync(ct);continue;}
                    mail = ExpandPlaceholder(mail, "{{PASSWORD_SETUP_TOKEN}}", Uri.EscapeDataString(token));
                }
                IReadOnlyList<EmailInlineImage>? inlineImages = null;
                if (mail.InlineImageIds is { Count: > 0 })
                {
                    retryStatus = "PENDING_INLINE";
                    if (scope.ServiceProvider.GetService<EmailTemplateRenderer>() is { } renderer)
                        inlineImages = (await renderer.LoadInlineImagesAsync(mail.InlineImageIds, row.CompanyId, ct)).Values.ToList();
                }
                var attachments = new List<EmailAttachment>();
                if (mail.Calendar != null)
                    attachments.Add(new("interview.ics", "text/calendar", Encoding.UTF8.GetBytes(mail.Calendar)));
                if (!string.IsNullOrWhiteSpace(mail.AttachmentFileKey)
                    && scope.ServiceProvider.GetService<IRecruitmentFileStorage>() is { } outboxFiles)
                {
                    var pdfBytes = await outboxFiles.ReadVerifiedBytesAsync(mail.AttachmentFileKey, mail.AttachmentChecksum, ct);
                    var safeName = string.IsNullOrWhiteSpace(mail.AttachmentFileName) ? "document.pdf" : Path.GetFileName(mail.AttachmentFileName);
                    attachments.Add(new(safeName, "application/pdf", pdfBytes));
                }
                await scope.ServiceProvider.GetRequiredService<IHrmsEmailSender>().SendAsync(new(mail.To, mail.Subject, mail.Body,
                    Html:mail.Html,
                    Attachments: attachments,
                    InlineImages: inlineImages,
                    CompanyId: row.CompanyId), ct);
                row.Status = "SENT"; row.SentAt = DateTimeOffset.UtcNow; row.LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var retry = row.Attempts < 5 && CanRetryDelivery(ex);
                row.Status = retry ? retryStatus : "FAILED";
                row.LastError = SafeDeliveryError(ex, retry);
                if (retry) row.NextAttemptAt = DateTimeOffset.UtcNow.Add(RetryDelay(row.Attempts));
                log.LogWarning("Recruitment message {Id} delivery failed on attempt {Attempt}.", id, row.Attempts);
            }
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    private static TimeSpan RetryDelay(int attempt) =>
        TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Max(0, attempt - 1))));

    internal static bool HasPublicUrlPlaceholder(RecruitmentMail mail) =>
        mail.Body.Contains("{{RECRUITMENT_PUBLIC_URL}}", StringComparison.Ordinal) ||
        mail.Html?.Contains("{{RECRUITMENT_PUBLIC_URL}}", StringComparison.Ordinal) == true;

    internal static RecruitmentMail ExpandPlaceholder(RecruitmentMail mail, string placeholder, string value) =>
        mail with { Body = mail.Body.Replace(placeholder, value, StringComparison.Ordinal),
            Html = mail.Html?.Replace(placeholder, value, StringComparison.Ordinal) };

    internal static bool CanRetryDelivery(Exception exception) =>
        exception is not (EmployeeRuleException or MailKit.Security.AuthenticationException) &&
        (exception is not MailKit.Net.Smtp.SmtpCommandException command || (int)command.StatusCode < 500);

    internal static string SafeDeliveryError(Exception exception, bool retry)
    {
        if (exception is EmployeeRuleException rule) return rule.Message;
        var retryNote = retry ? " HRMS will retry automatically." : "";
        if (exception is MailKit.Net.Smtp.SmtpCommandException command)
            return $"The SMTP relay rejected the request (status {(int)command.StatusCode}, {command.ErrorCode})." + retryNote;
        if (exception is MailKit.Security.AuthenticationException)
            return "The SMTP server rejected the configured mailbox credentials.";
        if (exception.GetBaseException() is System.Security.Authentication.AuthenticationException
            || exception is MailKit.Security.SslHandshakeException)
            return "The SMTP TLS certificate could not be verified. Ask the administrator to review the mail-server certificate.";
        if (exception is MailKit.Net.Smtp.SmtpProtocolException || exception.GetBaseException() is System.Net.Sockets.SocketException or TimeoutException)
            return "The connection to the SMTP relay could not be completed." + retryNote;
        if (exception is System.Security.Cryptography.CryptographicException)
            return "The saved email could not be decrypted. Ask the administrator to check the application's data-protection keys.";
        return $"Delivery could not complete ({exception.GetType().Name})." + retryNote;
    }
}
