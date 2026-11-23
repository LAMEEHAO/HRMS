using System.Globalization;
using System.Security.Cryptography;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record TaskAttachmentItem(string Id, string Kind, int Version, string Name, long SizeBytes,
    string MimeType, string Category, string? Preview, string Status, string? UploadedByName, DateTimeOffset CreatedAt,
    bool Historical, bool CanRemove);
public sealed record TaskAttachmentList(TaskAttachmentLimits Limits, int SubmissionVersion, int ActiveCount,
    bool CanUploadMaterials, bool CanUploadSubmission, IReadOnlyList<TaskAttachmentItem> Files);
public sealed record TaskAttachmentDownload(string Name, byte[] Data);

public sealed class TaskAttachmentLinks(IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector protector = provider.CreateProtector("HRMS.TaskAttachments.Download.v1").ToTimeLimitedDataProtector();

    public string Issue(AppraisalActor actor, long fileId) => protector.Protect(
        FormattableString.Invariant($"{actor.UserId}:{actor.CompanyId}:{fileId}"), TimeSpan.FromMinutes(5));

    public long? Read(AppraisalActor actor, string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1500) return null;
        try
        {
            var fields = protector.Unprotect(token).Split(':');
            return fields.Length == 3 && fields[0] == actor.UserId.ToString(CultureInfo.InvariantCulture)
                && fields[1] == actor.CompanyId.ToString(CultureInfo.InvariantCulture)
                && long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var fileId) ? fileId : null;
        }
        catch (CryptographicException) { return null; }
    }
}

