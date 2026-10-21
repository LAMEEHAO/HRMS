using System.Text;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class CareerSlugHelper
{
    private static readonly Regex SlugCleanerRegex = new(@"[^a-z0-9\-]+", RegexOptions.Compiled);
    private static readonly Regex MultipleHyphensRegex = new(@"-+", RegexOptions.Compiled);

    public static string ToSlug(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";

        var lower = text.Trim().ToLowerInvariant();
        var sb = new StringBuilder(lower.Length);
        foreach (var c in lower)
        {
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
            {
                sb.Append(c);
            }
            else if (c == ' ' || c == '_' || c == '/' || c == '\\' || c == '.' || c == ':')
            {
                sb.Append('-');
            }
            else if (c == '-')
            {
                sb.Append('-');
            }
        }

        var cleaned = SlugCleanerRegex.Replace(sb.ToString(), "-");
        var result = MultipleHyphensRegex.Replace(cleaned, "-").Trim('-');
        return result;
    }

    public static string GenerateJobSlug(string title, string vacancyCode)
    {
        var titleSlug = ToSlug(title);
        var codeSlug = ToSlug(vacancyCode);
        if (string.IsNullOrEmpty(titleSlug)) return string.IsNullOrEmpty(codeSlug) ? "job" : codeSlug;
        if (string.IsNullOrEmpty(codeSlug)) return titleSlug;
        return $"{titleSlug}-{codeSlug}";
    }

    public static async Task<string> GenerateJobSlugAsync(HrmsDbContext db, long companyId, string title, string vacancyCode, long vacancyId, CancellationToken ct = default)
    {
        var baseSlug = GenerateJobSlug(title, vacancyCode);
        if (string.IsNullOrWhiteSpace(baseSlug)) baseSlug = "job";

        var candidate = baseSlug;
        var counter = 1;

        while (await db.Set<JobVacancy>().AnyAsync(v => v.CompanyId == companyId && v.PublicSlug == candidate && v.Id != vacancyId && v.DeletedAt == null, ct))
        {
            counter++;
            candidate = $"{baseSlug}-{counter}";
        }

        return candidate;
    }

    public static bool IsValidSlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > 150) return false;
        return Regex.IsMatch(slug, @"^[a-z0-9]+(?:-[a-z0-9]+)*$");
    }

    public static bool IsValidHexColour(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return false;
        return Regex.IsMatch(hex.Trim(), @"^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$");
    }
}
