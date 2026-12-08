using System.Globalization;

namespace HrmsLogin.Services;

/// <summary>Extracts birth dates from 12-digit Malaysian NRIC numbers (YYMMDD-PB-####).</summary>
public static class MalaysianNricParser
{
    private static readonly DateOnly EarliestBirthDate = new(1900, 1, 1);

    public static bool TryParseDateOfBirth(string? value, DateOnly today, out DateOnly dateOfBirth)
    {
        dateOfBirth = default;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var buffer = new char[12];
        var length = 0;
        foreach (var ch in value)
        {
            if (ch == '-' || char.IsWhiteSpace(ch))
                continue;
            if (!char.IsAsciiDigit(ch) || length >= 12)
                return false;
            buffer[length++] = ch;
        }

        if (length != 12)
            return false;

        var yy = int.Parse(buffer.AsSpan(0, 2), CultureInfo.InvariantCulture);
        var mm = int.Parse(buffer.AsSpan(2, 2), CultureInfo.InvariantCulture);
        var dd = int.Parse(buffer.AsSpan(4, 2), CultureInfo.InvariantCulture);
        if (mm is < 1 or > 12)
            return false;

        var preferredYear = yy <= (today.Year % 100) ? 2000 + yy : 1900 + yy;
        if (TryBuildDate(preferredYear, mm, dd, today, out dateOfBirth))
            return true;

        if (preferredYear >= 2000 && TryBuildDate(preferredYear - 100, mm, dd, today, out dateOfBirth))
            return true;

        return false;
    }

    public static int CalculateAge(DateOnly dateOfBirth, DateOnly today)
    {
        var age = today.Year - dateOfBirth.Year;
        if (today < dateOfBirth.AddYears(age))
            age--;
        return age;
    }

    private static bool TryBuildDate(int year, int month, int day, DateOnly today, out DateOnly date)
    {
        date = default;
        if (year < EarliestBirthDate.Year)
            return false;
        if (day < 1 || day > DateTime.DaysInMonth(year, month))
            return false;

        var candidate = new DateOnly(year, month, day);
        if (candidate > today || candidate < EarliestBirthDate)
            return false;

        date = candidate;
        return true;
    }
}
