using HrmsLogin.Services.Localization;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record EmployeeImportPreviewRow(EmployeeImportRow Uploaded, EmployeeCreationInput? Input, List<string> Errors, string? Warning);
public sealed record EmployeeImportPreview(EmployeeImportBatch Batch, IReadOnlyList<EmployeeImportPreviewRow> Rows, EmployeeImportPayload? Mapping = null)
{
    public bool CanConfirm => Batch.Status == "Preview" && Batch.ExpiresAt > DateTimeOffset.UtcNow && Rows.Count > 0 && Rows.All(x => x.Errors.Count == 0);
}
public sealed record EmployeeImportResult(long EmployeeId, string EmployeeNo, string FullName, long? UserId, string? Warning, string? SetupStatus = null);

/// <summary>Only an authorized uploader in the same active company can read or confirm a preview.</summary>
public sealed class EmployeeImportService(HrmsDbContext db, AddEmployeeAccessService access, EmployeeCreationService creation,
    EmployeeLifecycleService lifecycle, UserGroupGrantService groups, IDataProtectionProvider protection,
    IHttpContextAccessor http, IHrmsAuditWriter audit, PasswordLinkService passwordLinks, IWebHostEnvironment? environment = null)
{
    private (long Company, long Actor) Scope => (http.HttpContext?.User.GetCompanyId() ?? 0,
        long.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0);

    public async Task DemandAccessAsync(CancellationToken ct)
    {
        var (company, actor) = Scope;
        if (company <= 0 || actor <= 0 || http.HttpContext?.User.Identity?.IsAuthenticated != true
            || !await db.Users.AnyAsync(x => x.Id == actor && x.IsActive && x.DeletedAt == null && x.LockedAt == null, ct)
            || !(await access.ResolveAsync(http.HttpContext.User, ct)).Allowed || lifecycle.CompanyId != company)
            throw new UnauthorizedAccessException("Employee import requires Create permission on Employee List in the active company.");
    }
    private IDataProtector Protector(Guid id) => protection.CreateProtector("HRMS.EmployeeImport.v1", Scope.Company.ToString(CultureInfo.InvariantCulture), Scope.Actor.ToString(CultureInfo.InvariantCulture), id.ToString("N"));

    public async Task<byte[]> TemplateAsync(CancellationToken ct)
    {
        await DemandAccessAsync(ct);
        var choices = await LoadChoicesAsync(ct);
        var rows = new List<string[]> { new[] { "Field", "Code", "Description" } };
        rows.AddRange(choices.Branches.Select(x => new[] { "Branch code", x.SiteCode, x.SiteName }));
        rows.AddRange(choices.Positions.Select(x => new[] { "Position code", x.PositionCode, x.PositionTitle + " · " + x.Department.DepartmentName + " · " + x.JobGrade.GradeName }));
        rows.AddRange(choices.Superiors.Select(x => new[] { "Supervisor employee no", x.EmployeeNo!, x.FullName! }));
        rows.AddRange(choices.References.Select(x => new[] { x.ReferenceType.TypeCode, x.ValueCode, x.ValueName }));
        rows.AddRange(choices.Groups.Select(x => new[] { "Login group code", x.Code, x.Name }));
        return EmployeeImportWorkbook.Write(rows);
    }

    public async Task<byte[]> CandidateTemplateAsync(CancellationToken ct)
    {
        await DemandAccessAsync(ct);
        var choices = await LoadChoicesAsync(ct);
        var company = await db.Companies.Where(x => x.Id == Scope.Company && x.DeletedAt == null).Select(x => new {x.CompanyName,x.LogoUrl}).SingleAsync(ct);
        var logo = await CandidateFormLogo.LoadAsync(db,protection,Scope.Company,company.LogoUrl,environment?.WebRootPath,ct);
        return EmployeeCandidateForm.Template(company.CompanyName, EmployeeCandidateForm.ReferenceTypes.ToDictionary(x => x.Key,
            x => choices.References.Where(r => r.ReferenceType.TypeCode == x.Value).Select(r => r.ValueName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()),logo);
    }
    public async Task<Dictionary<int, List<(string Code, string Name)>>> HrChoicesAsync(CancellationToken ct)
    {
        await DemandAccessAsync(ct); var c = await LoadChoicesAsync(ct);
        return new() {
            [2]=c.Branches.Select(x=>(x.SiteCode,x.SiteName)).ToList(),
            [3]=c.Positions.Select(x=>(x.PositionCode,x.PositionTitle)).ToList(),
            [4]=c.Superiors.Select(x=>(x.EmployeeNo!,x.FullName!)).ToList(),
            [6]=c.References.Where(x=>x.ReferenceType.TypeCode=="EMPLOYMENT_TYPE").Select(x=>(x.ValueCode,x.ValueName)).Distinct().ToList(),
            [7]=c.References.Where(x=>x.ReferenceType.TypeCode=="EMPLOYMENT_STATUS").Select(x=>(x.ValueCode,x.ValueName)).Distinct().ToList(),
            [32]=c.Groups.Select(x=>(x.Code,x.Name)).ToList()
        };
    }

    public async Task<Guid> UploadAsync(string fileName, Stream stream, CancellationToken ct, bool allowMapping = false, string? sheetName = null, int headerRow = 1)
    {
        await DemandAccessAsync(ct);
        await ExpireAsync(db, ct);
        if (!string.Equals(Path.GetExtension(fileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new EmployeeRuleException(Loc.T("Upload an .xlsx workbook using the downloaded template."));
        IReadOnlyList<EmployeeImportRow>? rows = null;
        EmployeeImportPayload? mapping = null;
        try
        {
            if (allowMapping)
            {
                var source = EmployeeImportWorkbook.ReadSource(stream, sheetName, headerRow);
                if (source.SheetName == EmployeeCandidateForm.SheetName)
                {
                    var choices = await LoadChoicesAsync(ct);
                    foreach(var (field,type) in EmployeeCandidateForm.ReferenceTypes)
                    {
                        var value = source.Rows[0].Cells[field]; if(value.Length==0) continue;
                        var matches = choices.References.Where(x=>x.ReferenceType.TypeCode==type && (string.Equals(x.ValueName,value,StringComparison.OrdinalIgnoreCase)||string.Equals(x.ValueCode,value,StringComparison.OrdinalIgnoreCase))).Select(x=>x.ValueCode).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        if(matches.Length!=1) throw new EmployeeRuleException(Loc.T("Choose an available {0} in a fresh candidate form.", EmployeeImportWorkbook.Headers[field]));
                        source.Rows[0].Cells[field]=matches[0];
                    }
                    mapping = new(source, Enumerable.Range(0,EmployeeImportWorkbook.Headers.Length).Select(i=>(int?)i).ToArray(), CandidateForm:true);
                }
                else if (source.Headers.SequenceEqual(EmployeeImportWorkbook.Headers))
                    rows = EmployeeImportColumnMapping.Apply(source, Enumerable.Range(0, source.Headers.Length).Select(i => (int?)i).ToArray());
                else mapping = new(source);
            }
            else rows = EmployeeImportWorkbook.Read(stream);
        }
        catch (EmployeeRuleException) { await RecordFailureAsync(Guid.Empty, "InvalidWorkbook", ct); throw; }
        var validation = rows == null ? [] : await ValidateAsync(rows, ct);
        var count = rows?.Count ?? mapping!.Source.Rows.Count;
        var batch = new EmployeeImportBatch { Id = Guid.NewGuid(), CompanyId = Scope.Company, RequestedBy = Scope.Actor,
            CreatedAt = DateTimeOffset.UtcNow, ExpiresAt = DateTimeOffset.UtcNow.AddHours(1), RowCount = count };
        batch.ProtectedPayload = Protector(batch.Id).Protect(rows == null ? JsonSerializer.SerializeToUtf8Bytes(mapping) : JsonSerializer.SerializeToUtf8Bytes(rows));
        return await lifecycle.TransactionAsync(async () =>
        {
            if (await Owned().CountAsync(x => x.Status == "Preview", ct) >= 5)
                throw new EmployeeRuleException(Loc.T("You have five pending previews. Cancel one before uploading another."));
            db.Add(batch);
            audit.Record("EmployeeImport", AuditAction.Create, 0, "Employee Excel preview uploaded; no employees created.",
                new { batchId = batch.Id, companyId = batch.CompanyId, rows = count, mappingRequired = mapping != null, invalidRows = validation.Count(x => x.Errors.Count > 0) });
            return batch.Id;
        }, ct);
    }

    private IQueryable<EmployeeImportBatch> Owned() => db.Set<EmployeeImportBatch>().Where(x => x.CompanyId == Scope.Company && x.RequestedBy == Scope.Actor);
    public async Task<List<EmployeeImportBatch>> HistoryAsync(CancellationToken ct)
    {
        await DemandAccessAsync(ct); await ExpireAsync(db, ct);
        return await Owned().AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(20)
            .Select(x => new EmployeeImportBatch { Id = x.Id, CompanyId = x.CompanyId, RequestedBy = x.RequestedBy, CreatedAt = x.CreatedAt,
                ExpiresAt = x.ExpiresAt, CompletedAt = x.CompletedAt, RowCount = x.RowCount, Status = x.Status }).ToListAsync(ct);
    }
    public async Task<EmployeeImportPreview> PreviewAsync(Guid id, CancellationToken ct)
    {
        await DemandAccessAsync(ct); await ExpireAsync(db, ct);
        var batch = await Owned().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new EmployeeRuleException(Loc.T("This import is unavailable in your current workspace."));
        if (batch.Status != "Preview") return new(batch, []);
        var content = ReadContent(batch);
        var rows = content.Mapping is { Mapping: null } or { CandidateForm: true, HrValues: null } ? null : ReadPayload(batch);
        return new(batch, rows == null ? [] : await ValidateAsync(rows, ct), content.Mapping);
    }
    private IReadOnlyList<EmployeeImportRow> ReadPayload(EmployeeImportBatch batch)
    {
        var content = ReadContent(batch);
        if (content.Mapping is { } payload)
        {
            var rows = EmployeeImportColumnMapping.Apply(payload.Source, payload.Mapping ?? throw new EmployeeRuleException(Loc.T("Match the columns and review the validation preview before confirming.")));
            if(payload.CandidateForm)
            {
                if(payload.HrValues == null || payload.HrValues.Length != EmployeeImportWorkbook.Headers.Length) throw new EmployeeRuleException(Loc.T("Complete HR details and review the validation preview before confirming."));
                foreach(var row in rows) foreach(var field in EmployeeCandidateForm.HrFields) row.Cells[field]=payload.HrValues[field];
            }
            return rows;
        }
        return content.Rows!;
    }
    private (IReadOnlyList<EmployeeImportRow>? Rows, EmployeeImportPayload? Mapping) ReadContent(EmployeeImportBatch batch)
    {
        if (batch.Status != "Preview" || batch.ExpiresAt <= DateTimeOffset.UtcNow || batch.ProtectedPayload == null)
            throw new EmployeeRuleException(Loc.T("This preview has expired. Upload the workbook again."));
        try
        {
            var plain = Protector(batch.Id).Unprotect(batch.ProtectedPayload);
            try
            {
                using var doc = JsonDocument.Parse(plain);
                return doc.RootElement.ValueKind == JsonValueKind.Array
                    ? (JsonSerializer.Deserialize<List<EmployeeImportRow>>(plain) ?? throw new CryptographicException(), null)
                    : (null, JsonSerializer.Deserialize<EmployeeImportPayload>(plain) ?? throw new CryptographicException());
            }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (CryptographicException) { throw new EmployeeRuleException(Loc.T("The preview cannot be decrypted. Cancel it and upload a fresh workbook.")); }
    }

    public async Task ApplyMappingAsync(Guid id, string? version, int?[] mapping, CancellationToken ct)
    {
        await DemandAccessAsync(ct);
        await lifecycle.TransactionAsync(async () =>
        {
            var batch = await Owned().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new EmployeeRuleException(Loc.T("This import is unavailable in your current workspace."));
            RequireVersion(batch, version);
            var payload = ReadContent(batch).Mapping ?? throw new EmployeeRuleException(Loc.T("This template already uses the standard HRMS columns."));
            if(payload.CandidateForm) throw new EmployeeRuleException(Loc.T("Candidate forms use fixed fields. Complete HR details instead."));
            EmployeeImportColumnMapping.Apply(payload.Source, mapping); // structural/type checks before saving
            batch.ProtectedPayload = Protector(id).Protect(JsonSerializer.SerializeToUtf8Bytes(payload with { Mapping = mapping }));
            audit.Record("EmployeeImport", AuditAction.Update, 0, "Employee import column mapping reviewed; no employees created.",
                new { batchId = id, companyId = batch.CompanyId, mappedFields = mapping.Count(x => x.HasValue) });
            return true;
        }, ct);
    }

    public async Task ApplyHrDetailsAsync(Guid id, string? version, string[] values, CancellationToken ct)
    {
        await DemandAccessAsync(ct);
        if(values.Length!=EmployeeImportWorkbook.Headers.Length || values.Any(x=>x?.Length>1000)
            || Enumerable.Range(0,EmployeeImportWorkbook.Headers.Length).Any(i=>!EmployeeCandidateForm.HrFields.Contains(i) && !string.IsNullOrWhiteSpace(values[i])))
            throw new EmployeeRuleException(Loc.T("Only HR employment and account fields can be changed here."));
        await lifecycle.TransactionAsync(async () => {
            var batch=await Owned().SingleOrDefaultAsync(x=>x.Id==id,ct) ?? throw new EmployeeRuleException(Loc.T("This import is unavailable in your current workspace."));
            RequireVersion(batch,version);
            var payload=ReadContent(batch).Mapping;
            if(payload is not {CandidateForm:true}) throw new EmployeeRuleException(Loc.T("This upload is not a candidate form."));
            batch.ProtectedPayload=Protector(id).Protect(JsonSerializer.SerializeToUtf8Bytes(payload with {HrValues=values.Select(x=>x?.Trim() ?? "").ToArray()}));
            audit.Record("EmployeeImport",AuditAction.Update,0,"Candidate form HR details supplied for validation; no employee created.",new {batchId=id,companyId=batch.CompanyId});
            return true;
        },ct);
    }

    public async Task<IReadOnlyList<EmployeeImportResult>> ConfirmAsync(Guid id, string? rowVersion, bool confirmed, CancellationToken ct)
    {
        await DemandAccessAsync(ct);
        if (!confirmed) throw new EmployeeRuleException(Loc.T("Confirm that you reviewed every row before importing."));
        var committed = false;
        try
        {
            var outcome = await lifecycle.TransactionAsync(async () =>
            {
                await DemandAccessAsync(ct); // live permissions and account status rechecked inside the transaction
                var batch = await Owned().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new EmployeeRuleException(Loc.T("This import is unavailable in your current workspace."));
                if (batch.Status == "Completed") return (Results: Results(batch), New: false);
                RequireVersion(batch, rowVersion);
                var rows = await ValidateAsync(ReadPayload(batch), ct);
                if (rows.Any(x => x.Errors.Count > 0)) throw new EmployeeRuleException(Loc.T("The data or permissions changed. Review the preview, correct the workbook and upload it again. Nothing was imported."));
                var results = new List<EmployeeImportResult>();
                foreach (var row in rows)
                {
                    // The shared lifecycle transaction supports nested savepoints. Any row failure rolls back the entire batch.
                    var employee = await creation.CreateAsync(row.Input!, ct, new(Source: "EMPLOYEE_EXCEL_IMPORT"));
                    results.Add(new(employee.EmployeeId, employee.EmployeeNo, employee.FullName, employee.UserId,
                        string.Join(" ", new[] { employee.Warning, employee.LoginWarning }.Where(x => !string.IsNullOrWhiteSpace(x))),
                        employee.UserId.HasValue ? Loc.T("Setup email pending; use the employee Login account card to resend if needed.") : null));
                }
                batch.Status = "Completed"; batch.CompletedAt = DateTimeOffset.UtcNow; batch.ProtectedPayload = null;
                batch.ResultsJson = JsonSerializer.Serialize(results);
                audit.Record("EmployeeImport", AuditAction.Update, 0, "Reviewed employee Excel import confirmed and completed.",
                    new { batchId = id, companyId = batch.CompanyId, count = results.Count, employeeIds = results.Select(x => x.EmployeeId) });
                return (Results: (IReadOnlyList<EmployeeImportResult>)results, New: true);
            }, ct);
            committed = true;
            if (!outcome.New) return outcome.Results;
            // Emails are sent only after commit, never during preview or a transaction retry.
            var final = new List<EmployeeImportResult>();
            foreach (var row in outcome.Results)
            {
                var setup = row.SetupStatus;
                if (row.UserId is { } userId)
                {
                    try { setup = await passwordLinks.SendSetupLinkAsync(userId, ct) == SetupLinkResult.Sent ? Loc.T("Setup email sent.") : Loc.T("Setup email failed. Resend from the employee's Login account card."); }
                    catch (Exception ex) when (ex is not OperationCanceledException) { setup = Loc.T("Setup email could not be confirmed. Check the employee's Login account card before resending."); }
                }
                final.Add(row with { SetupStatus = setup });
            }
            try { await Owned().Where(x => x.Id == id && x.Status == "Completed").ExecuteUpdateAsync(s => s.SetProperty(x => x.ResultsJson, JsonSerializer.Serialize(final)), ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { /* The committed batch retains its truthful "pending" result if receipt persistence fails. Never retry creation. */ }
            return final;
        }
        catch (Exception ex) when (!committed && (ex is EmployeeRuleException or DbUpdateException or Microsoft.Data.SqlClient.SqlException))
        {
            db.ChangeTracker.Clear();
            await RecordFailureAsync(id, ex is EmployeeRuleException ? "Validation" : "Conflict", ct);
            throw new EmployeeRuleException(ex is Microsoft.Data.SqlClient.SqlException ? Loc.T("The database could not complete the import. Nothing was imported. Refresh the preview before retrying.") : ex is EmployeeRuleException ? ex.Message : Loc.T("The import conflicted with changed data. Nothing was imported. Refresh the preview before retrying."));
        }
    }
    public async Task CancelAsync(Guid id, string? rowVersion, CancellationToken ct)
    {
        await DemandAccessAsync(ct);
        await lifecycle.TransactionAsync(async () =>
        {
            var batch = await Owned().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new EmployeeRuleException(Loc.T("This import is unavailable in your current workspace."));
            RequireVersion(batch, rowVersion);
            if (batch.Status != "Preview") throw new EmployeeRuleException(Loc.T("This import is no longer pending."));
            batch.Status = "Cancelled"; batch.ProtectedPayload = null;
            audit.Record("EmployeeImport", AuditAction.Update, 0, "Employee import preview cancelled.", new { batchId = id, companyId = batch.CompanyId });
            return true;
        }, ct);
    }
    private static void RequireVersion(EmployeeImportBatch batch, string? version)
    {
        if (Convert.ToBase64String(batch.RowVersion) != version) throw new EmployeeRuleException(Loc.T("This preview changed. Refresh it before continuing."));
    }
    public static IReadOnlyList<EmployeeImportResult> Results(EmployeeImportBatch batch) =>
        batch.ResultsJson == null ? [] : JsonSerializer.Deserialize<List<EmployeeImportResult>>(batch.ResultsJson) ?? [];

    private async Task RecordFailureAsync(Guid id, string code, CancellationToken ct)
    {
        audit.Record("EmployeeImport", AuditAction.Update, 0, "Employee import operation rejected; no employees created by this attempt.", new { batchId = id, companyId = Scope.Company, failure = code });
        await db.SaveChangesAsync(ct);
    }
    internal static Task<int> ExpireAsync(HrmsDbContext context, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return context.Set<EmployeeImportBatch>().Where(x => x.Status == "Preview" && x.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ProtectedPayload, (byte[]?)null).SetProperty(x => x.Status, "Expired"), ct);
    }

    private sealed record Choices(List<BranchSite> Branches, List<Position> Positions, List<Employee> Superiors, List<ReferenceValue> References, IReadOnlyList<GrantableUserGroup> Groups);
    private async Task<Choices> LoadChoicesAsync(CancellationToken ct)
    {
        var company = Scope.Company;
        string[] types = ["EMPLOYMENT_TYPE", "EMPLOYMENT_STATUS", "GENDER", "NATIONALITY", "RACE", "RELIGION", "MARITAL_STATUS", "TAX_RESIDENCY", "BANK"];
        return new(await db.BranchSites.AsNoTracking().Where(x => x.CompanyId == company && x.IsActive && x.DeletedAt == null).OrderBy(x => x.SiteName).ToListAsync(ct),
            await db.Positions.AsNoTracking().Include(x => x.Department).Include(x => x.JobGrade).Where(x => x.CompanyId == company && x.IsActive && x.DeletedAt == null && x.Department.IsActive && x.Department.DeletedAt == null && x.JobGrade.IsActive && x.JobGrade.DeletedAt == null).OrderBy(x => x.PositionTitle).ToListAsync(ct),
            await db.Employees.AsNoTracking().Where(x => x.CompanyId == company && x.IsActive && x.DeletedAt == null).OrderBy(x => x.EmployeeNo).ToListAsync(ct),
            await db.ReferenceValues.AsNoTracking().Include(x => x.ReferenceType).Where(x => types.Contains(x.ReferenceType.TypeCode) && (x.CompanyId == null || x.CompanyId == company) && x.IsActive && x.DeletedAt == null && (x.ReferenceType.TypeCode != "EMPLOYMENT_STATUS" || x.ValueCode == "PROBATION" || x.ValueCode == "CONFIRMED")).OrderByDescending(x => x.CompanyId).ThenBy(x => x.Id).ToListAsync(ct),
            await groups.GetGrantableAsync(ct));
    }
    internal async Task<IReadOnlyList<EmployeeImportPreviewRow>> ValidateAsync(IReadOnlyList<EmployeeImportRow> rows, CancellationToken ct)
    {
        var choices = await LoadChoicesAsync(ct);
        var today = await lifecycle.TodayAsync(ct);
        foreach (var row in rows)
        {
            row.Cells[0] = EmployeeFieldValidation.NormalizeUpper(row.Cells[0]) ?? string.Empty;
            row.Cells[1] = EmployeeFieldValidation.NormalizeUpper(row.Cells[1]) ?? string.Empty;
            row.Cells[11] = EmployeeFieldValidation.NormalizeNric(row.Cells[11]) ?? string.Empty;
            row.Cells[12] = EmployeeFieldValidation.NormalizePassport(row.Cells[12]) ?? string.Empty;
            row.Cells[14] = EmployeeFieldValidation.NormalizePhone(row.Cells[14]) ?? string.Empty;
            row.Cells[15] = EmployeeFieldValidation.NormalizeEmail(row.Cells[15]) ?? string.Empty;
            row.Cells[16] = EmployeeFieldValidation.NormalizeUpper(row.Cells[16]) ?? string.Empty;
            row.Cells[17] = EmployeeFieldValidation.NormalizeUpper(row.Cells[17]) ?? string.Empty;
            row.Cells[18] = EmployeeFieldValidation.NormalizePhone(row.Cells[18]) ?? string.Empty;
            row.Cells[24] = EmployeeFieldValidation.NormalizeEpf(row.Cells[24]) ?? string.Empty;
            row.Cells[25] = EmployeeFieldValidation.NormalizeSocso(row.Cells[25], today) ?? string.Empty;
            row.Cells[26] = EmployeeFieldValidation.NormalizeIncomeTaxTin(row.Cells[26]) ?? string.Empty;
            row.Cells[29] = EmployeeFieldValidation.NormalizeUpper(row.Cells[29]) ?? string.Empty;
            row.Cells[30] = EmployeeFieldValidation.NormalizeUpper(row.Cells[30]) ?? string.Empty;
            row.Cells[31] = EmployeeFieldValidation.NormalizeEmail(row.Cells[31]) ?? string.Empty;

            if (string.IsNullOrWhiteSpace(row.Cells[13])
                && MalaysianNricParser.TryParseDateOfBirth(row.Cells[11], today, out var parsedDob))
            {
                row.Cells[13] = parsedDob.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
        var identityCounts = rows
            .SelectMany(x => new[] { CanonicalIdentity(x.Cells[11]), CanonicalIdentity(x.Cells[12]) }.Where(k => k.Length > 0).Distinct())
            .GroupBy(k => k)
            .ToDictionary(g => g.Key, g => g.Count());
        var emailCounts = rows.Where(x => x.Cells[31].Length > 0).GroupBy(x => x.Cells[31], StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.Count(), StringComparer.OrdinalIgnoreCase);
        var results = new List<EmployeeImportPreviewRow>();
        foreach (var row in rows)
        {
            var errors = new List<string>(); EmployeeCreationInput? input = null; string? warning = null;
            var rowIc = CanonicalIdentity(row.Cells[11]);
            var rowPassport = CanonicalIdentity(row.Cells[12]);
            if ((rowIc.Length > 0 && identityCounts[rowIc] > 1)
                || (rowPassport.Length > 0 && identityCounts[rowPassport] > 1))
                errors.Add(Loc.T("Identity is repeated in this workbook."));
            if (row.Cells[31].Length > 0 && emailCounts[row.Cells[31]] > 1) errors.Add(Loc.T("Login email is repeated in this workbook."));
            try
            {
                input = Map(row, choices);
                await creation.ValidateForImportAsync(input, ct);
                warning = await lifecycle.HeadcountWarningAsync(input.Employment.PositionId, null, ct);
                var position = choices.Positions.Single(x => x.Id == input.Employment.PositionId);
                if (position.MaximumHeadcount.HasValue)
                {
                    var occupied = await db.Employees.CountAsync(x => x.CompanyId == Scope.Company && x.PositionId == position.Id && x.IsActive && x.DeletedAt == null, ct);
                    var incoming = rows.Count(x => string.Equals(x.Cells[3], position.PositionCode, StringComparison.OrdinalIgnoreCase));
                    if (occupied + incoming > position.MaximumHeadcount) warning = Loc.T("This batch brings position headcount to {0}, above the limit of {1}.", occupied + incoming, position.MaximumHeadcount);
                }
            }
            catch (EmployeeRuleException ex) { errors.Add(ex.Message); }
            results.Add(new(row, input, errors, warning));
        }
        return results;
    }
    private static string CanonicalIdentity(string value) => string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant();
    private static EmployeeCreationInput Map(EmployeeImportRow row, Choices choices)
    {
        var c = row.Cells;
        string? Text(int i) => string.IsNullOrWhiteSpace(c[i]) ? null : c[i].Trim();
        DateOnly? Date(int i) => Text(i) == null ? null : DateOnly.TryParseExact(c[i], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : throw new EmployeeRuleException(Loc.T("{0} must use YYYY-MM-DD.", EmployeeImportWorkbook.Headers[i]));
        long? Ref(int i, string type, bool required = false)
        {
            if (Text(i) == null && !required) return null;
            return choices.References.FirstOrDefault(x => x.ReferenceType.TypeCode == type && string.Equals(x.ValueCode, c[i], StringComparison.OrdinalIgnoreCase))?.Id
                ?? throw new EmployeeRuleException(Loc.T("Choose a valid {0} from the Reference sheet.", EmployeeImportWorkbook.Headers[i]));
        }
        var branch = choices.Branches.SingleOrDefault(x => string.Equals(x.SiteCode, c[2], StringComparison.OrdinalIgnoreCase)) ?? throw new EmployeeRuleException(Loc.T("Branch code is unavailable in this company."));
        var position = choices.Positions.SingleOrDefault(x => string.Equals(x.PositionCode, c[3], StringComparison.OrdinalIgnoreCase)) ?? throw new EmployeeRuleException(Loc.T("Position code is unavailable in this company."));
        var supervisor = Text(4) == null ? null : choices.Superiors.SingleOrDefault(x => string.Equals(x.EmployeeNo, c[4], StringComparison.OrdinalIgnoreCase)) ?? throw new EmployeeRuleException(Loc.T("Supervisor must be an existing active employee in this company."));
        if (!decimal.TryParse(c[10], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var salary)) throw new EmployeeRuleException(Loc.T("Enter basic monthly salary as a positive number without currency symbols or separators."));
        NewEmployeeLoginAccount? login = null;
        if (Text(31) != null || Text(32) != null)
        {
            var group = choices.Groups.SingleOrDefault(x => string.Equals(x.Code, c[32], StringComparison.OrdinalIgnoreCase)) ?? throw new EmployeeRuleException(Loc.T("Login group is unavailable or you cannot grant its permissions."));
            login = new() { CreateLogin = true, LoginEmail = Text(31), UserGroupId = group.Id };
        }
        return new() {
            Employment = new() { FullName = Text(0), PreferredName = Text(1), BranchId = branch.Id, PositionId = position.Id, SuperiorId = supervisor?.Id, DateOfJoining = Date(5), EmploymentTypeId = Ref(6, "EMPLOYMENT_TYPE", true), StatusId = Ref(7, "EMPLOYMENT_STATUS", true), ProbationEndDate = Date(8), ConfirmationDate = Date(9), BasicSalary = salary },
            Personal = new() { IdentityNumber = Text(11), PassportNumber = Text(12), DateOfBirth = Date(13), GenderId = Ref(19, "GENDER"), NationalityId = Ref(20, "NATIONALITY"), RaceId = Ref(21, "RACE"), ReligionId = Ref(22, "RELIGION"), MaritalStatusId = Ref(23, "MARITAL_STATUS") },
            Contact = new() { MobileNumber = Text(14), PersonalEmail = Text(15), CurrentAddress = Text(16), PermanentAddress = Text(17), HomePhone = Text(18) },
            Statutory = new() { EpfNumber = Text(24), SocsoNumber = Text(25), IncomeTaxNumber = Text(26), TaxResidencyId = Ref(27, "TAX_RESIDENCY") },
            Bank = new() { BankId = Ref(28, "BANK"), AccountHolder = Text(29), AccountNumber = Text(30) }, LoginAccount = login
        };
    }
}
