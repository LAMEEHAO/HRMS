const fs = require('fs');

// 1. Update RecruitmentCandidates.cshtml.cs
const candFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Pages/Dashboard/RecruitmentCandidates.cshtml.cs';
let candText = fs.readFileSync(candFile, 'utf8');

const oldOfferDictBlock = `        var offerDict = await db.Set<JobOffer>().AsNoTracking()
            .Where(o => appIds.Contains(o.ApplicationId) && o.DeletedAt == null)
            .GroupBy(o => o.ApplicationId)
            .Select(g => g.OrderByDescending(o => o.Id).First())
            .ToDictionaryAsync(o => o.ApplicationId, o => o, ct);

        var interviewCounts = await db.Set<ApplicationInterview>().AsNoTracking()
            .Where(i => appIds.Contains(i.ApplicationId) && i.DeletedAt == null)
            .GroupBy(i => i.ApplicationId)
            .Select(g => new { ApplicationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ApplicationId, x => x.Count, ct);

        Candidates = items.Select(x =>
        {
            formDict.TryGetValue(x.Id, out var form);
            offerDict.TryGetValue(x.Id, out var offer);
            var intCount = interviewCounts.GetValueOrDefault(x.Id, 0);

            var next = RecruitmentNextStep.ForCandidate(
                x.StatusCode,
                form?.Status,
                form?.InvitedAt?.AddDays(7),
                intCount,
                0,
                0,
                offer != null ? "PENDING_APPROVAL" : null
            );

            var displayStatusCode = x.StatusCode;
            if (x.StatusCode == "HIRED")
            {
                displayStatusCode = "HIRED";
            }
            else if (offer != null || x.StatusCode == "OFFER")
            {
                displayStatusCode = "OFFER";
            }
            else if (intCount > 0 || x.StatusCode == "INTERVIEW")
            {
                displayStatusCode = "INTERVIEW";
            }
            else if (x.StatusCode == "SHORTLISTED" && form != null)
            {
                if (form.Status is "SUBMITTED" or "FILLUP_SUBMITTED") displayStatusCode = "SUBMITTED";
                else if (form.Status == "FILLUP_CORRECTION_REQUIRED") displayStatusCode = "CORRECTION_REQUIRED";
                else if (form.Status is "FILLUP_INVITED" or "FILLUP_IN_PROGRESS" or "FORM_INVITED") displayStatusCode = "FORM_INVITED";
            }`;

