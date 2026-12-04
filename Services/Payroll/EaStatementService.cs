using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record EaIssue(string Severity, string? FieldKey, string Message)
{
    public const string Error = "Error";
    public const string Warning = "Warning";
    public const string Info = "Info";
}

public sealed record EaGenerateResult(int Created, int Refreshed, int Locked, int LockedChanged, int SkippedRunsWithoutPayDate, int Employees);

public sealed record EaActionResult(bool Ok, string Message, IReadOnlyList<string>? Errors = null);

/// <summary>
/// Builds each employee's EA form from approved payroll, validates it, lets an approver correct it
/// by hand (every change is audited) and then confirms and issues it.
/// </summary>
public sealed class EaStatementService
{
    // Payroll runs whose money has been approved for payment. The status text differs between screens.
    private static readonly string[] CountedRunStatuses =
    {
        "Approved",
        "Bank File Generated",
        "Bank File Sent",
        "BankFileSent",
        "Paid",
    };

    private const decimal ChildReliefPerChild = 2000m; // same simplification the PCB calculator uses

    private readonly HrmsDbContext _db;
    private readonly PersonalDataProtector _protector;

    public EaStatementService(HrmsDbContext db, PersonalDataProtector protector)
    {
        _db = db;
        _protector = protector;
    }

    // ------------------------------------------------------------------
    // Employer settings
    // ------------------------------------------------------------------

