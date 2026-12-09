using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace HrmsLogin.Services;

/// <summary>
/// Single source of truth for normalizing and validating employee/candidate personal,
/// contact, bank, and Malaysian statutory fields across creation, profile, directory,
/// recruitment, and Excel bulk import workflows.
/// </summary>
public static partial class EmployeeFieldValidation
{
    private static readonly EmailAddressAttribute EmailRule = new();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespacePattern();

    [GeneratedRegex(@"^[A-Z][A-Z\s'.\/@-]{1,199}$")]
    private static partial Regex PersonNamePattern();

    [GeneratedRegex(@"^\d{6}-?\d{2}-?\d{4}$")]
    private static partial Regex MalaysianNricPattern();

    [GeneratedRegex(@"^[A-Z0-9]{6,20}$")]
    private static partial Regex PassportPattern();

    [GeneratedRegex(@"^\d{7,9}$")]
    private static partial Regex EpfPattern();

    [GeneratedRegex(@"^[A-Z0-9]{8,15}$")]
    private static partial Regex ForeignSocsoPattern();

    [GeneratedRegex(@"^(IG|SG|OG)\d{10,12}$")]
    private static partial Regex IncomeTaxTinPattern();

    [GeneratedRegex(@"^[0-9 -]+$")]
    private static partial Regex BankAccountPattern();

    [GeneratedRegex(@"^\+?[0-9][0-9 \-()]{6,24}$")]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex MalaysiaPostcodePattern();

    [GeneratedRegex(@"^[A-Z0-9 -]{3,12}$")]
    private static partial Regex InternationalPostcodePattern();

    public static string? NormalizeUpper(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return MultiWhitespacePattern().Replace(value.Trim(), " ").ToUpperInvariant();
    }

    public static string? NormalizeEmail(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    public static string? NormalizeCompactUpper(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var compact = new string(value.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return string.IsNullOrEmpty(compact) ? null : compact.ToUpperInvariant();
    }

    public static string? NormalizeNric(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var compact = new string(value.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (compact.Length == 12 && compact.All(char.IsAsciiDigit))
            return $"{compact[..6]}-{compact[6..8]}-{compact[8..]}";
        return value.Trim().ToUpperInvariant();
    }

    public static string? NormalizePassport(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var stripped = new string(value.Where(c => !char.IsWhiteSpace(c)).ToArray());
        return string.IsNullOrEmpty(stripped) ? null : stripped.ToUpperInvariant();
    }

    public static string? NormalizeDependantIdentity(string? value, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return IsValidMalaysianNric(value, today) ? NormalizeNric(value) : NormalizePassport(value);
    }

    public static string? NormalizeEpf(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var compact = new string(value.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return string.IsNullOrEmpty(compact) ? null : compact.ToUpperInvariant();
    }

    public static string? NormalizeSocso(string? value, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return IsValidMalaysianNric(value, today) ? NormalizeNric(value) : NormalizeCompactUpper(value);
    }

    public static string? NormalizeIncomeTaxTin(string? value) => NormalizeCompactUpper(value);

    public static string? NormalizePhone(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : MultiWhitespacePattern().Replace(value.Trim(), " ");

    public static bool IsValidPersonName(string? value)
    {
        var normalized = NormalizeUpper(value);
        return normalized is not null && PersonNamePattern().IsMatch(normalized);
    }

    public static bool IsValidMalaysianNric(string? value, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        return MalaysianNricPattern().IsMatch(trimmed)
            && MalaysianNricParser.TryParseDateOfBirth(trimmed, today, out _);
    }

    public static bool IsValidPassport(string? value)
    {
        var normalized = NormalizePassport(value);
        return normalized is not null && PassportPattern().IsMatch(normalized);
    }

    public static bool IsValidDependantIdentity(string? value, DateOnly today) =>
        IsValidMalaysianNric(value, today) || IsValidPassport(value);

    public static bool IsValidEpf(string? value)
    {
        var normalized = NormalizeEpf(value);
        return normalized is not null && EpfPattern().IsMatch(normalized);
    }

    public static bool IsValidSocso(string? value, DateOnly today)
    {
        if (IsValidMalaysianNric(value, today)) return true;
        var compact = NormalizeCompactUpper(value);
        return compact is not null && ForeignSocsoPattern().IsMatch(compact);
    }

    public static bool IsValidIncomeTaxTin(string? value)
    {
        var compact = NormalizeIncomeTaxTin(value);
        return compact is not null && IncomeTaxTinPattern().IsMatch(compact);
    }

    public static bool IsValidBankAccount(string? value, out string digits)
    {
        digits = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (trimmed.Length > 60 || !BankAccountPattern().IsMatch(trimmed)) return false;
        digits = string.Concat(trimmed.Where(char.IsDigit));
        return digits.Length is >= 8 and <= 20;
    }

    public static bool IsValidPhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (!PhonePattern().IsMatch(trimmed)) return false;
        var digits = trimmed.Count(char.IsDigit);
        return digits is >= 8 and <= 15;
    }

    public static bool IsValidPostcode(string? value, string? country)
    {
        var normalized = NormalizeUpper(value);
        if (normalized is null) return false;
        var c = NormalizeUpper(country);
        if (c is null or "MALAYSIA" or "MY")
            return MalaysiaPostcodePattern().IsMatch(normalized);
        return InternationalPostcodePattern().IsMatch(normalized);
    }

    public static bool IsValidEmail(string? value)
    {
        var normalized = NormalizeEmail(value);
        return normalized is not null && normalized.Length <= 320 && EmailRule.IsValid(normalized);
    }
}
