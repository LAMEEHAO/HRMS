using System.IO.Compression;
using System.Xml.Linq;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class EmployeeCandidateFormTests
{
    internal static readonly XNamespace S="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    internal static byte[] Filled(byte[] file, string[] values) => EmployeeImportWorkbookTests.Edit(file,"xl/worksheets/sheet1.xml",d=> {
        foreach(var (field,row,_) in EmployeeCandidateForm.Fields) {
            var cell=d.Descendants(S+"c").Single(x=>(string?)x.Attribute("r")=="E"+row);
            cell.RemoveNodes();cell.SetAttributeValue("t","inlineStr");cell.Add(new XElement(S+"is",new XElement(S+"t",values[field])));
        }
    });
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generated_workbook_conforms_to_OpenXml_schema(bool withChoices)
    {
        var choices=new Dictionary<int,string[]>();
        if(withChoices) foreach(var field in EmployeeCandidateForm.ReferenceTypes.Keys) choices[field]=["First option","Second option"];
        using var stream=new MemoryStream(EmployeeCandidateForm.Template("Fictional company",choices));
        using var workbook=DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(stream,false);
        var errors=new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(workbook).ToList();
        Assert.True(errors.Count==0,string.Join("\n",errors.Select(e=>$"{e.Part?.Uri} {e.Path?.XPath}: {e.Description}")));
    }
    [Fact]
    public void Form_is_versioned_protected_and_has_editable_fields_and_reference_lists()
    {
        var file=EmployeeCandidateForm.Template("Fictional company",new Dictionary<int,string[]> { [19]=["Female","Male"] });
        using var zip=new ZipArchive(new MemoryStream(file));
        using var stream=zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();var sheet=XDocument.Load(stream);
        Assert.NotNull(sheet.Root!.Element(S+"sheetProtection"));Assert.Equal(22,EmployeeCandidateForm.Fields.Length);
        Assert.Contains("Fictional company",sheet.ToString());Assert.Equal("CandidateChoices19",sheet.Descendants(S+"formula1").Single().Value);
        using var stylesStream=zip.GetEntry("xl/styles.xml")!.Open();var styles=XDocument.Load(stylesStream).Root!.Element(S+"cellXfs")!.Elements().ToArray();
        foreach(var (_,row,_) in EmployeeCandidateForm.Fields) { var cell=sheet.Descendants(S+"c").Single(x=>(string?)x.Attribute("r")=="E"+row);Assert.Equal("0",(string?)styles[int.Parse(cell.Attribute("s")!.Value)].Element(S+"protection")?.Attribute("locked")); }
        Assert.Throws<EmployeeRuleException>(()=>EmployeeImportWorkbook.ReadSource(new MemoryStream(file)));
    }
    [Fact]
    public void Form_roundtrip_preserves_candidate_values_and_ignores_employment_and_access_instructions()
    {
        var values=EmployeeImportWorkbookTests.Cells(); values[30]="00123456";
        var file=Filled(EmployeeCandidateForm.Template("Fictional",new Dictionary<int,string[]>()),values);
        var source=EmployeeImportWorkbook.ReadSource(new MemoryStream(file));Assert.Equal(EmployeeCandidateForm.SheetName,source.SheetName);
        foreach(var (field,_,_) in EmployeeCandidateForm.Fields) Assert.Equal(values[field],source.Rows[0].Cells[field]);
        foreach(var field in EmployeeCandidateForm.HrFields) Assert.Equal("",source.Rows[0].Cells[field]);
        Assert.Throws<EmployeeRuleException>(()=>EmployeeImportWorkbook.Read(new MemoryStream(file)));
        var changed=EmployeeImportWorkbookTests.Edit(file,"xl/worksheets/sheet1.xml",d=>d.Descendants(S+"c").Single(x=>(string?)x.Attribute("r")=="B8").RemoveNodes());
        Assert.Throws<EmployeeRuleException>(()=>EmployeeImportWorkbook.ReadSource(new MemoryStream(changed)));
        var formula=EmployeeImportWorkbookTests.Edit(file,"xl/worksheets/sheet1.xml",d=>d.Descendants(S+"c").Last().Add(new XElement(S+"f","1+1")));
        Assert.Throws<EmployeeRuleException>(()=>EmployeeImportWorkbook.ReadSource(new MemoryStream(formula)));
        var numeric=EmployeeImportWorkbookTests.Edit(file,"xl/worksheets/sheet1.xml",d=> {var c=d.Descendants(S+"c").Single(x=>(string?)x.Attribute("r")=="E10");c.RemoveNodes();c.SetAttributeValue("t","n");c.Add(new XElement(S+"v","123456"));});
        Assert.Throws<EmployeeRuleException>(()=>EmployeeImportWorkbook.ReadSource(new MemoryStream(numeric)));
    }
}

public sealed partial class EmployeeImportTests
{
    [Fact]
    public async Task Candidate_form_needs_authorized_owned_versioned_HR_review_before_confirmation()
    {
        await using var db=fixture.NewContext();var seed=await SeedAsync(db);var b=Services(db,seed);var values=Row(seed);
        var form=EmployeeCandidateFormTests.Filled(await b.Service.CandidateTemplateAsync(default),values);
        var count=await db.Employees.CountAsync();var id=await b.Service.UploadAsync("form.xlsx",new MemoryStream(form),default,allowMapping:true);
        var draft=await b.Service.PreviewAsync(id,default);Assert.True(draft.Mapping!.CandidateForm);Assert.False(draft.CanConfirm);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>b.Service.ConfirmAsync(id,Version(draft),true,default));
        var hr=Enumerable.Repeat("",EmployeeImportWorkbook.Headers.Length).ToArray();foreach(var field in EmployeeCandidateForm.HrFields)hr[field]=values[field];
        var foreign=Services(db,seed with {Actor=seed.OtherActor});await Assert.ThrowsAsync<EmployeeRuleException>(()=>foreign.Service.ApplyHrDetailsAsync(id,Version(draft),hr,default));
        b.Nav.CanAddEmployees=false;await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>b.Service.ApplyHrDetailsAsync(id,Version(draft),hr,default));b.Nav.CanAddEmployees=true;
        hr[0]="Tampered";await Assert.ThrowsAsync<EmployeeRuleException>(()=>b.Service.ApplyHrDetailsAsync(id,Version(draft),hr,default));hr[0]="";
        await b.Service.ApplyHrDetailsAsync(id,Version(draft),hr,default);var ready=await b.Service.PreviewAsync(id,default);
        Assert.True(ready.CanConfirm);Assert.Equal(count,await db.Employees.CountAsync());
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>b.Service.ConfirmAsync(id,Version(draft),true,default));
        Assert.Single(await b.Service.ConfirmAsync(id,Version(ready),true,default));
    }
}