    public async Task<EaEmployerSettings> GetEmployerSettingsAsync(long companyId, CancellationToken ct = default) =>
        await _db.Set<EaEmployerSettings>().AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct)
        ?? new EaEmployerSettings { CompanyId = companyId };

    public async Task SaveEmployerSettingsAsync(
        long companyId,
        EaEmployerSettings input,
        string user,
        CancellationToken ct = default
    )
    {
        var row = await _db.Set<EaEmployerSettings>().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        if (row is null)
        {
            row = new EaEmployerSettings { CompanyId = companyId };
            _db.Set<EaEmployerSettings>().Add(row);
        }

        row.EmployerTin = Clean(input.EmployerTin, 60);
        row.EmployerENo = Clean(input.EmployerENo, 60);
        row.OfficerName = Clean(input.OfficerName, 200);
        row.OfficerDesignation = Clean(input.OfficerDesignation, 200);
        row.LhdnBranch = Clean(input.LhdnBranch, 100);
        row.UpdatedBy = user;
        row.UpdatedAt = DateTime.Now;
        await _db.SaveChangesAsync(ct);
    }

    // ------------------------------------------------------------------
    // Queries
    // ------------------------------------------------------------------

    public Task<EaStatement?> GetAsync(long companyId, long id, CancellationToken ct = default) =>
        _db.Set<EaStatement>().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);

    public Task<List<EaStatement>> ListAsync(long companyId, int year, CancellationToken ct = default) =>
        _db.Set<EaStatement>()
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TaxYear == year && x.Status != EaStatementStatus.Superseded)
            .OrderBy(x => x.EmployeeName)
            .ToListAsync(ct);

    public Task<List<EaStatementAudit>> AuditAsync(long statementId, CancellationToken ct = default) =>
        _db.Set<EaStatementAudit>()
            .AsNoTracking()
            .Where(x => x.StatementId == statementId)
            .OrderByDescending(x => x.Id)
            .Take(200)
            .ToListAsync(ct);

    /// <summary>The statements an employee may see: issued only, newest version per year.</summary>
    public async Task<List<EaStatement>> ListIssuedForEmployeeAsync(long employeeId, CancellationToken ct = default)
    {
        var rows = await _db.Set<EaStatement>()
            .AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.Status == EaStatementStatus.Issued)
            .ToListAsync(ct);
        return rows.GroupBy(x => x.TaxYear).Select(g => g.OrderByDescending(x => x.Version).First()).OrderByDescending(x => x.TaxYear).ToList();
    }

    // ------------------------------------------------------------------
    // Generation from payroll
    // ------------------------------------------------------------------

    public async Task<EaGenerateResult> GenerateAsync(long companyId, int year, string user, CancellationToken ct = default)
    {
        var now = DateTime.Now;

        // 1. Approved payroll paid in the calendar year (EA is on the year income was paid).
        var runs = await _db.Set<PayrollRun>()
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.Status != null && CountedRunStatuses.Contains(r.Status))
            .Select(r => new { r.PayrollRunID, r.PayDate })
            .ToListAsync(ct);
        var skippedNoPayDate = runs.Count(r => r.PayDate == null);
        var runIds = runs.Where(r => r.PayDate != null && r.PayDate.Value.Year == year).Select(r => r.PayrollRunID).ToList();

        List<PayrollItem> items = new();
        if (runIds.Count > 0)
        {
            items = await _db.Set<PayrollItem>()
                .AsNoTracking()
                .Where(i => runIds.Contains(i.PayrollRunId) && !i.IsExcluded)
                .ToListAsync(ct);
        }
        var byEmployee = items.GroupBy(i => i.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());
        var empIds = byEmployee.Keys.ToList();

        // 2. Reference data.
        var employees = await _db.Set<Employee>().AsNoTracking().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var positionIds = employees.Values.Select(e => e.PositionId).Distinct().ToList();
        var positions = await _db.Set<Position>().AsNoTracking().Where(p => positionIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.PositionTitle, ct);
        var personal = (await _db.Set<EmployeePersonalProfile>().AsNoTracking().Where(p => empIds.Contains(p.EmployeeId) && p.DeletedAt == null).ToListAsync(ct))
            .GroupBy(p => p.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Id).First());
        var statutory = (await _db.Set<EmployeeStatutoryProfile>().AsNoTracking().Where(p => empIds.Contains(p.EmployeeId) && p.DeletedAt == null).ToListAsync(ct))
            .GroupBy(p => p.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Id).First());
        var pcbProfiles = (await _db.Set<EmployeePcbProfile>().AsNoTracking().Where(p => empIds.Contains(p.EmployeeId) && p.TaxYear == year).ToListAsync(ct))
            .GroupBy(p => p.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Id).First());
        var history = (await _db.Set<EmployeePcbHistory>().AsNoTracking().Where(h => h.PayrollRunId != null && runIds.Contains(h.PayrollRunId.Value)).ToListAsync(ct))
            .GroupBy(h => h.EmployeeId).ToDictionary(g => g.Key, g => g.Sum(h => h.MtdPaid));
        var claims = (await _db.Set<EmployeePcbReliefClaim>().AsNoTracking().Where(c => empIds.Contains(c.EmployeeId) && c.TaxYear == year && c.Status == "Approved").ToListAsync(ct))
            .GroupBy(c => c.EmployeeId).ToDictionary(g => g.Key, g => g.ToList());

        var company = await _db.Set<Company>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
        var settings = await GetEmployerSettingsAsync(companyId, ct);

        // 3. Existing statements for the year (current versions only).
        var existing = await _db.Set<EaStatement>()
            .Where(s => s.CompanyId == companyId && s.TaxYear == year && s.Status != EaStatementStatus.Superseded)
            .ToListAsync(ct);
        var existingByEmployee = existing.GroupBy(s => s.EmployeeId).ToDictionary(g => g.Key, g => g.OrderByDescending(s => s.Version).First());
        var nextSeq = existing.Count == 0 ? 1 : existing.Max(s => SerialSequence(s.SerialNo)) + 1;

        int created = 0, refreshed = 0, locked = 0, lockedChanged = 0;
        var audits = new List<EaStatementAudit>();

        foreach (var (employeeId, rows) in byEmployee.OrderBy(kv => employees.TryGetValue(kv.Key, out var e) ? e.FullName : "", StringComparer.OrdinalIgnoreCase))
        {
            employees.TryGetValue(employeeId, out var employee);
            personal.TryGetValue(employeeId, out var pp);
            statutory.TryGetValue(employeeId, out var sp);
            pcbProfiles.TryGetValue(employeeId, out var pcbProfile);
            claims.TryGetValue(employeeId, out var employeeClaims);
            history.TryGetValue(employeeId, out var ledgerMtd);
            string? designation = employee is not null && positions.TryGetValue(employee.PositionId, out var title) ? title : null;

            var fresh = BuildFresh(year, companyId, employeeId, rows, employee, designation, pp, sp, pcbProfile, employeeClaims, ledgerMtd, company, settings);
            var snapshot = Snapshot(fresh);
            var hash = Hash(snapshot);

            if (!existingByEmployee.TryGetValue(employeeId, out var current))
            {
                fresh.SerialNo = $"EA/{year}/{nextSeq++:0000}";
                fresh.Status = EaStatementStatus.Draft;
                fresh.GeneratedAt = now;
                fresh.GeneratedBy = user;
                fresh.AutoSnapshotJson = JsonSerializer.Serialize(snapshot);
                fresh.SourceHash = hash;
                _db.Set<EaStatement>().Add(fresh);
                audits.Add(NewAudit(fresh, "Generated", null, null, null, "Generated from payroll", user, now));
                created++;
                continue;
            }

            if (current.Status != EaStatementStatus.Draft)
            {
                // Confirmed / issued forms are never rewritten; just flag when payroll moved underneath them.
                locked++;
                var changed = current.SourceHash != hash;
                if (changed != current.SourceChanged)
                {
                    current.SourceChanged = changed;
                }

                if (changed)
                    lockedChanged++;
                continue;
            }

            if (RefreshDraft(current, fresh, snapshot, hash, user, now, audits))
                refreshed++;
        }

        _db.Set<EaStatementAudit>().AddRange(audits);
        await _db.SaveChangesAsync(ct);
        return new EaGenerateResult(created, refreshed, locked, lockedChanged, skippedNoPayDate, byEmployee.Count);
    }

    private EaStatement BuildFresh(
        int year,
        long companyId,
        long employeeId,
        List<PayrollItem> rows,
        Employee? employee,
        string? designation,
        EmployeePersonalProfile? personal,
        EmployeeStatutoryProfile? statutory,
        EmployeePcbProfile? pcbProfile,
        List<EmployeePcbReliefClaim>? claims,
        decimal ledgerMtd,
        Company? company,
        EaEmployerSettings settings
    )
    {
        var notes = new List<string>();
        var s = new EaStatement
        {
            CompanyId = companyId,
            EmployeeId = employeeId,
            TaxYear = year,
            EmployeeName = employee?.FullName ?? rows.Select(r => r.EmployeeName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "",
            JobDesignation = designation,
            StaffNo = employee?.EmployeeNo ?? rows.Select(r => r.EmployeeNumber).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
            PayrollMonths = rows.Count,
        };

        var icNo = Plain(personal?.EncryptedNricOrPassport);
        var passportNo = Plain(personal?.EncryptedPassportNo);
        if (icNo.Length > 0 && passportNo.Length > 0)
        {
            var digits = icNo.Replace("-", "").Replace(" ", "");
            s.EncIcNo = _protector.Encrypt(Regex.IsMatch(digits, @"^\d{12}$") ? digits : icNo);
            s.EncPassportNo = _protector.Encrypt(passportNo);
        }
        else if (passportNo.Length > 0)
        {
            s.EncPassportNo = _protector.Encrypt(passportNo);
        }
        else if (icNo.Length > 0)
        {
            var digits = icNo.Replace("-", "").Replace(" ", "");
            if (Regex.IsMatch(digits, @"^\d{12}$"))
                s.EncIcNo = _protector.Encrypt(digits);
            else
                s.EncPassportNo = _protector.Encrypt(icNo);
        }

        s.EncEpfNo = _protector.Encrypt(Plain(statutory?.EncryptedEpfNumber));
        s.EncSocsoNo = _protector.Encrypt(Plain(statutory?.EncryptedSocsoNumber));
        s.EncEmployeeTin = _protector.Encrypt(Plain(statutory?.EncryptedIncomeTaxNumber));

        // Employment dates are only shown when employed for part of the year.
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        if (employee is not null)
        {
            if (employee.DateOfJoining > yearStart && employee.DateOfJoining <= yearEnd)
                s.EmploymentStart = employee.DateOfJoining;
            var left = employee.LastWorkingDate ?? employee.ResignationDate;
            if (left is { } leftDate && leftDate >= yearStart && leftDate < yearEnd)
                s.EmploymentEnd = leftDate;
        }

        // Part B / E / F straight from payroll items.
        s.B1aSalary = Round(rows.Sum(r => r.BasicSalary + r.Overtime - r.UnpaidLeaveDeduction));
        s.B1bBonus = Round(rows.Sum(r => r.Bonus));
        s.B1cAllowances = Round(rows.Sum(r => r.TaxableAllowance));
        s.FExempt = Round(rows.Sum(r => r.NonTaxableAllowance));
        s.E1Epf = Round(rows.Sum(r => r.EpfEmployee));
        s.E2Socso = Round(rows.Sum(r => r.SocsoEmployee));
        s.D1Mtd = Round(rows.Sum(r => r.Pcb));
        s.RefTaxablePay = Round(rows.Sum(r => r.TaxablePay));
        s.RefPcbHistory = Round(ledgerMtd);

        // Allowance amounts that carry-overs / approved claims added after the calculation are not split
        // into taxable and exempt. They are reported as taxable until the approver decides otherwise.
        var unclassified = Round(rows.Sum(r => r.Allowance - r.TaxableAllowance - r.NonTaxableAllowance));
        if (Math.Abs(unclassified) >= 0.01m)
        {
            s.B1cAllowances = Round(s.B1cAllowances + unclassified);
            notes.Add(
                $"RM {unclassified:N2} of claims / payroll adjustments was not marked taxable or tax-exempt. It is included in B1(c) as taxable; move it to F if it is a tax-exempt reimbursement."
            );
        }

        if (s.B1cAllowances > 0)
            s.B1cDetails = "Taxable allowances";
        if (s.E1Epf > 0)
            s.E1FundName = "KWSP (EPF)";

        // Part D from the PCB profile and approved TP1 claims.
        if (claims is not null)
        {
            s.D5aTp1Relief = Round(claims.Where(c => c.ClaimType == "Relief").Sum(c => c.Amount));
            s.D3Zakat = Round(claims.Where(c => c.ClaimType == "Zakat" && c.DeductedFromPayslip).Sum(c => c.Amount));
            s.D5bTp1Zakat = Round(claims.Where(c => c.ClaimType == "Zakat" && !c.DeductedFromPayslip).Sum(c => c.Amount));
        }

        if (pcbProfile is not null)
        {
            s.ChildrenQualified = Math.Max(0, pcbProfile.QualifyingChildCount);
            s.D6ChildRelief = pcbProfile.TaxCategory == 1 ? 0m : s.ChildrenQualified * ChildReliefPerChild;
            if (pcbProfile.ChildrenHigherEducation + pcbProfile.DisabledChildren + pcbProfile.DisabledChildrenHigherEducation > 0)
                notes.Add("This employee has children in higher education or disabled children. D6 uses the same per-child amount as the PCB calculation; check it against the employee's TP1.");
        }
        else
        {
            notes.Add($"No PCB profile for {year}, so the number of children and child relief (A8, D6) are 0. Enter them if the employee submitted a TP1.");
        }

        if (rows.Count < 12 && s.EmploymentStart is null && s.EmploymentEnd is null)
            notes.Add($"Only {rows.Count} month(s) of approved payroll were paid in {year}, but the employee is not recorded as joining or leaving that year. Check that no payroll month is missing.");

        // Employer block.
        s.EmployerName = company?.CompanyName ?? "";
        s.EmployerAddress = company?.Address;
        s.EmployerPhone = company?.Phone;
        s.EmployerTin = settings.EmployerTin;
        s.EmployerENo = settings.EmployerENo;
        s.OfficerName = settings.OfficerName;
        s.OfficerDesignation = settings.OfficerDesignation;
        s.LhdnBranch = settings.LhdnBranch;
        s.GenerationNotes = notes.Count == 0 ? null : string.Join("\n", notes);
        return s;
    }

    /// <summary>Updates a draft from fresh payroll figures but keeps every box the approver edited by hand.</summary>
    private bool RefreshDraft(
        EaStatement current,
        EaStatement fresh,
        Dictionary<string, string> snapshot,
        string hash,
        string user,
        DateTime now,
        List<EaStatementAudit> audits
    )
    {
        var edited = EditedSet(current);
        var any = false;
        foreach (var def in EaFieldCatalog.All)
        {
            if (edited.Contains(def.Key))
                continue;
            var existingValue = def.Get(current, _protector);
            var newValue = snapshot[def.Key];
            if (string.Equals(existingValue, newValue, StringComparison.Ordinal))
                continue;
            def.Set(current, _protector, newValue);
            audits.Add(NewAudit(current, "Regenerated", def, existingValue, newValue, "Payroll data changed", user, now));
            any = true;
        }

        current.AutoSnapshotJson = JsonSerializer.Serialize(snapshot);
        current.SourceHash = hash;
        current.SourceChanged = false;
        current.GenerationNotes = fresh.GenerationNotes;
        current.RefTaxablePay = fresh.RefTaxablePay;
        current.RefPcbHistory = fresh.RefPcbHistory;
        current.PayrollMonths = fresh.PayrollMonths;
        current.GeneratedAt = now;
        current.GeneratedBy = user;
        return any;
    }

    // ------------------------------------------------------------------
    // Validation
    // ------------------------------------------------------------------

    public IReadOnlyList<EaIssue> Validate(EaStatement s)
    {
        var issues = new List<EaIssue>();
        void Error(string? key, string message) => issues.Add(new EaIssue(EaIssue.Error, key, message));
        void Warn(string? key, string message) => issues.Add(new EaIssue(EaIssue.Warning, key, message));

        var ic = Plain(s.EncIcNo);
        var passport = Plain(s.EncPassportNo);
        var tin = Plain(s.EncEmployeeTin);

        if (string.IsNullOrWhiteSpace(s.EmployeeName))
            Error("EmployeeName", "Employee name is missing.");
        if (ic.Length == 0 && passport.Length == 0)
            Error("IcNo", "Enter either the new I.C. number or the passport number.");
        if (ic.Length > 0 && !Regex.IsMatch(ic.Replace("-", ""), @"^\d{12}$"))
            Warn("IcNo", "The I.C. number is not 12 digits. Check it, or enter the passport number instead.");
        if (tin.Length == 0)
            Warn("EmployeeTin", "Employee's TIN is missing. LHDN normally expects it on the EA form; leave blank only if the employee has none yet.");
        if (s.E1Epf > 0 && Plain(s.EncEpfNo).Length == 0)
            Warn("EpfNo", "EPF was deducted but the EPF number is missing.");
        if (s.E2Socso > 0 && Plain(s.EncSocsoNo).Length == 0)
            Warn("SocsoNo", "SOCSO was deducted but the SOCSO number is missing.");
        if (s.E1Epf > 0 && string.IsNullOrWhiteSpace(s.E1FundName))
            Warn("E1FundName", "Name of the provident fund is missing.");
        if (s.B1cAllowances > 0 && string.IsNullOrWhiteSpace(s.B1cDetails))
            Warn("B1cDetails", "B1(c) has an amount but no details of payment.");
        if (s.B1fGratuity > 0 && string.IsNullOrWhiteSpace(s.B1fPeriod))
            Warn("B1fPeriod", "Gratuity is entered but the period is missing.");
        if (s.B2Arrears > 0 && string.IsNullOrWhiteSpace(s.B2Type))
            Warn("B2Type", "Arrears are entered but the type of income is missing.");
        if (s.B3BenefitsInKind > 0 && string.IsNullOrWhiteSpace(s.B3Details))
            Warn("B3Details", "Benefits in kind are entered but not specified.");
        if (s.B4Accommodation > 0 && string.IsNullOrWhiteSpace(s.B4Address))
            Warn("B4Address", "Living accommodation is entered but its address is missing.");

        if (s.EmploymentStart is { } start && s.EmploymentEnd is { } end && end < start)
            Error("EmploymentEnd", "Date of cessation is before the date of commencement.");
        if (s.EmploymentStart is { } st && st.Year != s.TaxYear)
            Error("EmploymentStart", $"Date of commencement is not in {s.TaxYear}.");
        if (s.EmploymentEnd is { } en && en.Year != s.TaxYear)
            Error("EmploymentEnd", $"Date of cessation is not in {s.TaxYear}.");

        if (s.TotalIncome <= 0 && s.FExempt <= 0)
            Warn("B1aSalary", "The form has no income at all.");
        if (s.D1Mtd > s.TotalIncome && s.TotalIncome > 0)
            Warn("D1Mtd", "Monthly tax deductions are higher than total income.");

        // Reconciliation against payroll.
        var b1 = s.B1aSalary + s.B1bBonus + s.B1cAllowances;
        if (Math.Abs(b1 - s.RefTaxablePay) > 1.00m && s.RefTaxablePay > 0)
            Warn(
                "B1aSalary",
                $"B1(a)+(b)+(c) is RM {b1:N2} but payroll taxable pay for the year is RM {s.RefTaxablePay:N2} (difference RM {b1 - s.RefTaxablePay:N2}). This is expected if overtime is not PCB-applicable or you edited the amounts; otherwise check the figures."
            );
        if (Math.Abs(s.D1Mtd - s.RefPcbHistory) > 0.05m && s.RefPcbHistory > 0)
            Warn("D1Mtd", $"D1 is RM {s.D1Mtd:N2} but the PCB ledger totals RM {s.RefPcbHistory:N2} for the same payroll runs.");

        // Employer block.
        if (string.IsNullOrWhiteSpace(s.EmployerName))
            Error("EmployerName", "Employer name is missing.");
        if (string.IsNullOrWhiteSpace(s.EmployerTin))
            Error("EmployerTin", "Employer TIN is missing. Set it under Employer details.");
        if (string.IsNullOrWhiteSpace(s.EmployerENo))
            Warn("EmployerENo", "Employer E number is missing.");
        if (string.IsNullOrWhiteSpace(s.OfficerName))
            Warn("OfficerName", "Name of officer is missing.");
        if (string.IsNullOrWhiteSpace(s.EmployerAddress))
            Warn("EmployerAddress", "Employer address is missing.");

        // Generator notes and change tracking.
        foreach (var note in (s.GenerationNotes ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Warn(null, note.Trim());
        if (s.SourceChanged)
            Warn(null, "Payroll data has changed since this form was confirmed. Reopen it and regenerate before issuing.");
        var editedCount = EditedSet(s).Count;
        if (editedCount > 0)
            issues.Add(new EaIssue(EaIssue.Info, null, $"{editedCount} box(es) were changed by hand and are kept when payroll is regenerated."));

        return issues;
    }

    // ------------------------------------------------------------------
    // Editing
    // ------------------------------------------------------------------

    public async Task<EaActionResult> UpdateAsync(
        long companyId,
        long id,
        IReadOnlyDictionary<string, string?> submitted,
        string? reason,
        string user,
        bool canEditSensitive,
        CancellationToken ct = default
    )
    {
        var s = await GetAsync(companyId, id, ct);
        if (s is null)
            return new(false, "EA form not found.");
        if (s.Status != EaStatementStatus.Draft)
            return new(false, "Only a draft can be edited. Reopen the form first.");

        var errors = new List<string>();
        var changes = new List<(EaFieldDef Def, string Old, string New)>();
        foreach (var (key, raw) in submitted)
        {
            if (!EaFieldCatalog.ByKey.TryGetValue(key, out var def))
                continue;
            if (!EaFieldCatalog.TryNormalize(def, raw, out var normalized, out var error))
            {
                errors.Add($"{def.Label}: {error}");
                continue;
            }

            var currentValue = def.Get(s, _protector);
            if (string.Equals(currentValue, normalized, StringComparison.Ordinal))
                continue;
            if (def.Sensitive && !canEditSensitive)
            {
                errors.Add($"{def.Label}: you do not have permission to change identity or statutory numbers.");
                continue;
            }

            changes.Add((def, currentValue, normalized));
        }

        if (errors.Count > 0)
            return new(false, "Nothing was saved. Fix the highlighted values and try again.", errors);
        if (changes.Count == 0)
            return new(true, "No changes to save.");
        if (string.IsNullOrWhiteSpace(reason))
            return new(false, "Enter a reason for the change so it can be audited.", new[] { "Reason is required when you change a value." });

        var now = DateTime.Now;
        var auto = ReadSnapshot(s);
        var edited = EditedSet(s);
        foreach (var (def, oldValue, newValue) in changes)
        {
            def.Set(s, _protector, newValue);
            if (auto.TryGetValue(def.Key, out var autoValue) && string.Equals(autoValue, newValue, StringComparison.Ordinal))
                edited.Remove(def.Key);
            else
                edited.Add(def.Key);
            _db.Set<EaStatementAudit>().Add(NewAudit(s, "Edited", def, oldValue, newValue, reason.Trim(), user, now));
        }

        s.EditedFields = edited.Count == 0 ? null : string.Join(",", edited.OrderBy(k => k, StringComparer.Ordinal));
        s.LastEditedAt = now;
        s.LastEditedBy = user;
        await _db.SaveChangesAsync(ct);
        return new(true, $"{changes.Count} change(s) saved.");
    }

    /// <summary>Puts one box back to the value calculated from payroll.</summary>
    public async Task<EaActionResult> RevertFieldAsync(
        long companyId,
        long id,
        string key,
        string user,
        bool canEditSensitive,
        CancellationToken ct = default
    )
    {
        var s = await GetAsync(companyId, id, ct);
        if (s is null)
            return new(false, "EA form not found.");
        if (s.Status != EaStatementStatus.Draft)
            return new(false, "Only a draft can be edited. Reopen the form first.");
        if (!EaFieldCatalog.ByKey.TryGetValue(key, out var def))
            return new(false, "Unknown field.");
        if (def.Sensitive && !canEditSensitive)
            return new(false, "You do not have permission to change identity or statutory numbers.");
        var auto = ReadSnapshot(s);
        if (!auto.TryGetValue(key, out var autoValue))
            return new(false, "There is no system value for this box.");

        var currentValue = def.Get(s, _protector);
        def.Set(s, _protector, autoValue);
        var edited = EditedSet(s);
        edited.Remove(key);
        s.EditedFields = edited.Count == 0 ? null : string.Join(",", edited.OrderBy(k => k, StringComparer.Ordinal));
        var now = DateTime.Now;
        s.LastEditedAt = now;
        s.LastEditedBy = user;
        _db.Set<EaStatementAudit>().Add(NewAudit(s, "Reverted", def, currentValue, autoValue, "Reset to system value", user, now));
        await _db.SaveChangesAsync(ct);
        return new(true, $"{def.Label} was reset to the system value.");
    }

    // ------------------------------------------------------------------
    // Confirm / reopen / issue / revise
    // ------------------------------------------------------------------

    public async Task<EaActionResult> ConfirmAsync(
        long companyId,
        long id,
        string user,
        bool acknowledgeWarnings,
        CancellationToken ct = default
    )
    {
        var s = await GetAsync(companyId, id, ct);
        if (s is null)
            return new(false, "EA form not found.");
        if (s.Status != EaStatementStatus.Draft)
            return new(false, "Only a draft can be confirmed.");

        var issues = Validate(s);
        var errors = issues.Where(i => i.Severity == EaIssue.Error).Select(i => i.Message).ToList();
        if (errors.Count > 0)
            return new(false, "Fix the errors before confirming.", errors);
        var warnings = issues.Where(i => i.Severity == EaIssue.Warning).Select(i => i.Message).ToList();
        if (warnings.Count > 0 && !acknowledgeWarnings)
            return new(false, "Review the warnings and tick the box to confirm that you have checked them.", warnings);

        var now = DateTime.Now;
        s.Status = EaStatementStatus.Confirmed;
        s.VerifiedAt = now;
        s.VerifiedBy = user;
        s.SourceChanged = false;
        _db.Set<EaStatementAudit>().Add(
            NewAudit(s, "Confirmed", null, null, null, warnings.Count > 0 ? $"Confirmed with {warnings.Count} warning(s) acknowledged" : null, user, now)
        );
        await _db.SaveChangesAsync(ct);
        return new(true, $"{s.EmployeeName}: EA form confirmed.");
    }

    /// <summary>Confirms every draft that has no errors and no warnings. Returns how many were confirmed.</summary>
    public async Task<(int Confirmed, int NeedReview)> ConfirmCleanAsync(long companyId, int year, string user, CancellationToken ct = default)
    {
        var drafts = await _db.Set<EaStatement>()
            .Where(s => s.CompanyId == companyId && s.TaxYear == year && s.Status == EaStatementStatus.Draft)
            .ToListAsync(ct);
        var now = DateTime.Now;
        int confirmed = 0, review = 0;
        foreach (var s in drafts)
        {
            if (Validate(s).Any(i => i.Severity is EaIssue.Error or EaIssue.Warning))
            {
                review++;
                continue;
            }

            s.Status = EaStatementStatus.Confirmed;
            s.VerifiedAt = now;
            s.VerifiedBy = user;
            _db.Set<EaStatementAudit>().Add(NewAudit(s, "Confirmed", null, null, null, "Bulk confirm: no errors or warnings", user, now));
            confirmed++;
        }

        await _db.SaveChangesAsync(ct);
        return (confirmed, review);
    }

    public async Task<EaActionResult> ReopenAsync(long companyId, long id, string? reason, string user, CancellationToken ct = default)
    {
        var s = await GetAsync(companyId, id, ct);
        if (s is null)
            return new(false, "EA form not found.");
        if (s.Status != EaStatementStatus.Confirmed)
            return new(false, "Only a confirmed form can be reopened. An issued form needs a new version instead.");
        if (string.IsNullOrWhiteSpace(reason))
            return new(false, "Enter a reason for reopening.");

        s.Status = EaStatementStatus.Draft;
        s.VerifiedAt = null;
        s.VerifiedBy = null;
        _db.Set<EaStatementAudit>().Add(NewAudit(s, "Reopened", null, null, null, reason.Trim(), user, DateTime.Now));
        await _db.SaveChangesAsync(ct);
        return new(true, "The form is a draft again.");
    }

    public async Task<EaActionResult> IssueAsync(long companyId, long id, string user, CancellationToken ct = default)
    {
        var s = await GetAsync(companyId, id, ct);
        if (s is null)
            return new(false, "EA form not found.");
        if (s.Status != EaStatementStatus.Confirmed)
            return new(false, "Only a confirmed form can be issued.");
        if (s.SourceChanged)
            return new(false, "Payroll changed after this form was confirmed. Reopen and regenerate it first.");

        var now = DateTime.Now;
        s.Status = EaStatementStatus.Issued;
        s.IssuedAt = now;
        s.IssuedBy = user;
        _db.Set<EaStatementAudit>().Add(NewAudit(s, "Issued", null, null, null, null, user, now));
        await _db.SaveChangesAsync(ct);
        return new(true, $"{s.EmployeeName}: EA form issued.");
    }

    public async Task<(int Issued, int Skipped)> IssueAllConfirmedAsync(long companyId, int year, string user, CancellationToken ct = default)
    {
        var rows = await _db.Set<EaStatement>()
            .Where(s => s.CompanyId == companyId && s.TaxYear == year && s.Status == EaStatementStatus.Confirmed)
            .ToListAsync(ct);
        var now = DateTime.Now;
        int issued = 0, skipped = 0;
        foreach (var s in rows)
        {
            if (s.SourceChanged)
            {
                skipped++;
                continue;
            }

            s.Status = EaStatementStatus.Issued;
            s.IssuedAt = now;
            s.IssuedBy = user;
            _db.Set<EaStatementAudit>().Add(NewAudit(s, "Issued", null, null, null, "Bulk issue", user, now));
            issued++;
        }

        await _db.SaveChangesAsync(ct);
        return (issued, skipped);
    }

    /// <summary>Starts a corrected version of an issued form. The old version stays on record as superseded.</summary>
    public async Task<(EaActionResult Result, long? NewId)> ReviseAsync(long companyId, long id, string? reason, string user, CancellationToken ct = default)
    {
        var old = await GetAsync(companyId, id, ct);
        if (old is null)
            return (new EaActionResult(false, "EA form not found."), null);
        if (old.Status != EaStatementStatus.Issued)
            return (new EaActionResult(false, "Only an issued form needs a new version."), null);
        if (string.IsNullOrWhiteSpace(reason))
            return (new EaActionResult(false, "Enter the reason for the correction."), null);

        var copy = (EaStatement)_db.Entry(old).CurrentValues.ToObject();
        copy.Id = 0;
        copy.Version = old.Version + 1;
        copy.Status = EaStatementStatus.Draft;
        copy.VerifiedAt = null;
        copy.VerifiedBy = null;
        copy.IssuedAt = null;
        copy.IssuedBy = null;
        copy.SourceChanged = false;
        copy.GeneratedAt = DateTime.Now;
        copy.GeneratedBy = user;
        old.Status = EaStatementStatus.Superseded;

        var now = DateTime.Now;
        _db.Set<EaStatement>().Add(copy);
        _db.Set<EaStatementAudit>().Add(NewAudit(old, "Revised", null, null, null, reason.Trim(), user, now));
        _db.Set<EaStatementAudit>().Add(NewAudit(copy, "Generated", null, null, null, $"Version {copy.Version}: {reason.Trim()}", user, now));
        await _db.SaveChangesAsync(ct);
        return (new EaActionResult(true, $"Version {copy.Version} created as a draft."), copy.Id);
    }

    // ------------------------------------------------------------------
    // Helpers used by the pages
    // ------------------------------------------------------------------

    public string GetValue(EaStatement s, string key) =>
        EaFieldCatalog.ByKey.TryGetValue(key, out var def) ? def.Get(s, _protector) : "";

    public Dictionary<string, string> Values(EaStatement s) => EaFieldCatalog.All.ToDictionary(f => f.Key, f => f.Get(s, _protector));

    public Dictionary<string, string> ReadSnapshot(EaStatement s)
    {
        if (string.IsNullOrWhiteSpace(s.AutoSnapshotJson))
            return new Dictionary<string, string>();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(s.AutoSnapshotJson) ?? new();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    public static HashSet<string> EditedSet(EaStatement s) =>
        new(
            (s.EditedFields ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.Ordinal
        );

    public static string Mask(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        return value.Length <= 4 ? new string('*', value.Length) : new string('*', value.Length - 4) + value[^4..];
    }

    public byte[] RenderPdf(EaStatement s) => EaStatementPdf.Render(s, _protector);

    private Dictionary<string, string> Snapshot(EaStatement s) => EaFieldCatalog.All.ToDictionary(f => f.Key, f => f.Get(s, _protector));

    private string Plain(byte[]? cipher)
    {
        if (cipher is not { Length: > 0 })
            return "";
        var plain = _protector.DecryptForAuthorizedView(cipher);
        return plain.StartsWith("Protected value unavailable", StringComparison.Ordinal) ? "" : plain.Trim();
    }

    private static string Hash(Dictionary<string, string> snapshot)
    {
        var sb = new StringBuilder();
        foreach (var key in snapshot.Keys.OrderBy(k => k, StringComparer.Ordinal))
            sb.Append(key).Append('=').Append(snapshot[key]).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static EaStatementAudit NewAudit(
        EaStatement s,
        string action,
        EaFieldDef? def,
        string? oldValue,
        string? newValue,
        string? reason,
        string user,
        DateTime now
    ) =>
        new()
        {
            Statement = s,
            Action = action,
            FieldKey = def?.Key,
            FieldLabel = def?.Label,
            // Identity numbers are never copied into the audit trail.
            OldValue = def?.Sensitive == true ? "(changed)" : Trim(oldValue, 1000),
            NewValue = def?.Sensitive == true ? "(changed)" : Trim(newValue, 1000),
            Reason = Trim(reason, 500),
            ChangedBy = user,
            ChangedAt = now,
        };

    private static string? Trim(string? v, int max) => v is null ? null : v.Length <= max ? v : v[..max];

    private static string? Clean(string? v, int max)
    {
        var t = v?.Trim();
        return string.IsNullOrEmpty(t) ? null : t.Length <= max ? t : t[..max];
    }

    private static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    private static int SerialSequence(string serial)
    {
        var tail = serial.Split('/').LastOrDefault() ?? "";
        return int.TryParse(tail, out var n) ? n : 0;
    }
}