const newOfferDictBlock = `        var offerDict = await db.Set<JobOffer>().AsNoTracking()
            .Where(o => appIds.Contains(o.ApplicationId) && o.DeletedAt == null)
            .GroupBy(o => o.ApplicationId)
            .Select(g => g.OrderByDescending(o => o.Id).First())
            .ToDictionaryAsync(o => o.ApplicationId, o => o, ct);

        var offerStatusIds = offerDict.Values.Select(o => o.StatusId).Distinct().ToList();
        var offerStatusCodeDict = await db.ReferenceValues.AsNoTracking()
            .Where(r => offerStatusIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.ValueCode, ct);

        var activeOfferIds = offerDict.Values.Select(o => o.Id).Distinct().ToList();
        var approvalTasks = await db.Set<ApprovalTask>().AsNoTracking()
            .Where(t => activeOfferIds.Contains(t.OfferId) && t.DeletedAt == null)
            .OrderBy(t => t.StepOrder)
            .ToListAsync(ct);
        var tasksByOffer = approvalTasks.GroupBy(t => t.OfferId).ToDictionary(g => g.Key, g => g.ToList());

        var interviewCounts = await db.Set<ApplicationInterview>().AsNoTracking()
            .Where(i => appIds.Contains(i.ApplicationId) && i.DeletedAt == null)
            .GroupBy(i => i.ApplicationId)
            .Select(g => new { ApplicationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ApplicationId, x => x.Count, ct);

        Candidates = items.Select(x =>
        {
            formDict.TryGetValue(x.Id, out var form);
            offerDict.TryGetValue(x.Id, out var offer);
            var intCount = interviewCounts.GetValueOrDefault(x.Id, 0);

            var offStatusCode = offer != null ? offerStatusCodeDict.GetValueOrDefault(offer.StatusId, "DRAFT") : null;
            tasksByOffer.TryGetValue(offer?.Id ?? 0, out var tasks);
            var totalSteps = tasks?.Count ?? 0;
            var currentTask = tasks?.FirstOrDefault(t => t.Status == "PENDING");
            var currentStep = currentTask?.StepOrder ?? (totalSteps > 0 ? totalSteps : 1);
            var approver = currentTask != null ? (currentTask.AssignedRoleCode ?? "Approver") : null;

            var next = RecruitmentNextStep.ForCandidate(
                x.StatusCode,
                form?.Status,
                form?.InvitedAt?.AddDays(7),
                intCount,
                0,
                0,
                offStatusCode,
                currentStep,
                totalSteps,
                approver
            );

            var displayStatusCode = x.StatusCode;
            if (x.StatusCode == "HIRED")
            {
                displayStatusCode = "HIRED";
            }
            else if (offer != null)
            {
                displayStatusCode = offStatusCode switch
                {
                    "PENDING_APPROVAL" => "OFFER_PENDING_APPROVAL",
                    "APPROVED" => "OFFER_APPROVED",
                    "SENT" => "OFFER_EXTENDED",
                    "ACCEPTED" => "OFFER_ACCEPTED",
                    "DECLINED" => "DECLINED",
                    _ => "OFFER_PREPARATION"
                };
            }
            else if (x.StatusCode == "OFFER")
            {
                displayStatusCode = "OFFER_PREPARATION";
            }
            else if (intCount > 0 || x.StatusCode == "INTERVIEW")
            {
                displayStatusCode = "INTERVIEW";
            }
            else if (x.StatusCode == "SHORTLISTED" && form != null)
            {
                if (form.Status is "SUBMITTED" or "FILLUP_SUBMITTED") displayStatusCode = "SUBMITTED";
                else if (form.Status == "FILLUP_CORRECTION_REQUIRED") displayStatusCode = "CORRECTION_REQUIRED";
                else if (form.Status is "FILLUP_INVITED" or "FILLUP_IN_PROGRESS" or "FORM_INVITED") displayStatusCode = "FORM_INVITED";
            }`;

if (!candText.replace(/\r\n/g, '\n').includes(oldOfferDictBlock.replace(/\r\n/g, '\n'))) {
  console.error('RecruitmentCandidates block not found');
  process.exit(1);
}

candText = candText.replace(/\r\n/g, '\n').replace(oldOfferDictBlock.replace(/\r\n/g, '\n'), newOfferDictBlock.replace(/\r\n/g, '\n')).replace(/\n/g, '\r\n');
fs.writeFileSync(candFile, candText, 'utf8');
console.log('RecruitmentCandidates updated!');

// 2. Update RecruitmentOffers.cshtml.cs
const offFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Pages/Dashboard/RecruitmentOffers.cshtml.cs';
let offText = fs.readFileSync(offFile, 'utf8');

const oldOffersBlock = `        Offers = items.Select(x =>
        {
            tasksByOffer.TryGetValue(x.Id, out var tasks);
            var totalSteps = tasks?.Count ?? 0;
            var currentTask = tasks?.FirstOrDefault(t => t.Status == "PENDING");
            var currentStep = currentTask?.StepOrder ?? (totalSteps > 0 ? totalSteps : 1);
            var approver = currentTask != null ? (currentTask.AssignedRoleCode ?? "Approver") : null;

            var approvalProgress = totalSteps > 0
                ? (currentTask != null ? $"Step {currentStep} of {totalSteps} ({approver})" : "Approved")
                : "No workflow";

            var next = RecruitmentNextStep.ForOffer(x.StatusCode, currentStep, totalSteps, approver, "DELIVERED", x.AcceptedAt != null ? "ACCEPTED" : null);

            var canConvertRow = canConvertGeneral && x.AcceptedAt != null && !x.IsConverted;

            return new OfferRow(
                x.Id,
                x.OfferNo,
                x.ApplicationId,
                x.CandidateName,
                x.PositionTitle,
                x.BasicSalary,
                x.StatusCode,
                next.Stage,
                next.NextStep,
                approvalProgress,
                x.OfferDate,
                x.ExpiryDate,
                x.AcceptedAt,
                canConvertRow,
                x.ArchivedAt != null
            );
        }).ToList();`;

