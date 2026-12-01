using System.Globalization;
using HrmsLogin.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsLogin.Services;

/// <summary>
/// Draws the EA form (Statement of Remuneration from Employment, C.P.8A) from a stored statement.
/// Forms that have not been confirmed are stamped DRAFT so they cannot be mistaken for the real thing.
/// </summary>
public static class EaStatementPdf
{
    private const string Line = "#7A7A7A";

    public static byte[] Render(EaStatement s, PersonalDataProtector protector)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var verified = s.Status is EaStatementStatus.Confirmed or EaStatementStatus.Issued or EaStatementStatus.Superseded;

        string V(string key) => EaFieldCatalog.ByKey[key].Get(s, protector);
        string Rm(string key) => Money(V(key));
        string Dash(string text) => string.IsNullOrWhiteSpace(text) ? "-" : text;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(26);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontFamily("Arial"));

                if (!verified)
                {
                    page.Background()
                        .AlignCenter()
                        .AlignMiddle()
                        .Rotate(-30)
                        .Text("DRAFT - NOT VERIFIED")
                        .FontSize(58)
                        .FontColor("#E6E6E6")
                        .Bold();
                }

                page.Content().Column(col =>
                {
                    col.Spacing(5);

                    // ---- Header ----
                    col.Item().Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("C.P.8A - Pin. 2024").FontSize(7);
                            c.Item().Text("Serial No.: " + s.SerialNo + (s.Version > 1 ? $" (v{s.Version})" : "")).Bold();
                            c.Item().Text("Employer's TIN: " + Dash(V("EmployerTin")));
                            c.Item().Text("Employer's E No.: " + Dash(V("EmployerENo")));
                        });
                        row.RelativeItem(2).AlignCenter().Column(c =>
                        {
                            c.Item().AlignCenter().Text("INCOME TAX - MALAYSIA").Bold().FontSize(9);
                            c.Item().AlignCenter().Text("STATEMENT OF REMUNERATION FROM EMPLOYMENT").Bold().FontSize(11);
                            c.Item().AlignCenter().Text($"FOR THE YEAR ENDED 31 DECEMBER {s.TaxYear}").Bold().FontSize(10);
                            c.Item().AlignCenter().Text("PRIVATE SECTOR - Employee's Statement of Remuneration (EA)").FontSize(8);
                        });
                        row.RelativeItem().AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text("Employee's TIN").FontSize(7);
                            c.Item().AlignRight().Text(Dash(V("EmployeeTin"))).Bold();
                            c.Item().AlignRight().Text("LHDNM State / Branch").FontSize(7);
                            c.Item().AlignRight().Text(Dash(V("LhdnBranch")));
                        });
                    });

                    // ---- A. Particulars of employee ----
                    col.Item().Element(c => Heading(c, "A", "PARTICULARS OF EMPLOYEE"));
                    col.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd =>
                        {
                            cd.RelativeColumn(3);
                            cd.RelativeColumn(4);
                            cd.RelativeColumn(3);
                            cd.RelativeColumn(4);
                        });
                        Pair(t, "1. Full name of employee", V("EmployeeName"));
                        Pair(t, "2. Job designation", V("JobDesignation"));
                        Pair(t, "3. Staff no. / payroll no.", V("StaffNo"));
                        Pair(t, "4. New I.C. no.", V("IcNo"));
                        Pair(t, "5. Passport no.", V("PassportNo"));
                        Pair(t, "6. EPF no.", V("EpfNo"));
                        Pair(t, "7. SOCSO no.", V("SocsoNo"));
                        Pair(t, "8. Children qualified for tax relief", V("ChildrenQualified"));
                        Pair(t, "9(a) Date of commencement", V("EmploymentStart"));
                        Pair(t, "9(b) Date of cessation", V("EmploymentEnd"));
                    });

                    // ---- B. Employment income ----
                    col.Item().Element(c => Heading(c, "B", "EMPLOYMENT INCOME, BENEFITS AND LIVING ACCOMMODATION (excluding tax exempt allowances / perquisites / gifts / benefits)"));
                    col.Item().Table(t =>
                    {
                        Amounts(t);
                        Money(t, "1. (a) Gross salary, wages or leave pay (including overtime pay)", Rm("B1aSalary"));
                        Money(t, "(b) Fees (including director fees), commission or bonus", Rm("B1bBonus"));
                        Money(t, "(c) Gross tips, perquisites, awards / rewards or other allowances" + Detail(V("B1cDetails")), Rm("B1cAllowances"));
                        Money(t, "(d) Income tax borne by the employer in respect of his employee", Rm("B1dTaxBorne"));
                        Money(t, "(e) Employee Share Option Scheme (ESOS) benefit", Rm("B1eEsos"));
                        Money(t, "(f) Gratuity" + Detail(V("B1fPeriod")), Rm("B1fGratuity"));
                        Money(t, "2. Arrears and others for preceding years paid in the current year" + Detail(V("B2Type")), Rm("B2Arrears"));
                        Money(t, "3. Benefits in kind" + Detail(V("B3Details")), Rm("B3BenefitsInKind"));
                        Money(t, "4. Value of living accommodation provided" + Detail(V("B4Address")), Rm("B4Accommodation"));
                        Money(t, "5. Refund from unapproved provident / pension fund", Rm("B5Refund"));
                        Money(t, "6. Compensation for loss of employment", Rm("B6Compensation"));
                    });

                    // ---- C. Pension and others ----
                    col.Item().Element(c => Heading(c, "C", "PENSION AND OTHERS"));
                    col.Item().Table(t =>
                    {
                        Amounts(t);
                        Money(t, "1. Pension", Rm("C1Pension"));
                        Money(t, "2. Annuities or other periodical payments", Rm("C2Annuities"));
                        Money(t, "TOTAL (B + C)", Money(s.TotalIncome), bold: true);
                    });

                    // ---- D. Total deduction ----
                    col.Item().Element(c => Heading(c, "D", "TOTAL DEDUCTION"));
                    col.Item().Table(t =>
                    {
                        Amounts(t);
                        Money(t, "1. Monthly tax deductions (MTD) remitted to LHDNM", Rm("D1Mtd"));
                        Money(t, "2. CP38 deductions remitted to LHDNM", Rm("D2Cp38"));
                        Money(t, "3. Zakat paid via salary deduction", Rm("D3Zakat"));
                        Money(t, "4. Approved donations / gifts / contributions via salary deduction", Rm("D4Donations"));
                        Money(t, "5. (a) Total claim for deduction by employee via Form TP1 - relief", Rm("D5aTp1Relief"));
                        Money(t, "(b) Zakat other than that paid via monthly salary deduction", Rm("D5bTp1Zakat"));
                        Money(t, "6. Total qualifying child relief", Rm("D6ChildRelief"));
                    });

                    // ---- E. Contributions ----
                    col.Item().Element(c => Heading(c, "E", "CONTRIBUTIONS PAID BY EMPLOYEE TO APPROVED PROVIDENT / PENSION FUND AND SOCSO"));
                    col.Item().Table(t =>
                    {
                        Amounts(t);
                        Money(t, "1. Provident fund: " + Dash(V("E1FundName")) + " - compulsory contribution (employee's share only)", Rm("E1Epf"));
                        Money(t, "2. SOCSO: compulsory contribution paid (employee's share only)", Rm("E2Socso"));
                    });

                    // ---- F. Tax exempt ----
                    col.Item().Element(c => Heading(c, "F", "TOTAL TAX EXEMPT ALLOWANCES / PERQUISITES / GIFTS / BENEFITS"));
                    col.Item().Table(t =>
                    {
                        Amounts(t);
                        Money(t, "Total tax exempt amount", Rm("FExempt"));
                    });

                    // ---- Officer / employer ----
                    col.Item().PaddingTop(6).Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text("Name of officer: " + Dash(V("OfficerName")));
                            c.Item().Text("Designation: " + Dash(V("OfficerDesignation")));
                            c.Item().Text("Name and address of employer:");
                            c.Item().Text(Dash(V("EmployerName"))).Bold();
                            c.Item().Text(Dash(V("EmployerAddress")));
                            c.Item().Text("Employer's telephone no.: " + Dash(V("EmployerPhone")));
                        });
                        row.ConstantItem(150).AlignRight().Column(c =>
                        {
                            c.Item().AlignRight().Text("Date: " + (s.IssuedAt ?? s.VerifiedAt)?.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
                        });
                    });

                    col.Item().PaddingTop(4).Text("THIS FORM EA MUST BE PREPARED AND PROVIDED TO THE EMPLOYEE FOR INCOME TAX PURPOSE").Bold().FontSize(7.5f);
                });

                page.Footer().AlignCenter().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7).FontColor("#666666"));
                    t.Span($"{s.SerialNo}  |  Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        });

        return document.GeneratePdf();
    }

    // ------------------------------------------------------------------
    // Drawing helpers
    // ------------------------------------------------------------------

    private static IContainer Box(IContainer c) => c.Border(0.5f).BorderColor(Line).PaddingVertical(2.5f).PaddingHorizontal(4);

    private static IContainer HeadingBox(IContainer c) =>
        c.Background("#EDEDED").Border(0.5f).BorderColor(Line).PaddingVertical(2.5f).PaddingHorizontal(4);

    private static void Heading(IContainer c, string code, string title) =>
        c.Element(HeadingBox).Text(t =>
        {
            t.Span(code + "  ").Bold();
            t.Span(title).Bold();
        });

    private static void Pair(TableDescriptor t, string label, string value)
    {
        t.Cell().Element(Box).Text(label).FontSize(7.5f);
        t.Cell().Element(Box).Text(string.IsNullOrWhiteSpace(value) ? "-" : value).Bold();
    }

    private static void Amounts(TableDescriptor t) =>
        t.ColumnsDefinition(cd =>
        {
            cd.RelativeColumn();
            cd.ConstantColumn(105);
        });

    private static void Money(TableDescriptor t, string label, string amount, bool bold = false)
    {
        var l = t.Cell().Element(Box).Text(label);
        var a = t.Cell().Element(Box).AlignRight().Text("RM " + amount);
        if (bold)
        {
            l.Bold();
            a.Bold();
        }
    }

    private static string Detail(string text) => string.IsNullOrWhiteSpace(text) ? "" : $" ({text})";

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string Money(string invariantAmount) =>
        decimal.TryParse(invariantAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? Money(v) : "0.00";
}
