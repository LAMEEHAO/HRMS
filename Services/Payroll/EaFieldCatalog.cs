using System.Globalization;
using HrmsLogin.Models;

namespace HrmsLogin.Services;

public enum EaFieldKind
{
    Text,
    Amount,
    Int,
    Date,
}

/// <summary>One box on the EA form: how to read it, write it and validate it.</summary>
public sealed class EaFieldDef
{
    public required string Key { get; init; }
    public required string Label { get; init; }

    /// <summary>A, B, C, D, E, F or X (employer block).</summary>
    public required string Section { get; init; }

    public EaFieldKind Kind { get; init; }

    /// <summary>Identity / statutory number: stored encrypted, masked unless the viewer has sensitive access.</summary>
    public bool Sensitive { get; init; }

    public int MaxLength { get; init; } = 200;
    public required Func<EaStatement, PersonalDataProtector, string> Get { get; init; }
    public required Action<EaStatement, PersonalDataProtector, string> Set { get; init; }
}

public static class EaFieldCatalog
{
    public static readonly IReadOnlyList<(string Code, string Title)> Sections = new[]
    {
        ("A", "A. Particulars of employee"),
        ("B", "B. Employment income, benefits and living accommodation"),
        ("C", "C. Pension and others"),
        ("D", "D. Total deduction"),
        ("E", "E. Contributions paid by employee to approved provident / pension fund and SOCSO"),
        ("F", "F. Total tax exempt allowances / perquisites / gifts / benefits"),
        ("X", "Employer and officer"),
    };

    public static readonly IReadOnlyList<EaFieldDef> All = Build();

    public static readonly IReadOnlyDictionary<string, EaFieldDef> ByKey = All.ToDictionary(
        f => f.Key,
        StringComparer.Ordinal
    );

    // ------------------------------------------------------------------
    // Reading and normalising values
    // ------------------------------------------------------------------

    public static string FormatAmount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Checks a typed value and returns it in the canonical text form stored in the snapshot.</summary>
    public static bool TryNormalize(EaFieldDef def, string? raw, out string normalized, out string error)
    {
        normalized = string.Empty;
        error = string.Empty;
        var text = (raw ?? string.Empty).Trim();

        switch (def.Kind)
        {
            case EaFieldKind.Amount:
            {
                if (text.Length == 0)
                {
                    normalized = FormatAmount(0m);
                    return true;
                }

                var cleaned = text.Replace("RM", "", StringComparison.OrdinalIgnoreCase).Replace(",", "").Replace(" ", "");
                if (!decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount))
                {
                    error = "Enter a valid amount, for example 12500.00.";
                    return false;
                }

                if (amount < 0)
                {
                    error = "Amount cannot be negative.";
                    return false;
                }

                if (amount > 999_999_999.99m)
                {
                    error = "Amount is too large.";
                    return false;
                }

                normalized = FormatAmount(Math.Round(amount, 2, MidpointRounding.AwayFromZero));
                return true;
            }
            case EaFieldKind.Int:
            {
                if (text.Length == 0)
                {
                    normalized = "0";
                    return true;
                }

                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > 30)
                {
                    error = "Enter a whole number from 0 to 30.";
                    return false;
                }

                normalized = number.ToString(CultureInfo.InvariantCulture);
                return true;
            }
            case EaFieldKind.Date:
            {
                if (text.Length == 0)
                    return true;
                if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    error = "Enter a date as yyyy-MM-dd.";
                    return false;
                }

