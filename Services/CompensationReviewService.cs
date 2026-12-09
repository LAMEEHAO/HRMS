using HrmsLogin.Services.Localization;
using System.Data;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CompensationInput(
    long EmployeeId,
    long? AppraisalId,
    long? CertificateId,
    decimal? ProposedSalary,
    decimal BonusAmount,
    DateOnly EffectiveDate,
    string PayPeriod,
    string Reason
);

public sealed class CompensationReviewService(
    HrmsDbContext db,
    AppraisalAuthorization authorization,
    IHrmsAuditWriter audit,
    ICompanyTimeService time,
    ApprovalFlowService approvals
)
{
    public async Task<AppraisalActor> AccessAsync(CancellationToken ct = default)
    {
        var a = await authorization.DemandAsync("compensation-reviews", ct);
        if (!a.Access.CanViewSensitive || a.Access.DataScope != "COMPANY")
            throw new UnauthorizedAccessException();
        return a;
    }

    public async Task<bool> ReadyAsync(CancellationToken ct = default) =>
        await db
            .Database.SqlQueryRaw<int>(
                "SELECT CASE WHEN OBJECT_ID('dbo.compensation_reviews','U') IS NULL THEN 0 ELSE 1 END AS Value"
            )
            .SingleAsync(ct) == 1;

    public async Task<List<CompensationReview>> ListAsync(CancellationToken ct = default)
    {
        var a = await AccessAsync(ct);
        return await db.Set<CompensationReview>()
            .AsNoTracking()
            .Where(x => x.CompanyId == a.CompanyId)
            .OrderByDescending(x => x.Id)
            .Take(100)
            .ToListAsync(ct);
    }

    public static void Validate(CompensationInput i, decimal current, DateOnly today)
    {
        if (i.EmployeeId <= 0 || (i.AppraisalId is null && i.CertificateId is null))
            throw new AppraisalRuleException(
                Loc.T("Select a finalized appraisal or a current course certificate.")
            );
        if (string.IsNullOrWhiteSpace(i.Reason) || i.Reason.Trim().Length > 1000)
            throw new AppraisalRuleException(Loc.T("Enter a reason (up to 1,000 characters)."));
        if (
            i.ProposedSalary is { } salary
            && (salary <= current || salary > 999999999.99m || decimal.Round(salary, 2) != salary)
        )
            throw new AppraisalRuleException(
                Loc.T("Proposed salary must exceed the current salary, with at most two decimal places.")
            );
        if (
            i.BonusAmount < 0
            || i.BonusAmount > 999999999.99m
            || decimal.Round(i.BonusAmount, 2) != i.BonusAmount
            || (i.ProposedSalary is null && i.BonusAmount == 0)
        )
            throw new AppraisalRuleException(
                Loc.T("Enter a salary increase or positive bonus, with at most two decimal places.")
            );
        if (i.EffectiveDate < today || i.EffectiveDate.Day != 1)
            throw new AppraisalRuleException(
                Loc.T("Choose a future month's first day to avoid changing historical payroll.")
            );
        if (
            i.BonusAmount > 0
            && (
                !DateOnly.TryParseExact(
                    i.PayPeriod + "-01",
                    "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None,
                    out var period
                )
                || period < new DateOnly(today.Year, today.Month, 1)
            )
        )
            throw new AppraisalRuleException(
                Loc.T("Choose a valid current or future bonus payroll period (yyyy-MM).")
            );
    }

    private async Task<EmployeeSalaryHistory> Salary(
        long employee,
        DateOnly date,
        CancellationToken ct
    )
    {
        var rows = await db.Set<EmployeeSalaryHistory>()
            .Where(x =>
                x.EmployeeId == employee
                && x.EffectiveFrom <= date
                && (x.EffectiveTo == null || x.EffectiveTo >= date)
            )
            .ToListAsync(ct);
        if (rows.Count != 1 || rows[0].BasicSalary <= 0)
            throw new AppraisalRuleException(
                Loc.T("A single valid salary record is required. Resolve missing or overlapping salaries first.")
            );
        return rows[0];
    }

    private async Task<string> Evidence(
        long company,
        long employee,
        long? appraisal,
        long? certificate,
        int? revision,
        CancellationToken ct
    )
    {
        Appraisal? review = null;
        CourseCertificate? cert = null;
        if (appraisal.HasValue)
        {
            review = await (
                from x in db.Set<Appraisal>()
                join c in db.Set<AppraisalCycle>() on x.AppraisalCycleId equals c.Id
                where
                    x.Id == appraisal
                    && c.CompanyId == company
                    && c.DeletedAt == null
                    && x.EmployeeId == employee
                    && x.DeletedAt == null
                select x
            ).SingleOrDefaultAsync(ct);
            if (
                review is null
                || review.WorkflowState is not ("FINALIZED" or "RELEASED" or "ACKNOWLEDGED")
                || review.ReleasedAt is null
                || review.TotalScore is null
                || (revision.HasValue && revision != review.ReviewRevision)
            )
                throw new AppraisalRuleException(
                    Loc.T("The appraisal must be a currently finalized result for this employee and company.")
                );
        }
        if (certificate.HasValue)
        {
            cert = await (
                from x in db.Set<CourseCertificate>()
                join e in db.Set<CourseEnrollment>() on x.EnrollmentId equals e.Id
                where
                    x.Id == certificate
                    && x.EmployeeId == employee
                    && e.EmployeeId == employee
                    && e.CourseId == x.CourseId
                    && e.CompanyId == company
                    && e.DeletedAt == null
                    && e.Status == "Completed"
                    && x.DeletedAt == null
                    && x.SupersededAt == null
                    && (x.ExpiryDate == null || x.ExpiryDate > DateTimeOffset.UtcNow)
                select x
            ).SingleOrDefaultAsync(ct);
            if (cert is null)
                throw new AppraisalRuleException(
                    Loc.T("Select a current system-issued certificate from a completed enrollment in this company.")
                );
        }
        return JsonSerializer.Serialize(
            new
            {
                AppraisalId = review?.Id,
                Revision = review?.ReviewRevision,
                Score = review?.TotalScore,
                ReleasedAt = review?.ReleasedAt,
                CertificateId = cert?.Id,
                Certificate = cert?.CertificateCode,
                Issued = cert?.IssueDate,
            }
        );
    }

    public async Task ExecuteAsync(
        string operation,
        long id,
        string? version,
        CompensationInput input,
        string? decision,
        CancellationToken ct = default
    )
    {
        await db
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    ct
                );
                var a = await AccessAsync(ct);
                if (!await ReadyAsync(ct))
                    throw new AppraisalRuleException(
                        Loc.T("Compensation setup must be installed before saving reviews.")
                    );
                var today = await time.GetTodayAsync(ct);
                if (
                    a.EmployeeId is null
                    || !await db.Employees.AnyAsync(
                        x =>
                            x.Id == a.EmployeeId
                            && x.CompanyId == a.CompanyId
                            && x.IsActive
                            && x.DeletedAt == null,
                        ct
                    )
                )
                    throw new UnauthorizedAccessException();
                CompensationReview r;
                string? before = null;
                if (operation == "create")
                {
                    AppraisalAuthorization.Operation(a, "create");
                    if (
                        !await db.Employees.AnyAsync(
                            x =>
                                x.Id == input.EmployeeId
                                && x.CompanyId == a.CompanyId
                                && x.IsActive
                                && x.DeletedAt == null,
                            ct
                        )
                    )
                        throw new AppraisalRuleException(
                            Loc.T("Select an active employee in this company.")
                        );
                    var salary = await Salary(input.EmployeeId, input.EffectiveDate, ct);
                    Validate(input, salary.BasicSalary, today);
                    var evidence = await Evidence(
                        a.CompanyId,
                        input.EmployeeId,
                        input.AppraisalId,
                        input.CertificateId,
                        null,
                        ct
                    );
                    if (
                        await db.Set<CompensationReview>()
                            .AnyAsync(
                                x =>
                                    x.CompanyId == a.CompanyId
                                    && x.EmployeeId == input.EmployeeId
                                    && x.ActiveEvidence
                                    && (
                                        (
                                            input.AppraisalId != null
                                            && x.AppraisalId == input.AppraisalId
                                        )
                                        || (
                                            input.CertificateId != null
                                            && x.CertificateId == input.CertificateId
                                        )
                                    ),
                                ct
                            )
                    )
                        throw new AppraisalRuleException(
                            Loc.T("This evidence already has an active compensation review.")
                        );
                    int? rev = input.AppraisalId.HasValue
                        ? await db.Set<Appraisal>()
                            .Where(x => x.Id == input.AppraisalId)
                            .Select(x => (int?)x.ReviewRevision)
                            .SingleAsync(ct)
                        : null;
                    r = new()
                    {
                        CompanyId = a.CompanyId,
                        EmployeeId = input.EmployeeId,
                        AppraisalId = input.AppraisalId,
                        CertificateId = input.CertificateId,
                        AppraisalRevision = rev,
                        SalaryHistoryId = salary.Id,
                        SalaryVersion = Convert.ToBase64String(salary.RowVersion),
                        PreviousSalary = salary.BasicSalary,
                        ProposedSalary = input.ProposedSalary,
                        BonusAmount = input.BonusAmount,
                        EffectiveDate = input.EffectiveDate,
                        PayPeriod = input.BonusAmount > 0 ? input.PayPeriod : "",
                        Reason = input.Reason.Trim(),
                        Evidence = evidence,
                        CreatedBy = a.UserId,
                        ProposerEmployeeId = a.EmployeeId.Value,
                    };
                    db.Add(r);
                }
                else
                {
                    r =
                        await db.Set<CompensationReview>()
                            .SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == a.CompanyId, ct)
                        ?? throw new KeyNotFoundException();
                    if (version != Convert.ToBase64String(r.RowVersion))
                        throw new AppraisalRuleException(
                            Loc.T("This review has changed. Reload before continuing.")
                        );
                    before = JsonSerializer.Serialize(r);
                    switch (operation)
                    {
                        case "edit":
                            AppraisalAuthorization.Operation(a, "edit");
                            RequireState(r, "Draft");
                            if (a.UserId != r.CreatedBy)
                                throw new UnauthorizedAccessException();
                            var baseline = await Salary(r.EmployeeId, input.EffectiveDate, ct);
                            Validate(
                                input with
                                {
                                    EmployeeId = r.EmployeeId,
                                    AppraisalId = r.AppraisalId,
                                    CertificateId = r.CertificateId,
                                },
                                baseline.BasicSalary,
                                today
                            );
                            r.SalaryHistoryId = baseline.Id;
                            r.SalaryVersion = Convert.ToBase64String(baseline.RowVersion);
                            r.PreviousSalary = baseline.BasicSalary;
                            r.ProposedSalary = input.ProposedSalary;
                            r.BonusAmount = input.BonusAmount;
                            r.EffectiveDate = input.EffectiveDate;
                            r.PayPeriod = input.BonusAmount > 0 ? input.PayPeriod : "";
                            r.Reason = input.Reason.Trim();
                            break;
                        case "cancel":
                            if (
                                r.Status == "Applied"
                                || r.Status == "Rejected"
                                || r.Status == "Cancelled"
                            )
                                throw new AppraisalRuleException(
                                    Loc.T("This review cannot be cancelled.")
                                );
                            if (r.Status == "Draft")
                            {
                                AppraisalAuthorization.Operation(a, "edit");
                                if (a.UserId != r.CreatedBy)
                                    throw new UnauthorizedAccessException();
                            }
                            else
                            {
                                AppraisalAuthorization.Operation(a, "approve");
                                Independent(a, r);
                            }
                            if (string.IsNullOrWhiteSpace(decision) || decision.Length > 1000)
                                throw new AppraisalRuleException(Loc.T("Enter a cancellation reason."));
                            r.Status = "Cancelled";
                            r.ActiveEvidence = false;
                            r.DecisionReason = decision.Trim();
                            break;
                        case "submit":
                            AppraisalAuthorization.Operation(a, "edit");
                            RequireState(r, "Draft");
                            await Evidence(
                                r.CompanyId,
                                r.EmployeeId,
                                r.AppraisalId,
                                r.CertificateId,
                                r.AppraisalRevision,
                                ct
                            );
                            r.Status = "Submitted";
                            break;
                        case "approve":
                        case "reject":
                            AppraisalAuthorization.Operation(a, "approve");
                            RequireState(r, "Submitted");
                            Independent(a, r);
                            if (string.IsNullOrWhiteSpace(decision) || decision.Length > 1000)
                                throw new AppraisalRuleException(
                                    Loc.T("Enter a decision reason (up to 1,000 characters).")
                                );
                            if (operation == "approve")
                                await Evidence(
                                    r.CompanyId,
                                    r.EmployeeId,
                                    r.AppraisalId,
                                    r.CertificateId,
                                    r.AppraisalRevision,
                                    ct
                                );
                            r.Status = operation == "approve" ? "Approved" : "Rejected";
                            r.ActiveEvidence = operation == "approve";
                            r.ApprovedBy = a.UserId;
                            r.ApprovedAt = DateTimeOffset.UtcNow;
                            r.DecisionReason = decision.Trim();
                            break;
                        case "apply":
                            AppraisalAuthorization.Operation(a, "edit");
                            RequireState(r, "Approved");
                            if (a.EmployeeId is null || a.EmployeeId == r.EmployeeId)
                                throw new AppraisalRuleException(
                                    Loc.T("You cannot apply a reward to yourself.")
                                );
                            if (
                                !await db.Employees.AnyAsync(
                                    x =>
                                        x.Id == r.EmployeeId
                                        && x.CompanyId == a.CompanyId
                                        && x.IsActive
                                        && x.DeletedAt == null,
                                    ct
                                )
                            )
                                throw new AppraisalRuleException(
                                    Loc.T("The employee is no longer active in this company.")
                                );
                            await Evidence(
                                r.CompanyId,
                                r.EmployeeId,
                                r.AppraisalId,
                                r.CertificateId,
                                r.AppraisalRevision,
                                ct
                            );
                            Validate(
                                new(
                                    r.EmployeeId,
                                    r.AppraisalId,
                                    r.CertificateId,
                                    r.ProposedSalary,
                                    r.BonusAmount,
                                    r.EffectiveDate,
                                    r.PayPeriod,
                                    r.Reason
                                ),
                                r.PreviousSalary,
                                today
                            );
                            var current = await Salary(r.EmployeeId, r.EffectiveDate, ct);
                            if (
                                current.Id != r.SalaryHistoryId
                                || current.BasicSalary != r.PreviousSalary
                                || Convert.ToBase64String(current.RowVersion) != r.SalaryVersion
                            )
                                throw new AppraisalRuleException(
                                    Loc.T("Salary changed after recommendation. Reject and prepare a new review.")
                                );
                            if (r.ProposedSalary.HasValue)
                            {
                                if (
                                    current.EffectiveFrom >= r.EffectiveDate
                                    || await db.Set<EmployeeSalaryHistory>()
                                        .AnyAsync(
                                            x =>
                                                x.EmployeeId == r.EmployeeId
                                                && x.Id != current.Id
                                                && x.EffectiveFrom >= r.EffectiveDate,
                                            ct
                                        )
                                )
                                    throw new AppraisalRuleException(
                                        Loc.T("Resolve existing future salary changes first.")
                                    );
                                if (
                                    await db.PayrollRuns.AnyAsync(
                                        x =>
                                            x.CompanyId == r.CompanyId
                                            && string.Compare(
                                                x.PayPeriod,
                                                r.EffectiveDate.ToString("yyyy-MM")
                                            ) >= 0,
                                        ct
                                    )
                                )
                                    throw new AppraisalRuleException(
                                        Loc.T("Payroll already exists for the salary effective period or later. Choose a future period.")
                                    );
                                current.EffectiveTo = r.EffectiveDate.AddDays(-1);
                                var next = new EmployeeSalaryHistory
                                {
                                    EmployeeId = r.EmployeeId,
                                    EffectiveFrom = r.EffectiveDate,
                                    BasicSalary = r.ProposedSalary.Value,
                                    SalaryTypeId = current.SalaryTypeId,
                                    CurrencyCode = current.CurrencyCode,
                                    ApprovedBy = r.ApprovedBy,
                                    ApprovedAt = r.ApprovedAt,
                                    CreatedBy = a.UserId,
                                    CreatedAt = DateTimeOffset.UtcNow,
                                };
                                db.Add(next);
                                await db.SaveChangesAsync(ct);
                                r.AppliedSalaryId = next.Id;
                            }
                            if (r.BonusAmount > 0)
                            {
                                if (
                                    await db.PayrollRuns.AnyAsync(
                                        x =>
                                            x.CompanyId == r.CompanyId
                                            && x.PayPeriod == r.PayPeriod,
                                        ct
                                    )
                                )
                                    throw new AppraisalRuleException(
                                        Loc.T("Payroll already exists for this bonus period. Create a new recommendation for a future period.")
                                    );
                                var setup = await PayrollSettings.LoadAsync(db, r.CompanyId, ct);
                                if (setup?.BonusEnabled != true)
                                    throw new AppraisalRuleException(
                                        Loc.T("Bonus processing must be enabled in Payroll Setup.")
                                    );
                                var bonus = new EmployeeBonus
                                {
                                    CompanyId = r.CompanyId,
                                    EmployeeId = r.EmployeeId,
                                    PayPeriod = r.PayPeriod,
                                    Amount = r.BonusAmount,
                                    BonusType = "Performance / skills reward",
                                    Reason = $"Compensation review #{r.Id}",
                                    CreatedBy = a.UserId.ToString(),
                                    CreatedAt = DateTime.UtcNow,
                                    ApprovedAt = setup.BonusRequireApproval ? null : DateTime.UtcNow,
                                    ApprovedBy = setup.BonusRequireApproval ? null : a.UserId.ToString(),
                                };
                                if (setup.BonusRequireApproval && await approvals.FindFlowAsync(
                                    r.CompanyId, ApprovalProcess.Bonus, bonus.BonusType, bonus.Amount, ct) == null)
                                    throw new AppraisalRuleException(Loc.T("Set up an approval flow that matches this bonus before applying the review."));
                                db.Add(bonus);
                                await db.SaveChangesAsync(ct);
                                if (setup.BonusRequireApproval)
                                {
                                    bonus.ApprovedBy = null;
                                    bonus.ApprovedAt = null;
                                    var recipient = await db
                                        .Users.Where(x =>
                                            x.EmployeeId == r.EmployeeId
                                            && x.IsActive
                                            && x.DeletedAt == null
                                        )
                                        .Select(x => x.Id)
                                        .FirstOrDefaultAsync(ct);
                                    if (await approvals.StartAsync(
                                        new ApprovalStartInput(
                                            r.CompanyId,
                                            ApprovalProcess.Bonus,
                                            bonus.Id,
                                            recipient,
                                            r.EmployeeId,
                                            bonus.BonusType,
                                            bonus.Amount,
                                            $"Compensation review #{r.Id}"
                                        )
                                    ) is null)
                                        throw new AppraisalRuleException(Loc.T("Set up an approval flow that matches this bonus before applying the review."));
                                }
                                r.AppliedBonusId = bonus.Id;
                            }
                            r.Status = "Applied";
                            r.AppliedAt = DateTimeOffset.UtcNow;
                            break;
                        default:
                            throw new AppraisalRuleException(Loc.T("Unknown compensation action."));
                    }
                }
                await db.SaveChangesAsync(ct);
                audit.RecordChanges(
                    "CompensationReview",
                    before == null ? AuditAction.Create : AuditAction.Update,
                    r.Id,
                    $"Compensation review: {operation}.",
                    r.Status,
                    [
                        new AuditChange
                        {
                            Field = "Review",
                            OldValue = before,
                            NewValue = JsonSerializer.Serialize(r),
                        },
                    ]
                );
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
    }

    public static void RequireState(CompensationReview r, string state)
    {
        if (r.Status != state)
            throw new AppraisalRuleException(
                Loc.T("This action is no longer available. Reload the review.")
            );
    }

    public static void Independent(AppraisalActor a, CompensationReview r)
    {
        if (
            a.EmployeeId is null
            || a.EmployeeId == r.EmployeeId
            || (a.UserId == r.CreatedBy || a.EmployeeId == r.ProposerEmployeeId)
        )
            throw new AppraisalRuleException(
                Loc.T("The approver must be a different staff member from the recipient and proposer.")
            );
    }
}