const newOffersBlock = `        var draftedOffers = items.Select(x =>
        {
            tasksByOffer.TryGetValue(x.Id, out var tasks);
            var totalSteps = tasks?.Count ?? 0;
            var currentTask = tasks?.FirstOrDefault(t => t.Status == "PENDING");
            var currentStep = currentTask?.StepOrder ?? (totalSteps > 0 ? totalSteps : 1);
            var approver = currentTask != null ? (currentTask.AssignedRoleCode ?? "Approver") : null;

            var approvalProgress = totalSteps switch
            {
                0 => "No workflow",
                1 => currentTask != null ? $"Step 1 of 1 ({approver})" : "Approved",
                _ => currentTask != null ? $"Step {currentStep} of {totalSteps} ({approver})" : "Approved"
            };

            var next = RecruitmentNextStep.ForOffer(x.StatusCode, currentStep, totalSteps, approver, "DELIVERED", x.AcceptedAt != null ? "ACCEPTED" : null);

            var canConvertRow = canConvertGeneral && x.AcceptedAt != null && !x.IsConverted;

            return new OfferRow(
                x.Id,
                x.OfferNo,
                x.ApplicationId,
                x.CandidateName,
                x.PositionTitle,
                x.BasicSalary,
                x.StatusCode,
                next.Stage,
                next.NextStep,
                approvalProgress,
                x.OfferDate,
                x.ExpiryDate,
                x.AcceptedAt,
                canConvertRow,
                x.ArchivedAt != null
            );
        }).ToList();

        var pendingDraftOffers = new List<OfferRow>();
        if (filter is "all" or "needs-action")
        {
            var offerStatusId = await db.ReferenceValues
                .Where(r => r.ReferenceType.TypeCode == "APPLICATION_STATUS" && r.ValueCode == "OFFER" && r.DeletedAt == null)
                .Select(r => (long?)r.Id)
                .FirstOrDefaultAsync(ct);

            if (offerStatusId.HasValue)
            {
                var draftNeededApps = await (
                    from a in db.Set<JobApplication>().AsNoTracking()
                    join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into pers
                    from p in pers.DefaultIfEmpty()
                    join pos in db.Positions.AsNoTracking() on a.AppliedPositionId equals pos.Id into poss
                    from pos in poss.DefaultIfEmpty()
                    join v in db.Set<JobVacancy>().AsNoTracking() on a.VacancyId equals v.Id into vacs
                    from v in vacs.DefaultIfEmpty()
                    where a.AppliedCompanyId == companyId
                        && a.StatusId == offerStatusId.Value
                        && a.DeletedAt == null && a.ArchivedAt == null
                        && !db.Set<JobOffer>().Any(o => o.ApplicationId == a.Id && o.DeletedAt == null)
                    select new
                    {
                        a.Id,
                        a.ApplicationNo,
                        CandidateName = p != null ? p.FullName : a.ApplicationNo,
                        PositionTitle = pos != null ? pos.PositionTitle : (v != null ? v.Title : "Unspecified Position"),
                        a.ApplicationDate
                    }
                ).ToListAsync(ct);

                if (!string.IsNullOrWhiteSpace(Search))
                {
                    var s = Search.Trim().ToLower();
                    draftNeededApps = draftNeededApps
                        .Where(x => x.ApplicationNo.ToLower().Contains(s) || x.CandidateName.ToLower().Contains(s) || x.PositionTitle.ToLower().Contains(s))
                        .ToList();
                }

                pendingDraftOffers = draftNeededApps.Select(a => new OfferRow(
                    0,
                    "(Draft required)",
                    a.Id,
                    a.CandidateName,
                    a.PositionTitle,
                    null,
                    "OFFER_PREPARATION",
                    "Offers",
                    "Hiring decision: Offer · Prepare job offer",
                    "Not started",
                    DateOnly.FromDateTime(a.ApplicationDate.DateTime),
                    null,
                    null,
                    false,
                    false
                )).ToList();
            }
        }

        Offers = pendingDraftOffers.Concat(draftedOffers).ToList();`;

