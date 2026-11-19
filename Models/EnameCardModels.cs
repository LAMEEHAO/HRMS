using System.Text;

namespace HrmsLogin.Models;

/// <summary>
/// Predefined executive corporate color palette for E-Name Cards.
/// Currently defaults to Deep Slate / Navy & Tangerine for all companies per user preference.
/// </summary>
public static class CompanyCardThemes
{
    public const string DefaultDark = "#0f172a";
    public const string DefaultDarkShade = "#090e1a";
    public const string DefaultAccent = "#ea580c";
    public const string DefaultAccentDark = "#c2410c";
    public const string DefaultClass = "ename-theme-default";

    public static string ResolveClass(long companyId) => DefaultClass;

    public static (string Dark, string Accent) Resolve(long companyId) => (DefaultDark, DefaultAccent);
}

/// <summary>
/// View model containing all data required to render the digital E-Name Card and generate its scannable vCard contact file.
/// </summary>
public sealed record EnameCardView(
    string FullName,
    string JobTitle,
    string Department,
    string EmployeeNo,
    string CompanyName,
    string? CompanyRegNo,
    string? CompanyLogoUrl,
    string? CompanyWebsite,
    string? WorkEmail,
    string? MobilePhone,
    string? OfficeAddress,
    string ThemeDark,
    string ThemeAccent,
    string VCardText,
    string ThemeClass = CompanyCardThemes.DefaultClass,
    string? QrCodeDataUrl = null)
{
    public static string BuildVCard(
        string fullName,
        string jobTitle,
        string department,
        string companyName,
        string? email,
        string? phone,
        string? address,
        string? website)
    {
        var nameParts = fullName.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var firstName = nameParts.Length > 0 ? nameParts[0] : fullName;
        var lastName = nameParts.Length > 1 ? nameParts[1] : string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine("BEGIN:VCARD");
        sb.AppendLine("VERSION:3.0");
        sb.AppendLine($"FN:{fullName.Trim()}");
        sb.AppendLine($"N:{lastName};{firstName};;;");
        sb.AppendLine($"ORG:{companyName.Trim()};{department.Trim()}");
        sb.AppendLine($"TITLE:{jobTitle.Trim()}");
        if (!string.IsNullOrWhiteSpace(phone))
            sb.AppendLine($"TEL;TYPE=CELL,VOICE:{phone.Trim()}");
        if (!string.IsNullOrWhiteSpace(email))
            sb.AppendLine($"EMAIL;TYPE=WORK,INTERNET:{email.Trim()}");
        if (!string.IsNullOrWhiteSpace(address))
        {
            var cleanAddr = address.Replace(";", " ").Replace("\r", "").Replace("\n", ", ").Trim();
            sb.AppendLine($"ADR;TYPE=WORK:;;{cleanAddr};;;;");
        }
        if (!string.IsNullOrWhiteSpace(website))
            sb.AppendLine($"URL:{website.Trim()}");
        sb.AppendLine("END:VCARD");
        return sb.ToString();
    }
}
