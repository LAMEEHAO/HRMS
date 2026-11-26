using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(TaskAttachmentPolicy.MaxRequestBytes)]
[RequestFormLimits(MultipartBodyLengthLimit = TaskAttachmentPolicy.MaxRequestBytes, ValueCountLimit = 128)]
public sealed class TaskFilesModel(AppraisalAuthorization authorization, TaskAttachmentService files,
    TaskAttachmentLinks links, IConfiguration config) : PageModel
{
    private string Section => RouteData.Values["section"]?.ToString() ?? "";
    private object Error(string code, string message) => new { code, message = Loc.T(message) };

    private async Task<IActionResult> WithAccessAsync(bool write, Func<AppraisalActor, Task<IActionResult>> action, CancellationToken ct)
    {
        try
        {
            if (!AppraisalTaskService.IsCalendar(Section) && Section != TaskAttachmentPolicy.HrSlug) return NotFound();
            var actor = await authorization.DemandAsync(Section, ct);
            if (write && (!config.GetValue<bool>("KpiAppraisal:Enabled") || !actor.Access.CanEdit
                || Section == TaskAttachmentPolicy.HrSlug)) return Forbid();
            if (!await files.ReadyAsync(ct))
                return StatusCode(503, Error("setup", "Task attachments are not installed yet."));
            if (!ModelState.IsValid) return BadRequest(Error("validation", "Check the attachment request."));
            return await action(actor);
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (TaskAttachmentException ex)
        {
            var status = ex.Code switch { "scanner" => 503, "conflict" => 409, "blocked" => 422, _ => 400 };
            return StatusCode(status, Error(ex.Code, ex.Message));
        }
        catch (DbUpdateConcurrencyException)
        {
            return StatusCode(409, Error("conflict", "The task changed. Refresh its attachments before trying again."));
        }
    }

    public Task<IActionResult> OnGetAsync(long taskId, bool history, CancellationToken ct) =>
        WithAccessAsync(false, actor => ListAsync(actor, taskId, history, ct), ct);

    public Task<IActionResult> OnPostUploadAsync(long taskId, string? kind, Guid uploadId, List<IFormFile> attachments, CancellationToken ct) =>
        SaveAsync(taskId, kind, uploadId, attachments, null, ct);

    public Task<IActionResult> OnPostReplaceAsync(long taskId, int? expectedVersion, Guid uploadId, List<IFormFile> attachments, CancellationToken ct) =>
        expectedVersion.HasValue
            ? SaveAsync(taskId, TaskAttachmentPolicy.Submission, uploadId, attachments, expectedVersion, ct)
            : Task.FromResult<IActionResult>(BadRequest(Error("validation", "A submission version is required.")));

    public Task<IActionResult> OnPostRemoveAsync(long taskId, long fileId, CancellationToken ct) =>
        WithAccessAsync(true, async actor =>
        {
            await files.RemoveAsync(actor, taskId, fileId, ct);
            return new NoContentResult();
        }, ct);

    public Task<IActionResult> OnGetDownloadAsync(string? token, CancellationToken ct) =>
        WithAccessAsync(false, async actor =>
        {
            if (links.Read(actor, token) is not long id) return NotFound();
            var download = await files.DownloadAsync(actor, id, ct);
            if (download == null) return NotFound();
            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            return File(download.Data, "application/octet-stream", download.Name);
        }, ct);

    private Task<IActionResult> SaveAsync(long taskId, string? kind, Guid uploadId, List<IFormFile> attachments,
        int? replaceVersion, CancellationToken ct) => WithAccessAsync(true, async actor =>
    {
        await files.UploadAsync(actor, taskId, kind, uploadId, attachments, replaceVersion, ct);
        return await ListAsync(actor, taskId, history: false, ct);
    }, ct);

    private async Task<IActionResult> ListAsync(AppraisalActor actor, long taskId, bool history, CancellationToken ct)
    {
        var list = await files.ListAsync(actor, taskId, history, ct);
        var enabled = config.GetValue<bool>("KpiAppraisal:Enabled");
        return new JsonResult(new
        {
            list.Limits,
            list.SubmissionVersion,
            list.ActiveCount,
            CanUploadMaterials = enabled && list.CanUploadMaterials,
            CanUploadSubmission = enabled && list.CanUploadSubmission,
            files = list.Files.Select(file => new
            {
                file.Id, file.Kind, file.Version, file.Name, file.SizeBytes, file.MimeType,
                file.Category, file.Preview, file.Status, file.UploadedByName, file.CreatedAt, file.Historical,
                CanRemove = enabled && file.CanRemove,
                DownloadUrl = file.Status == "clean" && long.TryParse(file.Id, out var id)
                    ? Url.Page("/Dashboard/TaskFiles", "Download", new { roleDashboard = RouteData.Values["roleDashboard"], section = Section, token = links.Issue(actor, id) })
                    : null
            })
        });
    }
}
