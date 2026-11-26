using System.Globalization;
using System.Text;
using HrmsLogin.Models;

namespace HrmsLogin.Services;

public sealed record TaskAttachmentLimits(long MaxFileBytes, int MaxFiles, long MaxBatchBytes);
public sealed record TaskAttachmentType(string MimeType, string Category, string? Preview);

public sealed class TaskAttachmentException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class TaskAttachmentPolicy
{
    public const string Material = "material";
    public const string Submission = "submission";
    public const string HrSlug = "staff-scorecard";
    public const long MaxRequestBytes = 32_000_000;
    public const long MaxBatchBytes = 30_000_000;

    private static readonly string[] DefaultDenyList =
    [
        ".exe", ".msi", ".msp", ".com", ".scr", ".dll", ".sys", ".cpl", ".bat", ".cmd", ".ps1",
        ".psm1", ".vbs", ".vbe", ".js", ".jse", ".mjs", ".cjs", ".wsf", ".wsh", ".hta", ".jar",
        ".sh", ".bash", ".zsh", ".fish", ".command", ".app", ".dmg", ".pkg", ".apk", ".deb", ".rpm",
        ".reg", ".lnk", ".scf", ".url", ".py", ".pl", ".rb", ".php", ".asp", ".aspx", ".desktop"
    ];

    public static TaskAttachmentLimits Limits(IConfiguration config) =>
        new(Math.Clamp(config.GetValue("KpiAppraisal:Tasks:MaxFileBytes", 10_000_000L), 1, 25_000_000),
            Math.Clamp(config.GetValue("KpiAppraisal:Tasks:MaxFilesPerTask", 10), 1, 50), MaxBatchBytes);

