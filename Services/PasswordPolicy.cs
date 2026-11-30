using System.Text.RegularExpressions;

namespace HrmsLogin.Services;

/// <summary>
/// The HRMS password rule, shared by password change and reset flows.
/// </summary>
public static partial class PasswordPolicy
{
    public const string Pattern = @"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9]).{12,}$";
    public const string Message = "Use at least 12 characters with uppercase, lowercase, number and symbol.";

    [GeneratedRegex(Pattern)] private static partial Regex Rule();

    public static bool IsStrong(string? password) => !string.IsNullOrEmpty(password) && Rule().IsMatch(password);
}
