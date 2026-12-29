using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace HrmsLogin.Pages.Payroll;

/// <summary>
/// Shared logic for the SOCSO and EIS schedule pages. Each page is a thin subclass that says
/// which scheme it is. Handlers: Upload, SaveBands, Verify, Delete, File.
/// Uses the ScheduleIssue record declared in EpfSchedules.cshtml.cs (same namespace).
/// </summary>
public abstract class ContributionSchedulesPageBase : PageModel
{
    private const long MaxFileBytes = 10 * 1024 * 1024;

    private readonly HrmsDbContext _context;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;
    private readonly IWebHostEnvironment _env;

    protected ContributionSchedulesPageBase(
        HrmsDbContext context,
        IHrmsAuditWriter audit,
        INavigationPermissionService navigation,
        IWebHostEnvironment env
    )
    {
        _context = context;
        _audit = audit;
        _navigation = navigation;
        _env = env;
    }

    // ---- what a concrete page must say about itself ----
    public abstract string Scheme { get; } // ContributionSchemes.Socso / Eis
    public abstract string PageName { get; } // e.g. "/Payroll/SocsoSchedules"
    public abstract string SetupTab { get; } // Payroll Setup tab to go back to, e.g. "socsoTab"

    /// <summary>Same module key the EPF page authorizes against. Change it if you add dedicated module rows.</summary>
    protected virtual string ModuleKey => "payroll-setup";

    // =========================================================
    // VIEW STATE
    // =========================================================

    public bool IsSocso => Scheme == ContributionSchemes.Socso;
    public bool CanEdit { get; private set; }
    public List<ScheduleRow> Schedules { get; private set; } = [];
    public ContributionSchedule? Current { get; private set; }
    public List<ScheduleIssue> Issues { get; private set; } = [];

    public bool CanVerify =>
        CanEdit && Current is { IsVerified: false, Bands.Count: > 0 } && Issues.Count == 0;

    [BindProperty]
    public List<BandInput> Bands { get; set; } = [];

    public sealed class ScheduleRow
    {
        public int Id { get; init; }
        public DateTime EffectiveFrom { get; init; }
        public string Status { get; init; } = "";
        public int BandCount { get; init; }
        public int FileCount { get; init; }
        public DateTime UploadedAt { get; init; }
    }

    public sealed class BandInput
    {
        public decimal? LowerWage { get; set; }
        public decimal? UpperWage { get; set; }
        public decimal? EmployerAmount { get; set; }
        public decimal? EmployeeAmount { get; set; }
        public decimal? TotalAmount { get; set; }
        public decimal? SecondEmployerAmount { get; set; }
        public decimal? SecondEmployeeAmount { get; set; }
        public decimal? SecondTotalAmount { get; set; }

        public static BandInput From(ContributionScheduleBand b) =>
            new()
            {
                LowerWage = b.LowerWage,
                UpperWage = b.UpperWage,
                EmployerAmount = b.EmployerAmount,
                EmployeeAmount = b.EmployeeAmount,
                TotalAmount = b.TotalAmount,
                SecondEmployerAmount = b.SecondEmployerAmount,
                SecondEmployeeAmount = b.SecondEmployeeAmount,
                SecondTotalAmount = b.SecondTotalAmount,
            };
    }

    // =========================================================
    // GET: list or review
    // =========================================================

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        var denied = await AuthorizeAsync(requireEdit: false);
        if (denied != null)
            return denied;

