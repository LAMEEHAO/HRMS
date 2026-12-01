using System.Net.Mail;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class ContactImportResult
{
    public int Created { get; set; }
    public int Updated { get; set; }
    public bool CheckOnly { get; set; }
    public List<string> Errors { get; } = new();
}

public sealed class AccContactImportService(HrmsDbContext db)
{
    public const int MaxRows = 2000;

    private static readonly string[] Headers =
    {
        "Code",
        "Name",
        "Contact person",
        "Email",
        "Phone",
        "Address",
        "Tax no",
        "Payment terms (days)",
    };

    private static string Key(string h) => Regex.Replace(h.ToLowerInvariant(), "[^a-z]", "");

    public static byte[] BuildTemplate(bool supplier)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(supplier ? "Suppliers" : "Customers");
        for (var i = 0; i < Headers.Length; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = Headers[i];
            cell.Style.Font.Bold = true;
        }
        var e = supplier
            ? new[]
            {
                "SUP001",
                "Example Supplies Sdn Bhd",
                "Ali Ahmad",
                "ali@example.com",
                "012-3456789",
                "1 Jalan Contoh, 50000 Kuala Lumpur",
                "",
                "30",
            }
            : new[]
            {
                "CUS001",
                "Example Trading Sdn Bhd",
                "Siti Aminah",
                "siti@example.com",
                "012-9876543",
                "2 Jalan Contoh, 40000 Shah Alam",
                "",
                "30",
            };
        for (var i = 0; i < e.Length; i++)
        {
            ws.Cell(2, i + 1).Style.NumberFormat.Format = "@"; // keep leading zeros in phone numbers
            ws.Cell(2, i + 1).Value = e[i];
        }
        ws.Columns().AdjustToContents();
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<ContactImportResult> ImportAsync(
        Stream xlsx,
        long companyId,
        bool supplierSide,
        string user,
        bool checkOnly
    )
    {
        var result = new ContactImportResult { CheckOnly = checkOnly };

        using var wb = new XLWorkbook(xlsx);
        var ws = wb.Worksheets.First();

        var cols = new Dictionary<string, int>();
        foreach (var c in ws.Row(1).CellsUsed())
        {
            var k = Key(c.GetFormattedString());
            if (k == "taxregistrationno")
                k = "taxno";
            if (k == "paymentterms")
                k = "paymenttermsdays";
            cols.TryAdd(k, c.Address.ColumnNumber);
        }

        if (!cols.ContainsKey("name"))
        {
            result.Errors.Add(
                Loc.T("The first row must be the column headings, including “Name”. Download the template to see the layout.")
            );
            return result;
        }

        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        if (last - 1 > MaxRows)
        {
            result.Errors.Add(
                Loc.T("The file has more than {0} rows. Split it and import in parts.", MaxRows.ToString("N0"))
            );
            return result;
        }

        string Get(int row, string key) =>
            cols.TryGetValue(key, out var col) ? ws.Cell(row, col).GetFormattedString().Trim() : "";

        var existing = await db.AccContacts.Where(c => c.CompanyId == companyId).ToListAsync();
        var byCode = existing
            .Where(c => c.Code != null)
            .GroupBy(c => c.Code!.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First());
        var byName = existing
            .GroupBy(c => c.Name.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First());

        var seen = new Dictionary<string, int>();
        var now = DateTime.UtcNow;

        for (var r = 2; r <= last; r++)
        {
            var name = Get(r, "name");
            var code = Get(r, "code");
            var person = Get(r, "contactperson");
            var email = Get(r, "email");
            var phone = Get(r, "phone");
            var address = Get(r, "address");
            var tax = Get(r, "taxno");
            var termsText = Get(r, "paymenttermsdays");

            if (
                new[] { name, code, person, email, phone, address, tax, termsText }.All(
                    string.IsNullOrEmpty
                )
            )
                continue;

            var problems = new List<string>();
            if (name.Length == 0)
                problems.Add(Loc.T("Name is required"));
            if (name.Length > 200)
                problems.Add(Loc.T("Name is longer than 200 characters"));
            if (code.Length > 30)
                problems.Add(Loc.T("Code is longer than 30 characters"));
            if (person.Length > 150)
                problems.Add(Loc.T("Contact person is too long"));
            if (phone.Length > 50)
                problems.Add(Loc.T("Phone is too long"));
            if (address.Length > 500)
                problems.Add(Loc.T("Address is longer than 500 characters"));
            if (tax.Length > 50)
                problems.Add(Loc.T("Tax no is too long"));
            if (email.Length > 0 && (email.Length > 200 || !IsEmail(email)))
                problems.Add(Loc.T("Email is not valid"));

            int? terms = null;
            if (termsText.Length > 0)
            {
                if (int.TryParse(termsText, out var t) && t is >= 0 and <= 365)
                    terms = t;
                else
                    problems.Add(Loc.T("Payment terms must be a whole number from 0 to 365"));
            }

            var dupKey =
                code.Length > 0 ? "c:" + code.ToLowerInvariant() : "n:" + name.ToLowerInvariant();
            if (name.Length > 0)
            {
                if (seen.TryGetValue(dupKey, out var firstRow))
                    problems.Add(code.Length > 0 ? Loc.T("Same code as row {0}", firstRow) : Loc.T("Same name as row {0}", firstRow));
                else
                    seen[dupKey] = r;
            }

            if (problems.Count > 0)
            {
                result.Errors.Add(Loc.T("Row {0}: {1}. Skipped.", r, string.Join("; ", problems)));
                continue;
            }

            // Match by code first; with no code, by name.
            AccContact? contact = null;
            if (code.Length > 0)
                byCode.TryGetValue(code.ToLowerInvariant(), out contact);
            else
                byName.TryGetValue(name.ToLowerInvariant(), out contact);

            if (contact == null)
            {
                contact = new AccContact
                {
                    CompanyId = companyId,
                    Code = code.Length > 0 ? code : null,
                    Name = name,
                    PaymentTermsDays = terms ?? 30,
                    IsSupplier = supplierSide,
                    IsCustomer = !supplierSide,
                    CreatedBy = user,
                    CreatedAt = now,
                };
                if (!checkOnly)
                    db.AccContacts.Add(contact);
                result.Created++;
            }
            else
            {
                // Blank cells leave the existing value alone.
                contact.Name = name;
                contact.UpdatedBy = user;
                contact.UpdatedAt = now;
                if (supplierSide)
                    contact.IsSupplier = true;
                else
                    contact.IsCustomer = true;
                result.Updated++;
            }

            if (person.Length > 0)
                contact.ContactPerson = person;
            if (email.Length > 0)
                contact.Email = email;
            if (phone.Length > 0)
                contact.Phone = phone;
            if (address.Length > 0)
                contact.Address = address;
            if (tax.Length > 0)
                contact.TaxNo = tax;
            if (terms.HasValue)
                contact.PaymentTermsDays = terms.Value;
        }

        if (checkOnly)
        {
            db.ChangeTracker.Clear(); // nothing is saved
            return result;
        }

        await db.SaveChangesAsync();
        return result;
    }

    private static bool IsEmail(string s)
    {
        try
        {
            return new MailAddress(s).Address == s;
        }
        catch
        {
            return false;
        }
    }
}