public sealed class TaskAttachmentService(HrmsDbContext db, AppraisalAuthorization authorization,
    IRecruitmentFileScanner scanner, IConfiguration config, ILogger<TaskAttachmentService> logger)
{
    private sealed record Prepared(string Name, byte[] Data, TaskAttachmentType Type, string Checksum);

    public TaskAttachmentLimits Limits => TaskAttachmentPolicy.Limits(config);

    public async Task<bool> ReadyAsync(CancellationToken ct) =>
        !db.Database.IsSqlServer() || await db.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN OBJECT_ID('dbo.task_attachments','U') IS NOT NULL
                        AND OBJECT_ID('dbo.task_attachment_content','U') IS NOT NULL THEN 1 ELSE 0 END AS Value
            """).SingleAsync(ct) == 1;

    private IQueryable<TaskAttachment> ForTask(long taskId) => db.Set<TaskAttachment>().Where(x => x.TaskId == taskId);

    private async Task<AppraisalTask> RequireTaskAsync(AppraisalActor actor, long taskId, bool tracking, CancellationToken ct)
    {
        IQueryable<AppraisalTask> query = db.Set<AppraisalTask>();
        if (!tracking) query = query.AsNoTracking();
        var task = await query.SingleOrDefaultAsync(x => x.Id == taskId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new UnauthorizedAccessException();
        HashSet<long> reports = [];
        if (actor.Access.RouteSlug != TaskAttachmentPolicy.HrSlug)
        {
            if (actor.EmployeeId is not long employee || !await db.Employees.AnyAsync(x => x.Id == employee
                && x.CompanyId == actor.CompanyId && x.IsActive && x.DeletedAt == null, ct))
                throw new UnauthorizedAccessException();
            if (actor.Access.RouteSlug == AppraisalTaskService.TeamSlug && task.AssignerId != employee)
                reports = AppraisalTaskService.Reports(await AppraisalTaskService.PeopleAsync(db, actor.CompanyId, ct), employee);
        }
        if (!TaskAttachmentPolicy.CanRead(actor, task, reports)) throw new UnauthorizedAccessException();
        return task;
    }

    private Task<bool> CycleOpenAsync(AppraisalTask task, CancellationToken ct) => task.CycleId is not long cycle
        ? Task.FromResult(true)
        : db.Set<AppraisalCycle>().AnyAsync(x => x.Id == cycle && x.CompanyId == task.CompanyId
            && x.DeletedAt == null && x.WorkflowState == "OPEN", ct);

    private async Task<int> LatestVersionAsync(long taskId, CancellationToken ct) =>
        await ForTask(taskId).Where(x => x.Kind == TaskAttachmentPolicy.Submission).MaxAsync(x => (int?)x.Version, ct) ?? 0;

    public async Task<TaskAttachmentList> ListAsync(AppraisalActor actor, long taskId, bool history, CancellationToken ct)
    {
        var task = await RequireTaskAsync(actor, taskId, tracking: false, ct);
        var editableCycle = await CycleOpenAsync(task, ct);
        var files = await (from file in TaskAttachmentPolicy.Listed(ForTask(taskId), history).AsNoTracking()
                          join user in db.Users on file.UploadedBy equals user.Id
                          join employee in db.Employees on user.EmployeeId equals employee.Id into employees
                          from employee in employees.DefaultIfEmpty()
                          orderby file.Kind, file.Version descending, file.Id
                          select new { File = file, Name = employee == null || employee.CompanyId != task.CompanyId ? null : employee.FullName }).ToListAsync(ct);
        return new(Limits, await LatestVersionAsync(taskId, ct), files.Count(x => x.File.SupersededAt == null),
            editableCycle && TaskAttachmentPolicy.CanUpload(actor, task, TaskAttachmentPolicy.Material),
            editableCycle && TaskAttachmentPolicy.CanUpload(actor, task, TaskAttachmentPolicy.Submission),
            files.Select(x =>
            {
                var f = x.File;
                var type = Describe(f);
                return new TaskAttachmentItem(f.Id.ToString(CultureInfo.InvariantCulture), f.Kind, f.Version, f.OriginalName,
                    f.SizeBytes, f.MimeType, type.Category, f.ScanStatus == "clean" ? type.Preview : null, f.ScanStatus,
                    x.Name, f.CreatedAt, f.SupersededAt.HasValue, editableCycle && TaskAttachmentPolicy.CanRemove(actor, task, f));
            }).ToList());
    }

    private static TaskAttachmentType Describe(TaskAttachment file)
    {
        var preview = file.MimeType switch
        {
            "application/pdf" => "pdf",
            "image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/avif" => "image",
            "audio/mp4" or "audio/mpeg" or "audio/wav" or "audio/flac" or "audio/ogg" => "audio",
            "video/mp4" or "video/webm" => "video",
            "text/plain" or "text/csv" => "text",
            _ => null
        };
        var category = preview switch
        {
            "audio" or "video" => "media",
            "pdf" or "image" => preview,
            "text" => file.MimeType == "text/csv" ? "spreadsheet" : "document",
            _ => TaskAttachmentPolicy.Inspect(file.OriginalName, []).Category
        };
        return new(file.MimeType, category, preview);
    }

    public async Task UploadAsync(AppraisalActor actor, long taskId, string? kind, Guid uploadId,
        IReadOnlyList<IFormFile> files, int? replaceVersion, CancellationToken ct)
    {
        if (kind is not (TaskAttachmentPolicy.Material or TaskAttachmentPolicy.Submission) || uploadId == Guid.Empty
            || (replaceVersion.HasValue && (replaceVersion < 0 || kind != TaskAttachmentPolicy.Submission)))
            throw new TaskAttachmentException("validation", "Check the attachment type and upload request.");
        var task = await RequireTaskAsync(actor, taskId, tracking: false, ct);
        if (!TaskAttachmentPolicy.CanUpload(actor, task, kind)) throw new UnauthorizedAccessException();
        if (!await CycleOpenAsync(task, ct)) throw new TaskAttachmentException("conflict", "This appraisal cycle is closed.");

        var alreadySaved = await ForTask(taskId).AnyAsync(x => x.UploadedBy == actor.UserId && x.UploadId == uploadId, ct);
        if (alreadySaved) return;
        TaskAttachmentPolicy.ValidateBatch(files.Select(x => x.Length), Limits);
        var denied = TaskAttachmentPolicy.DeniedExtensions(config);
        foreach (var file in files) TaskAttachmentPolicy.ValidateName(file.FileName, denied);
        var visible = TaskAttachmentPolicy.Listed(ForTask(taskId), history: false);
        var existingCount = await visible.CountAsync(x => !replaceVersion.HasValue || x.Kind != TaskAttachmentPolicy.Submission, ct);
        TaskAttachmentPolicy.ValidateCount(existingCount, files.Count, Limits);
        if (string.IsNullOrWhiteSpace(config["Recruitment:Files:ScannerPath"]))
            throw new TaskAttachmentException("scanner", "The attachment scanner is unavailable. Try again later.");

        var prepared = new List<Prepared>(files.Count);
        foreach (var file in files) prepared.Add(await ScanAsync(file, ct));
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var currentActor = await authorization.DemandAsync(actor.Access.RouteSlug, ct);
            var currentTask = await RequireTaskAsync(currentActor, taskId, tracking: true, ct);
            if (!TaskAttachmentPolicy.CanUpload(currentActor, currentTask, kind)) throw new UnauthorizedAccessException();
            if (!await CycleOpenAsync(currentTask, ct)) throw new TaskAttachmentException("conflict", "This appraisal cycle is closed.");
            if (await ForTask(taskId).AnyAsync(x => x.UploadedBy == currentActor.UserId && x.UploadId == uploadId, ct)) return;

            var active = TaskAttachmentPolicy.Listed(ForTask(taskId), history: false);
            var remaining = await active.CountAsync(x => !replaceVersion.HasValue || x.Kind != TaskAttachmentPolicy.Submission, ct);
            TaskAttachmentPolicy.ValidateCount(remaining, prepared.Count, Limits);
            var latest = kind == TaskAttachmentPolicy.Submission ? await LatestVersionAsync(taskId, ct) : 0;
            if (replaceVersion.HasValue && replaceVersion.Value != latest)
                throw new TaskAttachmentException("conflict", "The submission changed. Refresh the files before replacing it.");
            var now = DateTimeOffset.UtcNow;
            var version = replaceVersion.HasValue ? checked(latest + 1) : Math.Max(1, latest);
            if (replaceVersion.HasValue)
                TaskAttachmentPolicy.Supersede(await active.Where(x => x.Kind == TaskAttachmentPolicy.Submission).ToListAsync(ct), now);

            currentTask.ChangedAt = now;
            for (var i = 0; i < prepared.Count; i++)
            {
                var file = prepared[i];
                var key = Guid.NewGuid();
                db.Add(new TaskAttachmentContent { StorageKey = key, Data = file.Data });
                db.Add(new TaskAttachment
                {
                    TaskId = taskId, UploadedBy = currentActor.UserId, Kind = kind, Version = version,
                    OriginalName = file.Name, StorageKey = key, MimeType = file.Type.MimeType, SizeBytes = file.Data.LongLength,
                    Checksum = file.Checksum, ScanStatus = "clean", CreatedAt = now, UploadId = uploadId, Position = i
                });
            }
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        });
    }

    public async Task RemoveAsync(AppraisalActor actor, long taskId, long fileId, CancellationToken ct)
    {
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var currentActor = await authorization.DemandAsync(actor.Access.RouteSlug, ct);
            var task = await RequireTaskAsync(currentActor, taskId, tracking: true, ct);
            var file = await ForTask(taskId).SingleOrDefaultAsync(x => x.Id == fileId, ct) ?? throw new UnauthorizedAccessException();
            if (!TaskAttachmentPolicy.CanRemove(currentActor, task, file)) throw new UnauthorizedAccessException();
            if (!await CycleOpenAsync(task, ct)) throw new TaskAttachmentException("conflict", "This appraisal cycle is closed.");
            file.DeletedAt = task.ChangedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        });
    }

    public async Task<TaskAttachmentDownload?> DownloadAsync(AppraisalActor actor, long fileId, CancellationToken ct)
    {
        var file = await db.Set<TaskAttachment>().AsNoTracking().Where(x => x.Id == fileId
            && x.DeletedAt == null && x.ScanStatus == "clean")
            .Select(x => new { x.TaskId, x.StorageKey, x.OriginalName, x.Checksum }).SingleOrDefaultAsync(ct);
        if (file == null) return null;
        await RequireTaskAsync(actor, file.TaskId, tracking: false, ct);
        // Check current metadata again in the content query so a previously issued link
        // cannot retrieve a removed file or a file whose scan status has changed.
        var bytes = await (from content in db.Set<TaskAttachmentContent>().AsNoTracking()
                           join metadata in db.Set<TaskAttachment>().AsNoTracking() on content.StorageKey equals metadata.StorageKey
                           where metadata.Id == fileId && metadata.StorageKey == file.StorageKey
                               && metadata.DeletedAt == null && metadata.ScanStatus == "clean"
                           select content.Data).SingleOrDefaultAsync(ct);
        if (bytes == null || !string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), file.Checksum, StringComparison.Ordinal))
            return null;
        return new(file.OriginalName, bytes);
    }

    private async Task<Prepared> ScanAsync(IFormFile file, CancellationToken ct)
    {
        var name = TaskAttachmentPolicy.SafeFileName(file.FileName);
        var path = Path.Combine(Path.GetTempPath(), "hrms-task-scan-" + Guid.NewGuid().ToString("N"));
        var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            await using (var stream = new FileStream(path, options))
                await file.CopyToAsync(stream, ct);
            var data = await File.ReadAllBytesAsync(path, ct);
            if (data.LongLength != file.Length) throw new TaskAttachmentException("validation", "The file could not be read in full.");
            var type = TaskAttachmentPolicy.Inspect(name, data);
            if (!await scanner.IsCleanAsync(path, ct))
                throw new TaskAttachmentException("blocked", "The attachment did not pass the virus scan.");
            return new(name, data, type, Convert.ToHexString(SHA256.HashData(data)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Task attachment scanning or staging failed ({ErrorType}).", ex.GetType().Name);
            throw new TaskAttachmentException("scanner", "The attachment could not be scanned. Try again later.");
        }
        finally
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("A private task attachment staging file could not be removed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }
}
