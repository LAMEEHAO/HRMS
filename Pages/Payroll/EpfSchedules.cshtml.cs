using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace HrmsLogin.Pages.Payroll;

/// <summary>
/// One page, three states:
///   /Payroll/EpfSchedules            -> list of schedules + upload form (creates a Draft)
///   /Payroll/EpfSchedules?id=5       -> review: source file, editable bands, validation, Verify
/// Handlers: Upload, SaveBands, Verify, Delete, File.
/// </summary>
[Authorize]
public class EpfSchedulesModel : PageModel
{
    private const string ModuleKey = "payroll-setup"; // or register a dedicated "epf-schedules" key
    private const long MaxFileBytes = 10 * 1024 * 1024;
    private static readonly string[] AllowedExtensions = [".pdf"];

    private readonly HrmsDbContext _context;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;
    private readonly IWebHostEnvironment _env;

    public EpfSchedulesModel(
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

    // =========================================================
    // VIEW STATE
    // =========================================================

    public bool CanEdit { get; private set; }
    public List<ScheduleRow> Schedules { get; private set; } = [];
    public EpfSchedule? Current { get; private set; }
    public List<ScheduleIssue> Issues { get; private set; } = [];

    public bool CanVerify =>
        CanEdit && Current is { IsVerified: false, Bands.Count: > 0 } && Issues.Count == 0;

    // Confirm each part's description against the actual Third Schedule text.
    public static readonly List<SelectListItem> Parts =
    [
        new("Part A - citizens / permanent residents / elected non-citizens (under 60)", "A"),
        new("Part B", "B"),
        new("Part C", "C"),
        new("Part D", "D"),
        new("Part E", "E"),
    ];

    [BindProperty]
    public List<BandInput> Bands { get; set; } = [];

    public sealed class ScheduleRow
    {
        public int Id { get; init; }
        public string PartCode { get; init; } = "";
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

        public static BandInput From(EpfScheduleBand b) =>
            new()
            {
                LowerWage = b.LowerWage,
                UpperWage = b.UpperWage,
                EmployerAmount = b.EmployerAmount,
                EmployeeAmount = b.EmployeeAmount,
                TotalAmount = b.TotalAmount,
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

        Schedules = await _context
            .EpfSchedules.AsNoTracking()
            .OrderBy(s => s.PartCode)
            .ThenByDescending(s => s.EffectiveFrom)
            .Select(s => new ScheduleRow
            {
                Id = s.Id,
                PartCode = s.PartCode,
                EffectiveFrom = s.EffectiveFrom,
                Status = s.Status,
                BandCount = s.Bands.Count,
                FileCount = s.Files.Count,
                UploadedAt = s.UploadedAt,
            })
            .ToListAsync(ct);

        if (id == null)
            return;

        Current = await _context
            .EpfSchedules.AsNoTracking()
            .Include(s => s.Files)
            .Include(s => s.Bands)
            .FirstOrDefaultAsync(s => s.Id == id, ct);
        if (Current == null)
            return;

        Current.Bands = Current.Bands.OrderBy(b => b.LowerWage).ToList();
        Bands = Current.Bands.Select(BandInput.From).ToList();
        Issues = EpfScheduleValidator.Validate(Current.Bands);
    }

    // =========================================================
    // UPLOAD: new draft, or append another page to an existing draft
    // =========================================================

    public async Task<IActionResult> OnPostUploadAsync(
        string? partCode,
        DateTime? effectiveFrom,
        int? scheduleId,
        IFormFile? file
    )
    {
        var denied = await AuthorizeAsync(requireEdit: true);
        if (denied != null)
            return denied;
        var ct = HttpContext.RequestAborted;

        IActionResult Fail(string message)
        {
            TempData["Error"] = message;
            return RedirectToPage(new { id = scheduleId });
        }

        // ---- validate input ----
        EpfSchedule? schedule = null;
        if (scheduleId != null)
        {
            schedule = await _context
                .EpfSchedules.Include(s => s.Bands)
                .FirstOrDefaultAsync(s => s.Id == scheduleId, ct);
            if (schedule == null)
                return NotFound();
            if (schedule.IsVerified)
                return Fail(Loc.T("A verified schedule cannot be changed."));
        }
        else
        {
            if (string.IsNullOrWhiteSpace(partCode) || !Parts.Any(p => p.Value == partCode))
                return Fail(Loc.T("Select the Part of the schedule."));
            if (effectiveFrom == null)
                return Fail(Loc.T("Enter the effective date."));
        }

        if (file == null || file.Length == 0)
            return Fail(Loc.T("Choose a PDF file."));
        if (file.Length > MaxFileBytes)
            return Fail(Loc.T("The file is larger than 10 MB."));

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext))
            return Fail(Loc.T("Only PDF files are accepted."));

        byte[] bytes;
        await using (var ms = new MemoryStream())
        {
            await file.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        if (!LooksLikeExpectedType(bytes, ext))
            return Fail(Loc.T("The file content does not match its extension."));

        // ---- extract ----
        List<ExtractedRow> rows;
        try
        {
            rows = EpfScheduleExtractor.Extract(bytes);
        }
        catch (InvalidOperationException ex)
        {
            return Fail(ex.Message);
        }

        // ---- store the source file outside wwwroot ----
        var storedName = $"{Guid.NewGuid():N}{ext}";
        var dir = StorageDirectory();
        Directory.CreateDirectory(dir);
        var storedPath = Path.Combine(dir, storedName);
        await System.IO.File.WriteAllBytesAsync(storedPath, bytes, ct);

        try
        {
            var isNew = schedule == null;
            if (schedule == null)
            {
                schedule = new EpfSchedule
                {
                    PartCode = partCode!,
                    EffectiveFrom = effectiveFrom!.Value.Date,
                    Status = "Draft",
                    UploadedBy = User.Identity?.Name,
                    UploadedAt = DateTime.UtcNow,
                };
                _context.EpfSchedules.Add(schedule);
            }

            var existingLowers = schedule.Bands.Select(b => b.LowerWage).ToHashSet();
            var added = 0;
            foreach (var r in rows)
            {
                if (!existingLowers.Add(r.Lower))
                    continue; // same band already present (page overlap)
                schedule.Bands.Add(
                    new EpfScheduleBand
                    {
                        LowerWage = r.Lower,
                        UpperWage = r.Upper,
                        EmployerAmount = r.Employer,
                        EmployeeAmount = r.Employee,
                        TotalAmount = r.Total,
                    }
                );
                added++;
            }

            schedule.Files.Add(
                new EpfScheduleFile
                {
                    FileName = Path.GetFileName(file.FileName),
                    StoredFileName = storedName,
                    ContentType = ContentTypeFor(ext),
                    Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    UploadedBy = User.Identity?.Name,
                    UploadedAt = DateTime.UtcNow,
                }
            );

            await _context.SaveChangesAsync(ct);

            _audit.RecordChanges(
                "EpfSchedule",
                AuditAction.Update,
                schedule.Id,
                isNew
                    ? $"Uploaded EPF schedule Part {schedule.PartCode} (effective {schedule.EffectiveFrom:yyyy-MM-dd})."
                    : $"Appended a page to EPF schedule Part {schedule.PartCode}.",
                "epf-schedule",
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

        var schedule = await _context
            .EpfSchedules.Include(s => s.Bands)
            .FirstOrDefaultAsync(s => s.Id == id, ct);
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

        var newBands = rows.Select(r =>
            {
                var employer = Money(r.EmployerAmount);
                var employee = Money(r.EmployeeAmount);
                return new EpfScheduleBand
                {
                    ScheduleId = id,
                    LowerWage = Money(r.LowerWage),
                    UpperWage = Money(r.UpperWage),
                    EmployerAmount = employer,
                    EmployeeAmount = employee,
                    // A blank total is filled in as employer + employee.
                    TotalAmount = r.TotalAmount is decimal t ? Money(t) : employer + employee,
                };
            })
            .OrderBy(b => b.LowerWage)
            .ToList();

        var oldCount = schedule.Bands.Count;
        _context.EpfScheduleBands.RemoveRange(schedule.Bands);
        _context.EpfScheduleBands.AddRange(newBands);
        await _context.SaveChangesAsync(ct);

        _audit.RecordChanges(
            "EpfSchedule",
            AuditAction.Update,
            schedule.Id,
            $"Edited bands of EPF schedule Part {schedule.PartCode} (draft).",
            "epf-schedule",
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

        var schedule = await _context
            .EpfSchedules.Include(s => s.Bands)
            .FirstOrDefaultAsync(s => s.Id == id, ct);
        if (schedule == null)
            return NotFound();
        if (schedule.IsVerified)
            return RedirectToPage(new { id });

        var issues = EpfScheduleValidator.Validate(schedule.Bands);
        if (issues.Count > 0)
        {
            TempData["Error"] = Loc.T("Fix the validation errors before verifying.");
            return RedirectToPage(new { id });
        }

        // A newly verified schedule replaces any other verified one for the same Part and date.
        var replaced = await _context
            .EpfSchedules.Where(s =>
                s.Id != id
                && s.IsVerified
                && s.PartCode == schedule.PartCode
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
            "EpfSchedule",
            AuditAction.Update,
            schedule.Id,
            $"Verified EPF schedule Part {schedule.PartCode} (effective {schedule.EffectiveFrom:yyyy-MM-dd}).",
            "epf-schedule",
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

        var schedule = await _context
            .EpfSchedules.Include(s => s.Files)
            .FirstOrDefaultAsync(s => s.Id == id, ct);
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
        var part = schedule.PartCode;
        _context.EpfSchedules.Remove(schedule);
        await _context.SaveChangesAsync(ct);

        foreach (var p in paths)
            if (System.IO.File.Exists(p))
                System.IO.File.Delete(p);

        _audit.RecordChanges(
            "EpfSchedule",
            AuditAction.Update,
            id,
            $"Deleted draft EPF schedule Part {part}.",
            "epf-schedule",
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
    // SOURCE FILE DOWNLOAD (protected, inline)
    // =========================================================

    public async Task<IActionResult> OnGetFileAsync(int fileId)
    {
        var denied = await AuthorizeAsync(requireEdit: false);
        if (denied != null)
            return denied;

        var f = await _context
            .EpfScheduleFiles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == fileId, HttpContext.RequestAborted);
        if (f == null)
            return NotFound();

        // StoredFileName is a server-generated GUID + extension, never user input.
        var path = Path.Combine(StorageDirectory(), f.StoredFileName);
        if (!System.IO.File.Exists(path))
            return NotFound();

        var allowedContentType = f.ContentType?.Trim().ToLowerInvariant() switch
        {
            "application/pdf" => "application/pdf",
            "image/png" => "image/png",
            "image/jpeg" or "image/jpg" => "image/jpeg",
            _ => null,
        };

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        if (allowedContentType is null)
            return PhysicalFile(
                path,
                "application/octet-stream",
                Path.GetFileName(f.StoredFileName)
            );

        return PhysicalFile(path, allowedContentType);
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

    private string StorageDirectory() =>
        Path.Combine(_env.ContentRootPath, "App_Data", "epf-schedules");

    private static decimal Money(decimal? v) =>
        Math.Round(v ?? 0m, 2, MidpointRounding.AwayFromZero);

    private static string ContentTypeFor(string ext) =>
        ext switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            _ => "image/jpeg",
        };

    private static bool LooksLikeExpectedType(byte[] b, string ext)
    {
        if (b.Length < 8)
            return false;
        return ext switch
        {
            ".pdf" => b[0] == 0x25 && b[1] == 0x50 && b[2] == 0x44 && b[3] == 0x46, // %PDF
            ".png" => b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47,
            _ => b[0] == 0xFF && b[1] == 0xD8, // JPEG
        };
    }
}

// =========================================================
// VALIDATION (shared with the review page; payroll can reuse it too)
// =========================================================

/// <summary>Row 0 means the problem is about the table as a whole.</summary>
public sealed record ScheduleIssue(int Row, string Message);

public static class EpfScheduleValidator
{
    public static List<ScheduleIssue> Validate(IEnumerable<EpfScheduleBand> bands)
    {
        var issues = new List<ScheduleIssue>();
        var sorted = bands.OrderBy(b => b.LowerWage).ToList();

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

            if (b.EmployerAmount < 0 || b.EmployeeAmount < 0 || b.TotalAmount < 0)
                issues.Add(new(row, "Amounts cannot be negative."));

            if (b.EmployerAmount + b.EmployeeAmount != b.TotalAmount)
                issues.Add(new(row, "Employer + employee does not equal the total."));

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

                // Only the employee share is checked. The employer share can legitimately drop
                // where the employer rate changes (13% to 12% above RM5,000 wages).
                if (b.EmployeeAmount < prev.EmployeeAmount)
                    issues.Add(new(row, "Employee contribution decreases as wages rise."));
            }
        }

        return issues;
    }
}

// =========================================================
// EXTRACTION (PdfPig: reads the PDF's text layer, no external service)
// =========================================================

public sealed record ExtractedRow(
    decimal Lower,
    decimal Upper,
    decimal Employer,
    decimal Employee,
    decimal Total
);

/// <summary>
/// Reads the contribution table from a text-based PDF. Words are grouped into lines by their
/// vertical position, and each line of the form
///   From  10.01  to  20.00  3.00  3.00  6.00      (NIL = 0)
/// becomes one band. Lines that do not match (headings, notes, page numbers) are ignored, and
/// anything missed shows up as a gap in the validation step.
/// Scanned PDFs have no text layer and cannot be read this way.
/// </summary>
public static class EpfScheduleExtractor
{
    private const string Amount = @"(?:NIL|[\d,]+(?:\.\d{1,2})?)";

    private static readonly Regex RowPattern = new(
        $@"^\s*(?:From\s+)?(?<lo>[\d,]+\.\d{{2}})\s+to\s+(?<hi>[\d,]+\.\d{{2}})\s+(?<er>{Amount})\s+(?<ee>{Amount})\s+(?<tot>{Amount})\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    public static List<ExtractedRow> Extract(byte[] pdfBytes)
    {
        var rows = new List<ExtractedRow>();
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

                // Group words that sit on the same visual line (within 3 points vertically).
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
                    var m = RowPattern.Match(text);
                    if (!m.Success)
                        continue;

                    rows.Add(
                        new ExtractedRow(
                            Parse(m.Groups["lo"].Value),
                            Parse(m.Groups["hi"].Value),
                            Parse(m.Groups["er"].Value),
                            Parse(m.Groups["ee"].Value),
                            Parse(m.Groups["tot"].Value)
                        )
                    );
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

    private static decimal Parse(string s) =>
        s.Equals("NIL", StringComparison.OrdinalIgnoreCase)
            ? 0m
            : Math.Round(
                decimal.Parse(
                    s.Replace(",", ""),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture
                ),
                2,
                MidpointRounding.AwayFromZero
            );
}