                normalized = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return true;
            }
            default:
                if (text.Length > def.MaxLength)
                {
                    error = $"Keep this to {def.MaxLength} characters or fewer.";
                    return false;
                }

                normalized = text;
                return true;
        }
    }

    // ------------------------------------------------------------------
    // Catalog
    // ------------------------------------------------------------------

    private static List<EaFieldDef> Build() =>
        new()
        {
            // A. Particulars of employee
            Text("EmployeeName", "Full name of employee / pensioner", "A", s => s.EmployeeName, (s, v) => s.EmployeeName = v ?? ""),
            Text("JobDesignation", "Job designation", "A", s => s.JobDesignation, (s, v) => s.JobDesignation = v),
            Text("StaffNo", "Staff no. / payroll no.", "A", s => s.StaffNo, (s, v) => s.StaffNo = v),
            Secret("IcNo", "New I.C. no.", "A", s => s.EncIcNo, (s, v) => s.EncIcNo = v),
            Secret("PassportNo", "Passport no.", "A", s => s.EncPassportNo, (s, v) => s.EncPassportNo = v),
            Secret("EpfNo", "EPF no.", "A", s => s.EncEpfNo, (s, v) => s.EncEpfNo = v),
            Secret("SocsoNo", "SOCSO no.", "A", s => s.EncSocsoNo, (s, v) => s.EncSocsoNo = v),
            Secret("EmployeeTin", "Employee's tax identification no. (TIN)", "A", s => s.EncEmployeeTin, (s, v) => s.EncEmployeeTin = v),
            Int("ChildrenQualified", "Number of children qualified for tax relief", "A", s => s.ChildrenQualified, (s, v) => s.ChildrenQualified = v),
            Date("EmploymentStart", "Date of commencement (if employed less than a year)", "A", s => s.EmploymentStart, (s, v) => s.EmploymentStart = v),
            Date("EmploymentEnd", "Date of cessation (if employed less than a year)", "A", s => s.EmploymentEnd, (s, v) => s.EmploymentEnd = v),

            // B. Employment income
            Amount("B1aSalary", "B1(a) Gross salary, wages or leave pay (including overtime pay)", "B", s => s.B1aSalary, (s, v) => s.B1aSalary = v),
            Amount("B1bBonus", "B1(b) Fees (including director fees), commission or bonus", "B", s => s.B1bBonus, (s, v) => s.B1bBonus = v),
            Amount("B1cAllowances", "B1(c) Gross tips, perquisites, awards / rewards or other allowances", "B", s => s.B1cAllowances, (s, v) => s.B1cAllowances = v),
            Text("B1cDetails", "B1(c) Details of payment", "B", s => s.B1cDetails, (s, v) => s.B1cDetails = v, 1000),
            Amount("B1dTaxBorne", "B1(d) Income tax borne by the employer", "B", s => s.B1dTaxBorne, (s, v) => s.B1dTaxBorne = v),
            Amount("B1eEsos", "B1(e) Employee Share Option Scheme (ESOS) benefit", "B", s => s.B1eEsos, (s, v) => s.B1eEsos = v),
            Amount("B1fGratuity", "B1(f) Gratuity", "B", s => s.B1fGratuity, (s, v) => s.B1fGratuity = v),
            Text("B1fPeriod", "B1(f) Gratuity period (from - to)", "B", s => s.B1fPeriod, (s, v) => s.B1fPeriod = v),
            Amount("B2Arrears", "B2 Arrears and others for preceding years paid in the current year", "B", s => s.B2Arrears, (s, v) => s.B2Arrears = v),
            Text("B2Type", "B2 Type of income", "B", s => s.B2Type, (s, v) => s.B2Type = v, 500),
            Amount("B3BenefitsInKind", "B3 Benefits in kind", "B", s => s.B3BenefitsInKind, (s, v) => s.B3BenefitsInKind = v),
            Text("B3Details", "B3 Benefits in kind (specify)", "B", s => s.B3Details, (s, v) => s.B3Details = v, 1000),
            Amount("B4Accommodation", "B4 Value of living accommodation provided", "B", s => s.B4Accommodation, (s, v) => s.B4Accommodation = v),
            Text("B4Address", "B4 Address of accommodation", "B", s => s.B4Address, (s, v) => s.B4Address = v, 500),
            Amount("B5Refund", "B5 Refund from unapproved provident / pension fund", "B", s => s.B5Refund, (s, v) => s.B5Refund = v),
            Amount("B6Compensation", "B6 Compensation for loss of employment", "B", s => s.B6Compensation, (s, v) => s.B6Compensation = v),

            // C. Pension and others
            Amount("C1Pension", "C1 Pension", "C", s => s.C1Pension, (s, v) => s.C1Pension = v),
            Amount("C2Annuities", "C2 Annuities or other periodical payments", "C", s => s.C2Annuities, (s, v) => s.C2Annuities = v),

            // D. Total deduction
            Amount("D1Mtd", "D1 Monthly tax deductions (MTD) remitted to LHDNM", "D", s => s.D1Mtd, (s, v) => s.D1Mtd = v),
            Amount("D2Cp38", "D2 CP38 deductions remitted to LHDNM", "D", s => s.D2Cp38, (s, v) => s.D2Cp38 = v),
            Amount("D3Zakat", "D3 Zakat paid via salary deduction", "D", s => s.D3Zakat, (s, v) => s.D3Zakat = v),
            Amount("D4Donations", "D4 Approved donations / gifts / contributions via salary deduction", "D", s => s.D4Donations, (s, v) => s.D4Donations = v),
            Amount("D5aTp1Relief", "D5(a) Total claim for relief via Form TP1", "D", s => s.D5aTp1Relief, (s, v) => s.D5aTp1Relief = v),
            Amount("D5bTp1Zakat", "D5(b) Zakat other than via monthly salary deduction (TP1)", "D", s => s.D5bTp1Zakat, (s, v) => s.D5bTp1Zakat = v),
            Amount("D6ChildRelief", "D6 Total qualifying child relief", "D", s => s.D6ChildRelief, (s, v) => s.D6ChildRelief = v),

            // E. Contributions
            Text("E1FundName", "E1 Name of provident fund", "E", s => s.E1FundName, (s, v) => s.E1FundName = v),
            Amount("E1Epf", "E1 Compulsory contribution paid (employee's share)", "E", s => s.E1Epf, (s, v) => s.E1Epf = v),
            Amount("E2Socso", "E2 SOCSO compulsory contribution paid (employee's share)", "E", s => s.E2Socso, (s, v) => s.E2Socso = v),

            // F. Tax exempt
            Amount("FExempt", "F Total tax exempt allowances / perquisites / gifts / benefits", "F", s => s.FExempt, (s, v) => s.FExempt = v),

            // Employer
            Text("EmployerName", "Name of employer", "X", s => s.EmployerName, (s, v) => s.EmployerName = v ?? ""),
            Text("EmployerAddress", "Address of employer", "X", s => s.EmployerAddress, (s, v) => s.EmployerAddress = v, 500),
            Text("EmployerPhone", "Employer's telephone no.", "X", s => s.EmployerPhone, (s, v) => s.EmployerPhone = v, 60),
            Text("EmployerTin", "Employer's TIN", "X", s => s.EmployerTin, (s, v) => s.EmployerTin = v, 60),
            Text("EmployerENo", "Employer's E number", "X", s => s.EmployerENo, (s, v) => s.EmployerENo = v, 60),
            Text("OfficerName", "Name of officer", "X", s => s.OfficerName, (s, v) => s.OfficerName = v),
            Text("OfficerDesignation", "Designation of officer", "X", s => s.OfficerDesignation, (s, v) => s.OfficerDesignation = v),
            Text("LhdnBranch", "LHDNM state / branch", "X", s => s.LhdnBranch, (s, v) => s.LhdnBranch = v, 100),
        };

    private static EaFieldDef Text(
        string key,
        string label,
        string section,
        Func<EaStatement, string?> get,
        Action<EaStatement, string?> set,
        int maxLength = 200
    ) =>
        new()
        {
            Key = key,
            Label = label,
            Section = section,
            Kind = EaFieldKind.Text,
            MaxLength = maxLength,
            Get = (s, _) => get(s) ?? string.Empty,
            Set = (s, _, v) => set(s, string.IsNullOrWhiteSpace(v) ? null : v.Trim()),
        };

    private static EaFieldDef Secret(
        string key,
        string label,
        string section,
        Func<EaStatement, byte[]?> get,
        Action<EaStatement, byte[]?> set
    ) =>
        new()
        {
            Key = key,
            Label = label,
            Section = section,
            Kind = EaFieldKind.Text,
            Sensitive = true,
            MaxLength = 60,
            Get = (s, p) => Decrypt(p, get(s)),
            Set = (s, p, v) => set(s, p.Encrypt(v)),
        };

    private static EaFieldDef Amount(
        string key,
        string label,
        string section,
        Func<EaStatement, decimal> get,
        Action<EaStatement, decimal> set
    ) =>
        new()
        {
            Key = key,
            Label = label,
            Section = section,
            Kind = EaFieldKind.Amount,
            Get = (s, _) => FormatAmount(get(s)),
            Set = (s, _, v) =>
                set(
                    s,
                    decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
                        ? Math.Round(amount, 2, MidpointRounding.AwayFromZero)
                        : 0m
                ),
        };

    private static EaFieldDef Int(
        string key,
        string label,
        string section,
        Func<EaStatement, int> get,
        Action<EaStatement, int> set
    ) =>
        new()
        {
            Key = key,
            Label = label,
            Section = section,
            Kind = EaFieldKind.Int,
            Get = (s, _) => get(s).ToString(CultureInfo.InvariantCulture),
            Set = (s, _, v) => set(s, int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0),
        };

    private static EaFieldDef Date(
        string key,
        string label,
        string section,
        Func<EaStatement, DateOnly?> get,
        Action<EaStatement, DateOnly?> set
    ) =>
        new()
        {
            Key = key,
            Label = label,
            Section = section,
            Kind = EaFieldKind.Date,
            Get = (s, _) => get(s)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            Set = (s, _, v) =>
                set(
                    s,
                    DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                        ? d
                        : null
                ),
        };

    private static string Decrypt(PersonalDataProtector protector, byte[]? cipher)
    {
        if (cipher is not { Length: > 0 })
            return string.Empty;
        var plain = protector.DecryptForAuthorizedView(cipher);
        // The protector returns a sentence when the key is missing; treat that as "no value".
        return plain.StartsWith("Protected value unavailable", StringComparison.Ordinal) ? string.Empty : plain;
    }
}