    public static HashSet<string> DeniedExtensions(IConfiguration config)
    {
        var section = config.GetSection("KpiAppraisal:Tasks:DeniedExtensions");
        var configured = section.GetChildren().Select(x => x.Value ?? "").ToArray();
        return (configured.Length == 0 ? DefaultDenyList : configured)
            .Select(x => "." + x.Trim().TrimStart('.')).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static string SafeFileName(string name)
    {
        var basename = Path.GetFileName(name.Replace('\\', '/'));
        var clean = new string(basename.Where(x => !char.IsControl(x) && !char.IsSurrogate(x)
            && CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.Format && !"<>:\"|?*".Contains(x)).ToArray()).Trim(' ', '.');
        if (clean.Length == 0) return "attachment";
        if (clean.Length <= 150) return clean;
        var extension = Path.GetExtension(clean);
        if (extension.Length > 24) return clean[..150];
        return clean[..(150 - extension.Length)] + extension;
    }

    public static void ValidateName(string originalName, HashSet<string> denied)
    {
        var extension = Path.GetExtension(SafeFileName(originalName));
        if (denied.Contains(extension))
            throw new TaskAttachmentException("blocked", "This file type is blocked by the attachment policy.");
    }

    public static void ValidateBatch(IEnumerable<long> sizes, TaskAttachmentLimits limits)
    {
        var lengths = sizes.ToList();
        if (lengths.Count == 0) throw new TaskAttachmentException("validation", "Choose at least one file.");
        ValidateCount(0, lengths.Count, limits);
        if (lengths.Any(x => x <= 0 || x > limits.MaxFileBytes) || lengths.Sum() > limits.MaxBatchBytes)
            throw new TaskAttachmentException("validation", "Check the file size and the total upload limit.");
    }

    public static void ValidateCount(int current, int incoming, TaskAttachmentLimits limits)
    {
        if (current + incoming > limits.MaxFiles)
            throw new TaskAttachmentException("validation", "This task has reached its attachment limit.");
    }

    public static bool CanRead(AppraisalActor actor, AppraisalTask task, IReadOnlySet<long> reports)
    {
        if (actor.CompanyId != task.CompanyId) return false;
        if (actor.Access.RouteSlug == AppraisalTaskService.PersonalSlug)
            return actor.EmployeeId == task.EmployeeId;
        if (task.AssignerId == null) return false;
        if (actor.Access.RouteSlug == HrSlug)
            return actor.Access.DataScope == "COMPANY" && actor.Access.CanViewSensitive;
        return actor.Access.RouteSlug == AppraisalTaskService.TeamSlug && actor.Access.DataScope is "TEAM" or "COMPANY"
            && actor.EmployeeId.HasValue && (actor.EmployeeId == task.AssignerId || reports.Contains(task.EmployeeId));
    }

    public static bool CanUpload(AppraisalActor actor, AppraisalTask task, string kind)
    {
        if (actor.CompanyId != task.CompanyId || !actor.EmployeeId.HasValue || !actor.Access.CanEdit
            || task.Status is "APPROVED" or "CANCELLED") return false;
        if (actor.Access.RouteSlug == AppraisalTaskService.PersonalSlug && actor.EmployeeId == task.EmployeeId)
            return kind == (task.AssignerId.HasValue ? Submission : Material);
        return kind == Material && actor.Access.RouteSlug == AppraisalTaskService.TeamSlug
            && actor.EmployeeId == task.AssignerId && actor.Access.DataScope is "TEAM" or "COMPANY";
    }

    public static bool CanRemove(AppraisalActor actor, AppraisalTask task, TaskAttachment file) =>
        file.UploadedBy == actor.UserId && file.DeletedAt == null && file.SupersededAt == null && CanUpload(actor, task, file.Kind);

    public static IQueryable<TaskAttachment> Listed(IQueryable<TaskAttachment> rows, bool history) =>
        rows.Where(file => file.DeletedAt == null && (history || file.SupersededAt == null));

    public static void Supersede(IEnumerable<TaskAttachment> current, DateTimeOffset now)
    {
        foreach (var file in current.Where(x => x.Kind == Submission && x.DeletedAt == null && x.SupersededAt == null))
            file.SupersededAt = now;
    }

    public static TaskAttachmentType Inspect(string name, ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("MZ"u8) || bytes.StartsWith(new byte[] { 0x7f, 0x45, 0x4c, 0x46 }) || bytes.StartsWith("#!"u8)
            || bytes.StartsWith(new byte[] { 0xfe, 0xed, 0xfa, 0xce }) || bytes.StartsWith(new byte[] { 0xfe, 0xed, 0xfa, 0xcf })
            || bytes.StartsWith(new byte[] { 0xce, 0xfa, 0xed, 0xfe }) || bytes.StartsWith(new byte[] { 0xcf, 0xfa, 0xed, 0xfe }))
            throw new TaskAttachmentException("blocked", "Executable or script content is blocked by the attachment policy.");
        if (bytes.StartsWith("%PDF-"u8)) return new("application/pdf", "pdf", "pdf");
        if (bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return new("image/png", "image", "image");
        if (bytes.StartsWith(new byte[] { 255, 216, 255 })) return new("image/jpeg", "image", "image");
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return new("image/gif", "image", "image");
        if (bytes.StartsWith("RIFF"u8) && bytes.Length >= 12)
        {
            if (bytes[8..].StartsWith("WEBP"u8)) return new("image/webp", "image", "image");
            if (bytes[8..].StartsWith("WAVE"u8)) return new("audio/wav", "media", "audio");
        }
        if (bytes.Length >= 12 && bytes[4..].StartsWith("ftyp"u8))
        {
            if (bytes[8..].StartsWith("M4A "u8)) return new("audio/mp4", "media", "audio");
            if (bytes[8..].StartsWith("avif"u8) || bytes[8..].StartsWith("avis"u8)) return new("image/avif", "image", "image");
            if (bytes[8..].StartsWith("isom"u8) || bytes[8..].StartsWith("mp4"u8) || bytes[8..].StartsWith("avc1"u8))
                return new("video/mp4", "media", "video");
        }
        if (bytes.StartsWith("ID3"u8) || bytes.StartsWith(new byte[] { 255, 251 })) return new("audio/mpeg", "media", "audio");
        if (bytes.StartsWith("fLaC"u8)) return new("audio/flac", "media", "audio");
        if (bytes.StartsWith("OggS"u8) && (bytes.IndexOf("OpusHead"u8) >= 0 || bytes.IndexOf("vorbis"u8) >= 0))
            return new("audio/ogg", "media", "audio");
        if (bytes.StartsWith(new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }) && bytes[..Math.Min(bytes.Length, 64)].IndexOf("webm"u8) >= 0)
            return new("video/webm", "media", "video");
        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is ".txt" or ".csv" && IsUtf8Text(bytes))
            return new(extension == ".csv" ? "text/csv" : "text/plain", extension == ".csv" ? "spreadsheet" : "document", "text");
        return new("application/octet-stream", extension switch
        {
            ".docx" or ".doc" or ".odt" or ".rtf" => "document",
            ".xls" or ".xlsx" or ".ods" or ".csv" => "spreadsheet",
            ".ppt" or ".pptx" or ".odp" => "presentation",
            ".zip" or ".rar" or ".7z" or ".gz" or ".tar" => "archive",
            ".json" or ".xml" or ".html" or ".css" or ".sql" or ".cs" => "code",
            ".svg" or ".bmp" or ".tiff" or ".heic" => "image",
            _ => "other"
        }, null);
    }

    private static bool IsUtf8Text(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var text = new UTF8Encoding(false, true).GetString(bytes);
            return !text.Any(x => char.IsControl(x) && x is not ('\r' or '\n' or '\t'));
        }
        catch (DecoderFallbackException) { return false; }
    }
}