        await LoadAsync(id);
        if (id != null && Current == null)
            return NotFound();
        return Page();
    }

    private async Task LoadAsync(int? id)
    {
        var ct = HttpContext.RequestAborted;
        var scheme = Scheme;

        if (id != null)
        {
            // A schedule of the other scheme is treated as not found on this page.
            Current = await _context
                .ContributionSchedules.AsNoTracking()
                .Include(s => s.Files)
                .Include(s => s.Bands)
                .FirstOrDefaultAsync(s => s.Id == id && s.Scheme == scheme, ct);
            if (Current != null)
            {
                Current.Bands = Current.Bands.OrderBy(b => b.LowerWage).ToList();
                Bands = Current.Bands.Select(BandInput.From).ToList();
                Issues = ContributionScheduleValidator.Validate(scheme, Current.Bands);
            }
        }

        Schedules = await _context
            .ContributionSchedules.AsNoTracking()
            .Where(s => s.Scheme == scheme)
            .OrderByDescending(s => s.EffectiveFrom)
            .ThenByDescending(s => s.Id)
            .Select(s => new ScheduleRow
            {
                Id = s.Id,
                EffectiveFrom = s.EffectiveFrom,
                Status = s.Status,
                BandCount = s.Bands.Count,
                FileCount = s.Files.Count,
                UploadedAt = s.UploadedAt,
            })
            .ToListAsync(ct);
    }

    // =========================================================
    // UPLOAD: new draft, or append another page to an existing draft
    // =========================================================

    public async Task<IActionResult> OnPostUploadAsync(
        DateTime? effectiveFrom,
        int? scheduleId,
        IFormFile? file
    )
    {
        var denied = await AuthorizeAsync(requireEdit: true);
        if (denied != null)
            return denied;
        var ct = HttpContext.RequestAborted;
        var scheme = Scheme;

        IActionResult Fail(string message)
        {
            TempData["Error"] = message;
            return RedirectToPage(new { id = scheduleId });
        }

        ContributionSchedule? schedule = null;
        if (scheduleId != null)
        {
            schedule = await _context
                .ContributionSchedules.Include(s => s.Bands)
                .FirstOrDefaultAsync(s => s.Id == scheduleId && s.Scheme == scheme, ct);
            if (schedule == null)
                return NotFound();
            if (schedule.IsVerified)
                return Fail(Loc.T("A verified schedule cannot be changed."));
        }
        else if (effectiveFrom == null)
        {
            return Fail(Loc.T("Enter the effective date."));
        }

        if (file == null || file.Length == 0)
            return Fail(Loc.T("Choose a PDF file."));
        if (file.Length > MaxFileBytes)
            return Fail(Loc.T("The file is larger than 10 MB."));
        if (Path.GetExtension(file.FileName).ToLowerInvariant() != ".pdf")
            return Fail(Loc.T("Only PDF files are accepted."));

        byte[] bytes;
        await using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        // %PDF
        if (
            bytes.Length < 8
            || bytes[0] != 0x25
            || bytes[1] != 0x50
            || bytes[2] != 0x44
            || bytes[3] != 0x46
        )
            return Fail(Loc.T("The file content does not match its extension."));

        List<ExtractedContributionRow> rows;
        try
        {
            rows = ContributionScheduleExtractor.Extract(bytes, scheme);
        }
        catch (InvalidOperationException ex)
        {
            return Fail(ex.Message);
        }

        var storedName = $"{Guid.NewGuid():N}.pdf";
        var dir = StorageDirectory();
        Directory.CreateDirectory(dir);
        var storedPath = Path.Combine(dir, storedName);
        await System.IO.File.WriteAllBytesAsync(storedPath, bytes, ct);

        try
        {
            var isNew = schedule == null;
            if (schedule == null)
            {
                schedule = new ContributionSchedule
                {
                    Scheme = scheme,
                    EffectiveFrom = effectiveFrom!.Value.Date,
                    Status = "Draft",
                    UploadedBy = User.Identity?.Name,
                    UploadedAt = DateTime.UtcNow,
                };
                _context.ContributionSchedules.Add(schedule);
            }

            var existingLowers = schedule.Bands.Select(b => b.LowerWage).ToHashSet();
            var added = 0;
            foreach (var r in rows)
            {
                if (!existingLowers.Add(r.Lower))
                    continue; // same band already present (page overlap)
                schedule.Bands.Add(
                    new ContributionScheduleBand
                    {
                        LowerWage = r.Lower,
                        UpperWage = r.Upper,
                        EmployerAmount = r.Employer,
                        EmployeeAmount = r.Employee,
                        TotalAmount = r.Total,
                        SecondEmployerAmount = r.SecondEmployer,
                        SecondEmployeeAmount = r.SecondEmployee,
                        SecondTotalAmount = r.SecondTotal,
                    }
                );
                added++;
            }

            schedule.Files.Add(
                new ContributionScheduleFile
                {
                    FileName = Path.GetFileName(file.FileName),
                    StoredFileName = storedName,
                    ContentType = "application/pdf",
                    Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    UploadedBy = User.Identity?.Name,
                    UploadedAt = DateTime.UtcNow,
                }
            );

            await _context.SaveChangesAsync(ct);

            _audit.RecordChanges(
                "ContributionSchedule",
                AuditAction.Update,
                schedule.Id,
                isNew
                    ? $"Uploaded {schedule.Scheme} schedule (effective {schedule.EffectiveFrom:yyyy-MM-dd})."
                    : $"Appended a page to {schedule.Scheme} schedule.",
                "contribution-schedule",
                [
                    new AuditChange
                    {
                        Field = "SourceFile",
                        OldValue = null,
                        NewValue = Path.GetFileName(file.FileName),
                    },
                    new AuditChange
                    {
                        Field = "BandsAdded",
                        OldValue = null,
                        NewValue = added,
                    },
                ]
            );
            await _context.SaveChangesAsync(ct);

            TempData["Success"] = Loc.T(
                "Extracted {0} rows ({1} new). Review them carefully before verifying.",
                rows.Count,
                added
            );
            return RedirectToPage(new { id = schedule.Id });
        }
        catch (Exception)
        {
            System.IO.File.Delete(storedPath);
            return Fail(Loc.T("Unable to save the extracted schedule."));
        }
    }

    // =========================================================
    // SAVE BANDS (also add / remove row)
    // =========================================================

    public async Task<IActionResult> OnPostSaveBandsAsync(int id, string? command)
    {
        var denied = await AuthorizeAsync(requireEdit: true);
        if (denied != null)
            return denied;
        var ct = HttpContext.RequestAborted;
        var scheme = Scheme;

        var schedule = await _context
            .ContributionSchedules.Include(s => s.Bands)
            .FirstOrDefaultAsync(s => s.Id == id && s.Scheme == scheme, ct);
        if (schedule == null)
            return NotFound();
        if (schedule.IsVerified)
        {
            TempData["Error"] = Loc.T("A verified schedule cannot be changed.");
            return RedirectToPage(new { id });
        }

        var rows = Bands.ToList();

        if (
            command != null
            && command.StartsWith("remove:", StringComparison.Ordinal)
            && int.TryParse(command.AsSpan(7), out var removeAt)
            && removeAt >= 0
            && removeAt < rows.Count
        )
        {
            rows.RemoveAt(removeAt);
        }
        else if (command == "add")
        {
            var next = rows.Count == 0 ? 0.01m : rows.Max(r => r.UpperWage ?? 0m) + 0.01m;
            rows.Add(new BandInput { LowerWage = next });
        }

        var isSocso = IsSocso;
        var newBands = rows.Select(r =>
            {
                var er = Money(r.EmployerAmount);
                var ee = Money(r.EmployeeAmount);
                // EIS has no Second Category, so those columns stay 0.
                var er2 = isSocso ? Money(r.SecondEmployerAmount) : 0m;
                var ee2 = isSocso ? Money(r.SecondEmployeeAmount) : 0m;
                return new ContributionScheduleBand
                {
                    ScheduleId = id,
                    LowerWage = Money(r.LowerWage),
                    UpperWage = Money(r.UpperWage),
                    EmployerAmount = er,
                    EmployeeAmount = ee,
                    // A blank total is filled in as employer + employee.
                    TotalAmount = r.TotalAmount is decimal t ? Money(t) : er + ee,
                    SecondEmployerAmount = er2,
                    SecondEmployeeAmount = ee2,
                    SecondTotalAmount =
                        !isSocso ? 0m
                        : r.SecondTotalAmount is decimal t2 ? Money(t2)
                        : er2 + ee2,
                };
            })
            .OrderBy(b => b.LowerWage)
            .ToList();

        var oldCount = schedule.Bands.Count;
        _context.ContributionScheduleBands.RemoveRange(schedule.Bands);
        _context.ContributionScheduleBands.AddRange(newBands);
        await _context.SaveChangesAsync(ct);

        _audit.RecordChanges(
            "ContributionSchedule",
            AuditAction.Update,
            schedule.Id,
            $"Edited bands of {schedule.Scheme} schedule (draft).",
            "contribution-schedule",
            [
                new AuditChange
                {
                    Field = "BandCount",
                    OldValue = oldCount,
                    NewValue = newBands.Count,
                },
            ]
        );
        await _context.SaveChangesAsync(ct);

        if (command is null or "save")
            TempData["Success"] = Loc.T("Bands saved.");
        return RedirectToPage(new { id });
    }

    // =========================================================
    // VERIFY
    // =========================================================

    public async Task<IActionResult> OnPostVerifyAsync(int id)
    {
        var denied = await AuthorizeAsync(requireEdit: true);
        if (denied != null)
            return denied;
        var ct = HttpContext.RequestAborted;
        var scheme = Scheme;

        var schedule = await _context
            .ContributionSchedules.Include(s => s.Bands)
            .FirstOrDefaultAsync(s => s.Id == id && s.Scheme == scheme, ct);
        if (schedule == null)
            return NotFound();
        if (schedule.IsVerified)
            return RedirectToPage(new { id });

        var issues = ContributionScheduleValidator.Validate(schedule.Scheme, schedule.Bands);
        if (issues.Count > 0)
        {
            TempData["Error"] = Loc.T("Fix the validation errors before verifying.");
            return RedirectToPage(new { id });
        }

        // A newly verified schedule replaces any other verified one for the same date.
        var replaced = await _context
            .ContributionSchedules.Where(s =>
                s.Id != id
                && s.IsVerified
                && s.Scheme == scheme
                && s.EffectiveFrom == schedule.EffectiveFrom
            )
            .ToListAsync(ct);
        foreach (var old in replaced)
        {
            old.IsVerified = false;
            old.Status = "Superseded";
        }

        schedule.IsVerified = true;
        schedule.Status = "Verified";
        schedule.VerifiedBy = User.Identity?.Name;
        schedule.VerifiedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);

        _audit.RecordChanges(
            "ContributionSchedule",
            AuditAction.Update,
            schedule.Id,
            $"Verified {schedule.Scheme} schedule (effective {schedule.EffectiveFrom:yyyy-MM-dd}).",
            "contribution-schedule",
            [
                new AuditChange
                {
                    Field = "Status",
                    OldValue = "Draft",
                    NewValue = "Verified",
                },
            ]
        );
        await _context.SaveChangesAsync(ct);

        TempData["Success"] = Loc.T("Schedule verified. Payroll can now use it.");
        return RedirectToPage(new { id });
    }

    // =========================================================
    // DELETE (drafts only)
    // =========================================================

    public async Task<IActionResult> OnPostDeleteAsync(int id)
    {
        var denied = await AuthorizeAsync(requireEdit: true);
        if (denied != null)
            return denied;
        var ct = HttpContext.RequestAborted;
        var scheme = Scheme;

        var schedule = await _context
            .ContributionSchedules.Include(s => s.Files)
            .FirstOrDefaultAsync(s => s.Id == id && s.Scheme == scheme, ct);
        if (schedule == null)
            return NotFound();
        if (schedule.IsVerified)
        {
            TempData["Error"] = Loc.T("A verified schedule cannot be deleted.");
            return RedirectToPage(new { id });
        }

        var paths = schedule
            .Files.Select(f => Path.Combine(StorageDirectory(), f.StoredFileName))
            .ToList();
        _context.ContributionSchedules.Remove(schedule);
        await _context.SaveChangesAsync(ct);

        foreach (var p in paths)
            if (System.IO.File.Exists(p))
                System.IO.File.Delete(p);

        _audit.RecordChanges(
            "ContributionSchedule",
            AuditAction.Update,
            id,
            $"Deleted draft {scheme} schedule.",
            "contribution-schedule",
            [
                new AuditChange
                {
                    Field = "Deleted",
                    OldValue = false,
                    NewValue = true,
                },
            ]
        );
        await _context.SaveChangesAsync(ct);

        TempData["Success"] = Loc.T("Draft deleted.");
        return RedirectToPage();
    }

    // =========================================================
    // SOURCE FILE (protected, inline)
    // =========================================================

    public async Task<IActionResult> OnGetFileAsync(int fileId)
    {
        var denied = await AuthorizeAsync(requireEdit: false);
        if (denied != null)
            return denied;
        var scheme = Scheme;

        var f = await _context
            .ContributionScheduleFiles.AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Id == fileId && x.Schedule!.Scheme == scheme,
                HttpContext.RequestAborted
            );
        if (f == null)
            return NotFound();

        // StoredFileName is a server-generated GUID + ".pdf", never user input.
        var path = Path.Combine(StorageDirectory(), f.StoredFileName);
        if (!System.IO.File.Exists(path))
            return NotFound();

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return PhysicalFile(path, "application/pdf");
    }

    // =========================================================
    // HELPERS
    // =========================================================

    private async Task<IActionResult?> AuthorizeAsync(bool requireEdit)
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();
        var access = await _navigation.GetModuleAccessAsync(
            User,
            ModuleKey,
            HttpContext.RequestAborted
        );
        var canEdit = access != null && (access.IsSystemAccount || access.CanEdit);
        if (access == null || (requireEdit && !canEdit))
            return Forbid();
        CanEdit = canEdit;
        return null;
    }

    // Same folder as before, so drafts uploaded earlier keep their source files.
    private string StorageDirectory() =>
        Path.Combine(_env.ContentRootPath, "App_Data", "contribution-schedules");

    private static decimal Money(decimal? v) =>
        Math.Round(v ?? 0m, 2, MidpointRounding.AwayFromZero);
}

