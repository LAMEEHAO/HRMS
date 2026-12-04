using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class EmployeeImportWorkbookTests
{
    internal static string[] Cells(string identity = "001234567890")
    {
        var cells = Enumerable.Repeat("", EmployeeImportWorkbook.Headers.Length).ToArray();
        cells[0] = "Fictional Imported Employee"; cells[2] = "HQ"; cells[3] = "ENGINEER"; cells[4] = "BOSS";
        cells[5] = "2026-10-01"; cells[6] = "FULL_TIME"; cells[7] = "PROBATION"; cells[8] = "2027-01-01";
        cells[10] = "3500.25"; cells[11] = identity; cells[13] = "1999-02-05"; cells[14] = "0123456789";
        return cells;
    }
    internal static byte[] Book(params string[][] rows) => EmployeeImportWorkbook.Write([new[] { "Field", "Code", "Description" }], rows.Select((r, i) => new EmployeeImportRow(i + 2, r)));
    internal static byte[] Edit(byte[] input, string path, Action<XDocument> edit)
    {
        using var memory = new MemoryStream(); memory.Write(input);
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry(path)!; XDocument doc;
            using (var stream = entry.Open()) doc = XDocument.Load(stream);
            edit(doc); entry.Delete(); using var output = zip.CreateEntry(path).Open(); doc.Save(output);
        }
        return memory.ToArray();
    }
    private static XNamespace S => "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void Template_round_trip_preserves_every_cell_including_leading_zeros_and_html_as_plain_text()
    {
        var row = Cells(); row[16] = "<script>alert('x')</script>"; row[30] = "0012345678";
        var decoded = Assert.Single(EmployeeImportWorkbook.Read(new MemoryStream(Book(row))));
        Assert.Equal(2, decoded.Number); Assert.Equal(row, decoded.Cells);
        using var zip = new ZipArchive(new MemoryStream(Book(row)));
        Assert.Contains("numFmtId=\"49\"", new StreamReader(zip.GetEntry("xl/styles.xml")!.Open()).ReadToEnd());
    }
    [Fact]
    public void Empty_template_cannot_be_imported() => Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.Read(new MemoryStream(EmployeeImportWorkbook.Write([]))));
    [Fact]
    public void Rejects_formulas_even_with_cached_values()
    {
        var file = Edit(Book(Cells()), "xl/worksheets/sheet1.xml", d => d.Descendants(S + "c").First().Add(new XElement(S + "f", "1+1")));
        Assert.Contains("Formulas", Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.Read(new MemoryStream(file))).Message);
    }
    [Fact]
    public void Rejects_external_relationships()
    {
        var file = Edit(Book(Cells()), "xl/_rels/workbook.xml.rels", d => d.Root!.Elements().First().SetAttributeValue("TargetMode", "External"));
        Assert.Contains("external", Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.Read(new MemoryStream(file))).Message);
    }
    [Fact]
    public void Numeric_identity_is_rejected_instead_of_losing_leading_zeros()
    {
        var file = Edit(Book(Cells()), "xl/worksheets/sheet1.xml", d => { var cell = d.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "L2"); cell.SetAttributeValue("t", "n"); cell.RemoveNodes(); cell.Add(new XElement(S + "v", "12345")); });
        Assert.Contains("Text", Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.Read(new MemoryStream(file))).Message);
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public void Reads_real_excel_numeric_dates_for_both_epoch_settings(bool date1904)
    {
        var file = Edit(Book(Cells()), "xl/worksheets/sheet1.xml", d => { var cell = d.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "F2"); cell.SetAttributeValue("t", "n"); cell.RemoveNodes(); cell.Add(new XElement(S + "v", new DateTime(2026, 10, 1).ToOADate() - (date1904 ? 1462 : 0))); });
        if (date1904) file = Edit(file, "xl/workbook.xml", d => d.Root!.AddFirst(new XElement(S + "workbookPr", new XAttribute("date1904", "1"))));
        Assert.Equal("2026-10-01", Assert.Single(EmployeeImportWorkbook.Read(new MemoryStream(file))).Cells[5]);
    }
    [Fact]
    public void Reads_shared_strings_written_by_excel()
    {
        var file = Edit(Book(Cells()), "xl/worksheets/sheet1.xml", d => { var cell = d.Descendants(S + "c").Single(c => (string?)c.Attribute("r") == "A2"); cell.SetAttributeValue("t", "s"); cell.RemoveNodes(); cell.Add(new XElement(S + "v", "0")); });
        using var memory = new MemoryStream(); memory.Write(file);
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Update, true)) { using var stream = zip.CreateEntry("xl/sharedStrings.xml").Open(); new XDocument(new XElement(S + "sst", new XElement(S + "si", new XElement(S + "t", "Shared text")))).Save(stream); }
        Assert.Equal("Shared text", Assert.Single(EmployeeImportWorkbook.Read(new MemoryStream(memory.ToArray()))).Cells[0]);
    }
    [Fact]
    public void Rejects_wrong_headers_duplicate_cells_extra_columns_and_oversized_batches()
    {
        foreach (var file in new[] {
            Edit(Book(Cells()), "xl/worksheets/sheet1.xml", d => d.Descendants(S + "t").First().Value = "Unexpected name"),
            Edit(Book(Cells()), "xl/worksheets/sheet1.xml", d => d.Descendants(S + "row").Last().Add(new XElement(S + "c", new XAttribute("r", "A2")))),
            Edit(Book(Cells()), "xl/worksheets/sheet1.xml", d => d.Descendants(S + "row").Last().Add(new XElement(S + "c", new XAttribute("r", "AH2"), new XAttribute("t", "inlineStr"), new XElement(S + "is", new XElement(S + "t", "Unexpected"))))),
            Book(Enumerable.Range(0, 101).Select(_ => Cells()).ToArray()) })
            Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.Read(new MemoryStream(file)));
    }
    [Fact]
    public void Rejects_invalid_zip_and_dtds_without_returning_internal_exception_details()
    {
        Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.Read(new MemoryStream(Encoding.UTF8.GetBytes("not an xlsx"))));
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) { using var writer = new StreamWriter(zip.CreateEntry("xl/workbook.xml").Open()); writer.Write("<!DOCTYPE test [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><test>&x;</test>"); }
        Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.Read(new MemoryStream(memory.ToArray())));
    }
}
