using HrmsLogin.Services;

namespace HrmsLogin.Models;

public sealed record TaskFileDropzoneView(TaskAttachmentLimits Limits, string InputName = "attachments");
public sealed record TaskFilePanelView(string RoleDashboard, string Section, long TaskId, string Kind,
    TaskAttachmentLimits Limits, bool CanUpload, bool ReplaceSubmission = false, bool IncludeHistory = false);