if (!offText.replace(/\r\n/g, '\n').includes(oldOffersBlock.replace(/\r\n/g, '\n'))) {
  console.error('RecruitmentOffers block not found');
  process.exit(1);
}

offText = offText.replace(/\r\n/g, '\n').replace(oldOffersBlock.replace(/\r\n/g, '\n'), newOffersBlock.replace(/\r\n/g, '\n')).replace(/\n/g, '\r\n');
fs.writeFileSync(offFile, offText, 'utf8');
console.log('RecruitmentOffers.cshtml.cs updated!');

// 3. Update RecruitmentOffers.cshtml
const offViewFile = 'c:/Users/user/Documents/work/HQHRMS-fukit/Pages/Dashboard/RecruitmentOffers.cshtml';
let offViewText = fs.readFileSync(offViewFile, 'utf8');

const oldOfferNumberCell = `                                <td style="padding: 12px; font-weight: 600;">
                                    <a href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "view", id = o.Id })">
                                        @o.OfferNo
                                    </a>
                                    <div style="font-size: 0.8rem; color: var(--dash-muted, #677287); font-weight: normal;">
                                        Date: @o.OfferDate.ToString("d MMM yyyy")
                                    </div>
                                </td>`;

const newOfferNumberCell = `                                <td style="padding: 12px; font-weight: 600;">
                                    @if (o.Id > 0)
                                    {
                                        <a href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "view", id = o.Id })">
                                            @o.OfferNo
                                        </a>
                                        <div style="font-size: 0.8rem; color: var(--dash-muted, #677287); font-weight: normal;">
                                            Date: @o.OfferDate.ToString("d MMM yyyy")
                                        </div>
                                    }
                                    else
                                    {
                                        <span style="color: var(--dash-muted, #677287); font-style: italic;">Draft pending</span>
                                        <div style="font-size: 0.8rem; color: var(--dash-muted, #677287); font-weight: normal;">
                                            Recommended @o.OfferDate.ToString("d MMM yyyy")
                                        </div>
                                    }
                                </td>`;

const oldOfferActionCell = `                                <td style="padding: 12px; text-align: right;">
                                    @if (o.CanConvert)
                                    {
                                        <a class="dashboard-button small primary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "convert", id = o.Id })">
                                            Convert to employee
                                        </a>
                                    }
                                    else
                                    {
                                        <a class="dashboard-button small secondary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "view", id = o.Id })">
                                            Manage
                                        </a>
                                    }
                                </td>`;

const newOfferActionCell = `                                <td style="padding: 12px; text-align: right;">
                                    @if (o.Id == 0)
                                    {
                                        <a class="dashboard-button small primary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "add", applicationId = o.ApplicationId })">
                                            + Prepare offer
                                        </a>
                                    }
                                    else if (o.CanConvert)
                                    {
                                        <a class="dashboard-button small primary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "convert", id = o.Id })">
                                            Convert to employee
                                        </a>
                                    }
                                    else
                                    {
                                        <a class="dashboard-button small secondary" href="@Url.Page("/Dashboard/Recruitment", new { roleDashboard = role, section = "job-offers", mode = "view", id = o.Id })">
                                            Manage
                                        </a>
                                    }
                                </td>`;

let viewNorm = offViewText.replace(/\r\n/g, '\n');
if (viewNorm.includes(oldOfferNumberCell.replace(/\r\n/g, '\n'))) {
  viewNorm = viewNorm.replace(oldOfferNumberCell.replace(/\r\n/g, '\n'), newOfferNumberCell.replace(/\r\n/g, '\n'));
}
if (viewNorm.includes(oldOfferActionCell.replace(/\r\n/g, '\n'))) {
  viewNorm = viewNorm.replace(oldOfferActionCell.replace(/\r\n/g, '\n'), newOfferActionCell.replace(/\r\n/g, '\n'));
}
fs.writeFileSync(offViewFile, viewNorm.replace(/\n/g, '\r\n'), 'utf8');
console.log('RecruitmentOffers.cshtml updated!');
