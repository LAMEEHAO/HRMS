namespace HrmsLogin.Services;

internal static class LeaveAttachments
{
    public static string? Resolve(IWebHostEnvironment env, long companyId, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        var name = Path.GetFileName(relative);
        if (ClaimReceipts.ContentType(name) == "application/octet-stream" || !Guid.TryParse(Path.GetFileNameWithoutExtension(name), out _))
            return null;
        if (relative.Equals($"/uploads/leave/{name}", StringComparison.Ordinal) && env.WebRootPath != null)
            return Path.Combine(env.WebRootPath, "uploads", "leave", name);
        return relative.Equals($"leave/{companyId}/{name}", StringComparison.Ordinal)
            ? ClaimReceipts.Resolve(env, relative) : null;
    }
}