// =========================================================
// VALIDATION
// =========================================================

public static class ContributionScheduleValidator
{
    public static List<ScheduleIssue> Validate(
        string scheme,
        IEnumerable<ContributionScheduleBand> bands
    )
    {
        var issues = new List<ScheduleIssue>();
        var sorted = bands.OrderBy(b => b.LowerWage).ToList();
        var socso = scheme == ContributionSchemes.Socso;

        if (sorted.Count == 0)
        {
            issues.Add(new(0, "The schedule has no bands."));
            return issues;
        }

        if (sorted[0].LowerWage != 0.01m)
            issues.Add(new(1, "The first band should start at 0.01."));

        for (var i = 0; i < sorted.Count; i++)
        {
            var b = sorted[i];
            var row = i + 1;

            if (b.UpperWage < b.LowerWage)
                issues.Add(new(row, "Upper wage is below lower wage."));

            if (
                b.EmployerAmount < 0
                || b.EmployeeAmount < 0
                || b.TotalAmount < 0
                || b.SecondEmployerAmount < 0
                || b.SecondEmployeeAmount < 0
                || b.SecondTotalAmount < 0
            )
                issues.Add(new(row, "Amounts cannot be negative."));

            if (b.EmployerAmount + b.EmployeeAmount != b.TotalAmount)
                issues.Add(
                    new(
                        row,
                        socso
                            ? "First Category: employer + employee does not equal the total."
                            : "Employer + employee does not equal the total."
                    )
                );

            if (socso && b.SecondEmployerAmount + b.SecondEmployeeAmount != b.SecondTotalAmount)
                issues.Add(
                    new(row, "Second Category: employer + employee does not equal the total.")
                );

            if (i > 0)
            {
                var prev = sorted[i - 1];
                var expected = prev.UpperWage + 0.01m;
                if (b.LowerWage != expected)
                    issues.Add(
                        new(
                            row,
                            $"Gap or overlap with the previous band (expected lower wage {expected:N2})."
                        )
                    );

                if (b.EmployeeAmount < prev.EmployeeAmount)
                    issues.Add(new(row, "Employee contribution decreases as wages rise."));
            }
        }

        return issues;
    }
}

