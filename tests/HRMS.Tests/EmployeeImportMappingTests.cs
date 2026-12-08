using System.Xml.Linq;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class EmployeeImportMappingUnitTests
{
    [Fact]
    public void Reordered_columns_are_restored_to_hrms_order_and_unused_columns_are_not_imported()
    {
        var original = EmployeeImportWorkbookTests.Cells();
        var source = new EmployeeImportSource("Staff", EmployeeImportWorkbook.Headers.Reverse().Append("Unrelated notes").ToArray(),
            [new(7, original.Reverse().Append("Do not import this").ToArray(), Enumerable.Repeat<string?>("inlineStr",EmployeeImportWorkbook.Headers.Length + 1).ToArray())], false);
        var row = Assert.Single(EmployeeImportColumnMapping.Apply(source, EmployeeImportColumnMapping.Suggest(source)));
        Assert.Equal(7,row.Number); Assert.Equal(original,row.Cells); Assert.DoesNotContain("Do not import this",row.Cells);
    }
    private static EmployeeImportSource Source(string[]? headers = null) => new("Staff", headers ?? EmployeeImportWorkbook.Headers,
        [new(2, EmployeeImportWorkbookTests.Cells(), Enumerable.Repeat<string?>("inlineStr", EmployeeImportWorkbook.Headers.Length).ToArray())], false);
    [Fact]
    public void Suggestions_are_reviewable_and_ambiguous_or_email_headings_are_not_guessed()
    {
        var headers = EmployeeImportWorkbook.Headers.ToArray(); headers[0] = "Employee Name"; headers[11] = "NRIC"; headers[15] = "Email";
        var map = EmployeeImportColumnMapping.Suggest(Source(headers)); Assert.Equal(0, map[0]); Assert.Equal(11, map[11]); Assert.Null(map[15]); Assert.Equal(31, map[31]);
        headers[1] = "Staff name"; Assert.Null(EmployeeImportColumnMapping.Suggest(Source(headers))[0]);
    }
    [Fact]
    public void Required_duplicate_and_out_of_range_mappings_are_rejected()
    {
        var map = Enumerable.Range(0, EmployeeImportWorkbook.Headers.Length).Select(i => (int?)i).ToArray();
        map[0] = null; Assert.Throws<EmployeeRuleException>(() => EmployeeImportColumnMapping.Apply(Source(), map));
        map[0] = 1; Assert.Throws<EmployeeRuleException>(() => EmployeeImportColumnMapping.Apply(Source(), map));
        map[0] = 999; Assert.Throws<EmployeeRuleException>(() => EmployeeImportColumnMapping.Apply(Source(), map));
        Assert.Throws<EmployeeRuleException>(() => EmployeeImportColumnMapping.Apply(Source(), []));
    }
    [Fact]
    public void Arbitrary_worksheet_headers_and_header_row_are_supported_without_relaxing_formula_checks()
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var file = EmployeeImportWorkbookTests.Book(EmployeeImportWorkbookTests.Cells());
        file = EmployeeImportWorkbookTests.Edit(file, "xl/workbook.xml", d => d.Descendants(ns + "sheet").First().SetAttributeValue("name", "Existing HR list"));
        file = EmployeeImportWorkbookTests.Edit(file, "xl/worksheets/sheet1.xml", d => {
            foreach (var row in d.Descendants(ns + "row")) { row.SetAttributeValue("r", int.Parse(row.Attribute("r")!.Value) + 2); foreach (var cell in row.Elements(ns + "c")) { var address=cell.Attribute("r")!.Value; cell.SetAttributeValue("r", string.Concat(address.TakeWhile(char.IsLetter)) + row.Attribute("r")!.Value); } }
            d.Descendants(ns + "t").First().Value = "Employee Name";
        });
        var source = EmployeeImportWorkbook.ReadSource(new MemoryStream(file), "Existing HR list", 3);
        Assert.Equal("Employee Name", source.Headers[0]); Assert.Equal(4, source.Rows.Single().Number);
        Assert.Equal("Fictional Imported Employee", EmployeeImportColumnMapping.Apply(source, EmployeeImportColumnMapping.Suggest(source))[0].Cells[0]);
        Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.ReadSource(new MemoryStream(file), "Missing"));
        file = EmployeeImportWorkbookTests.Edit(file, "xl/worksheets/sheet1.xml", d => d.Descendants(ns + "c").Last().Add(new XElement(ns + "f", "1+1")));
        Assert.Throws<EmployeeRuleException>(() => EmployeeImportWorkbook.ReadSource(new MemoryStream(file), "Existing HR list", 3));
    }
    [Fact]
    public void Type_checks_follow_the_selected_destination_and_optional_fields_can_be_omitted()
    {
        var source = Source(); var map = EmployeeImportColumnMapping.Suggest(source);
        map[31] = null; map[32] = null;
        source.Rows[0].Types[11] = "n";
        Assert.Throws<EmployeeRuleException>(() => EmployeeImportColumnMapping.Apply(source, map));
        source.Rows[0].Types[11] = "inlineStr"; source.Rows[0].Types[5] = "n"; source.Rows[0].Cells[5] = new DateTime(2026,10,1).ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture);
        var mapped = EmployeeImportColumnMapping.Apply(source, map).Single(); Assert.Equal("2026-10-01", mapped.Cells[5]); Assert.Equal("", mapped.Cells[31]);

        var passportOnlyMap = EmployeeImportColumnMapping.Suggest(source);
        passportOnlyMap[11] = null;
        Assert.Single(EmployeeImportColumnMapping.Apply(source, passportOnlyMap));
        passportOnlyMap[12] = null;
        Assert.Throws<EmployeeRuleException>(() => EmployeeImportColumnMapping.Apply(source, passportOnlyMap));
    }
}

public sealed partial class EmployeeImportTests
{
    [Fact]
    public async Task Mapping_is_owned_encrypted_versioned_and_cannot_bypass_preview_confirmation()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s);
        var file = EmployeeImportWorkbookTests.Edit(EmployeeImportWorkbookTests.Book(Row(s)), "xl/worksheets/sheet1.xml", d => d.Descendants().First(x => x.Name.LocalName == "t").Value = "Employee Name");
        var count = await db.Employees.CountAsync();
        var id = await b.Service.UploadAsync("existing.xlsx", new MemoryStream(file), default, allowMapping:true);
        var original = await b.Service.PreviewAsync(id, default); Assert.NotNull(original.Mapping); Assert.False(original.CanConfirm); Assert.Empty(original.Rows);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, Version(original), true, default));
        var map = EmployeeImportColumnMapping.Suggest(original.Mapping!.Source);
        var foreign = Services(db, s with { Actor = s.OtherActor });
        await Assert.ThrowsAsync<EmployeeRuleException>(() => foreign.Service.ApplyMappingAsync(id, Version(original), map, default));
        b.Nav.CanAddEmployees=false; await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.ApplyMappingAsync(id, Version(original), map, default)); b.Nav.CanAddEmployees=true;
        await b.Service.ApplyMappingAsync(id, Version(original), map, default);
        var ready = await b.Service.PreviewAsync(id, default); Assert.True(ready.CanConfirm); Assert.Equal(count, await db.Employees.CountAsync());
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, Version(original), true, default));
        Assert.Single(await b.Service.ConfirmAsync(id, Version(ready), true, default));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ApplyMappingAsync(id, Version(ready), map, default));
    }
}