// =========================================================
// EXTRACTION (PdfPig text layer, no external service)
// =========================================================

public sealed record ExtractedContributionRow(
    decimal Lower,
    decimal Upper,
    decimal Employer,
    decimal Employee,
    decimal Total,
    decimal SecondEmployer,
    decimal SecondEmployee,
    decimal SecondTotal
);

/// <summary>
/// Reads the contribution table from a text-based PDF. Words are grouped into lines by vertical
/// position. On each line the wage range is read first, then the amounts that follow it.
///
/// Wage range forms understood:
///   0.01 to 30.00  /  30.01 - 50.00  /  Up to RM30  /  Wages exceed RM30 but not RM50
/// Amount forms understood: 0.40, RM1.20, 40 sen, NIL.
///
/// Amount counts per line:
///   EIS:   3 = employer, employee, total
///   SOCSO: 3 = First Category only
///          4 = First Category (3) + Second Category employer only
///          6 = First Category (3) + Second Category (employer, employee, total)
///          7 = First (employer, invalidity, non-employment injury, total) + Second (employer, employee, total);
///              employee share = invalidity + non-employment injury
///
/// Lines that do not match are ignored, and anything missed shows up as a gap in validation.
/// A row whose wage text wraps over several lines is not recognised: add or fix it in the editor.
/// Scanned PDFs have no text layer and cannot be read this way.
/// </summary>
public static class ContributionScheduleExtractor
{
    private const string N = @"\d[\d,]*(?:\.\d{1,2})?";

    private static readonly Regex RangeRx = new(
        $@"^\s*(?:\d{{1,3}}\s+)?(?:from\s+)?(?:RM\s*)?(?<lo>\d[\d,]*\.\d{{2}})\s*(?:to|-|–|—)?\s*(?:RM\s*)?(?<hi>\d[\d,]*\.\d{{2}})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    private static readonly Regex ExceedRx = new(
        $@"(?:exceed(?:s|ing)?|more\s+than|above)\s*(?:RM\s*)?(?<lo>{N})\s*but\s*(?:does\s+)?(?:not|less\s+than)\s*(?:exceed(?:ing)?\s*|more\s+than\s*)?(?:RM\s*)?(?<hi>{N})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    private static readonly Regex UpToRx = new(
        $@"(?:up\s+to|not\s+exceeding)\s*(?:RM\s*)?(?<hi>{N})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    private static readonly Regex AmountRx = new(
        $@"(?<nil>\bNIL\b)|(?:RM\s*)?(?<n>{N})(?:\s*(?<sen>sen\b))?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    public static List<ExtractedContributionRow> Extract(byte[] pdfBytes, string scheme)
    {
        var rows = new List<ExtractedContributionRow>();
        var sawText = false;

        try
        {
            using var pdf = PdfDocument.Open(pdfBytes);
            foreach (var page in pdf.GetPages())
            {
                var words = page.GetWords()
                    .OrderByDescending(w => w.BoundingBox.Bottom)
                    .ThenBy(w => w.BoundingBox.Left)
                    .ToList();
                if (words.Count > 0)
                    sawText = true;

                var lines = new List<List<Word>>();
                foreach (var w in words)
                {
                    var line = lines.Count > 0 ? lines[^1] : null;
                    if (
                        line != null
                        && Math.Abs(line[0].BoundingBox.Bottom - w.BoundingBox.Bottom) <= 3
                    )
                        line.Add(w);
                    else
                        lines.Add([w]);
                }

                foreach (var line in lines)
                {
                    var text = string.Join(
                        " ",
                        line.OrderBy(w => w.BoundingBox.Left).Select(w => w.Text)
                    );
                    var row = TryParseLine(text, scheme);
                    if (row != null)
                        rows.Add(row);
                }
            }
        }
        catch (Exception)
        {
            throw new InvalidOperationException(
                Loc.T("The PDF could not be read. It may be damaged or password-protected.")
            );
        }

        if (!sawText)
            throw new InvalidOperationException(
                Loc.T("This PDF has no text layer (it looks like a scan). Upload a text-based PDF.")
            );
        if (rows.Count == 0)
            throw new InvalidOperationException(
                Loc.T("No table rows were recognised in this PDF.")
            );

        return rows;
    }

    private static ExtractedContributionRow? TryParseLine(string text, string scheme)
    {
        decimal lower,
            upper;
        string rest;

        var m = RangeRx.Match(text);
        if (m.Success)
        {
            lower = Parse(m.Groups["lo"].Value);
            upper = Parse(m.Groups["hi"].Value);
            rest = text[(m.Index + m.Length)..];
        }
        else if ((m = ExceedRx.Match(text)).Success)
        {
            lower = Parse(m.Groups["lo"].Value) + 0.01m;
            upper = Parse(m.Groups["hi"].Value);
            rest = text[(m.Index + m.Length)..];
        }
        else if ((m = UpToRx.Match(text)).Success)
        {
            lower = 0.01m;
            upper = Parse(m.Groups["hi"].Value);
            rest = text[(m.Index + m.Length)..];
        }
        else
        {
            return null;
        }

        var a = new List<decimal>();
        foreach (Match am in AmountRx.Matches(rest))
        {
            if (am.Groups["nil"].Success)
                a.Add(0m);
            else
            {
                var v = Parse(am.Groups["n"].Value);
                a.Add(am.Groups["sen"].Success ? Math.Round(v / 100m, 2) : v);
            }
        }

        if (scheme == ContributionSchemes.Eis)
            return a.Count == 3 ? new(lower, upper, a[0], a[1], a[2], 0m, 0m, 0m) : null;

        return a.Count switch
        {
            3 => new(lower, upper, a[0], a[1], a[2], 0m, 0m, 0m),
            4 => new(lower, upper, a[0], a[1], a[2], a[3], 0m, a[3]),
            6 => new(lower, upper, a[0], a[1], a[2], a[3], a[4], a[5]),
            7 => new(lower, upper, a[0], a[1] + a[2], a[3], a[4], a[5], a[6]),
            _ => null,
        };
    }

    private static decimal Parse(string s) =>
        Math.Round(
            decimal.Parse(s.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture),
            2,
            MidpointRounding.AwayFromZero
        );
}
