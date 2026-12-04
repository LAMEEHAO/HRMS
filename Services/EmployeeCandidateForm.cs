using HrmsLogin.Services.Localization;
using System.IO.Compression;
using System.Xml.Linq;

namespace HrmsLogin.Services;

/// <summary>Fixed, versioned candidate form. Never accepts employment or login instructions from a candidate workbook.</summary>
public static class EmployeeCandidateForm
{
    public const string SheetName = "Employee Form";
    public static readonly (int Field, int Row, string Label)[] Fields = [
        (0,8,"Full name *"),(1,9,"Preferred name"),(11,10,"NRIC / IC number"),(12,11,"Passport number"),(13,12,"Date of birth *"),
        (19,13,"Gender"),(20,14,"Nationality"),(21,15,"Race"),(22,16,"Religion"),(23,17,"Marital status"),
        (14,21,"Mobile number *"),(15,22,"Personal email"),(18,23,"Home phone"),(16,24,"Current address"),(17,25,"Permanent address"),
        (28,29,"Bank"),(29,30,"Account holder name"),(30,31,"Account number"),(24,35,"EPF number"),(25,36,"SOCSO number"),
        (26,37,"Income tax number"),(27,38,"Tax residency") ];
    public static readonly int[] HrFields = [2,3,4,5,6,7,8,9,10,31,32];
    public static readonly Dictionary<int,string> ReferenceTypes = new() { [19]="GENDER",[20]="NATIONALITY",[21]="RACE",[22]="RELIGION",[23]="MARITAL_STATUS",[27]="TAX_RESIDENCY",[28]="BANK" };
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    internal static EmployeeImportSource Read(XDocument data, string[] shared, bool date1904)
    {
        var cells = new Dictionary<string,(string Value,string? Type)>();
        foreach(var cell in data.Descendants(S+"c"))
        {
            var address=(string?)cell.Attribute("r") ?? "";
            var type=(string?)cell.Attribute("t");
            var value=type=="inlineStr" ? string.Concat(cell.Descendants(S+"t").Select(x=>x.Value)) : cell.Element(S+"v")?.Value ?? "";
            if(type=="s") value=int.TryParse(value,out var i)&&i>=0&&i<shared.Length ? shared[i] : throw new InvalidDataException();
            if(value.Length>1000 || !cells.TryAdd(address,(value.Trim(),type))) throw new EmployeeRuleException(Loc.T("The employee form contains duplicate cells or an oversized value."));
        }
        if(!cells.TryGetValue("B43",out var marker)||marker.Value!="HRMS Candidate Form v1. Keep the worksheet name, labels and field locations unchanged.")
            throw new EmployeeRuleException(Loc.T("Download a fresh candidate form and keep its labels and field locations unchanged."));
        var values=Enumerable.Repeat("",EmployeeImportWorkbook.Headers.Length).ToArray(); var types=new string?[EmployeeImportWorkbook.Headers.Length];
        foreach(var (field,row,label) in Fields)
        {
            if(!cells.TryGetValue("B"+row,out var heading)||heading.Value!=label) throw new EmployeeRuleException(Loc.T("The candidate form layout changed. Download a fresh form and keep its labels and field locations unchanged."));
            if(!cells.TryGetValue("E"+row,out var input)) continue;
            if(input.Value.Length>0 && input.Type is not (null or "n" or "s" or "inlineStr" or "d")) throw new EmployeeRuleException(Loc.T("{0}: use plain text or dates only.", label));
            values[field]=input.Value; types[field]=input.Type;
        }
        if(values.All(string.IsNullOrWhiteSpace)) throw new EmployeeRuleException(Loc.T("Complete the candidate form before uploading it."));
        var source=new EmployeeImportSource(SheetName,EmployeeImportWorkbook.Headers,[new(1,values,types)],date1904);
        // Destination-based text/date checks are identical to bulk imports.
        var normalized=EmployeeImportColumnMapping.Apply(source,Enumerable.Range(0,EmployeeImportWorkbook.Headers.Length).Select(i=>(int?)i).ToArray())[0];
        return source with { Rows=[new(1,normalized.Cells,Enumerable.Repeat<string?>("inlineStr",EmployeeImportWorkbook.Headers.Length).ToArray())] };
    }

    public static byte[] Template(string companyName, IReadOnlyDictionary<int,string[]> choices, ProcessedPicture? logo = null)
    {
        using var resource=typeof(EmployeeCandidateForm).Assembly.GetManifestResourceStream("HrmsLogin.Data.Templates.EmployeeCandidateForm.xlsx") ?? throw new InvalidOperationException("Candidate form resource is missing.");
        using var memory=new MemoryStream();resource.CopyTo(memory);memory.Position=0;
        using(var zip=new ZipArchive(memory,ZipArchiveMode.Update,true))
        {
            XDocument ReadXml(string path){using var input=zip.GetEntry(path)!.Open();return XDocument.Load(input);}
            void WriteXml(string path,XDocument xml){zip.GetEntry(path)?.Delete();using var output=zip.CreateEntry(path).Open();xml.Save(output);}
            XNamespace ct="http://schemas.openxmlformats.org/package/2006/content-types";
            var content=ReadXml("[Content_Types].xml");
            content.Root!.Elements(ct+"Override").Where(x=>(string?)x.Attribute("PartName")=="/xl/workbook.xml").Remove();
            content.Root!.Add(new XElement(ct+"Override",new XAttribute("PartName","/xl/workbook.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")));
            WriteXml("[Content_Types].xml",content);
            var sheet=ReadXml("xl/worksheets/sheet1.xml");
            // These settings belong to this generator. Replace the base workbook's settings
            // before adding them in SpreadsheetML order (validation precedes print settings).
            // Appending after the base pageMargins produces a file Excel has to repair.
            foreach(var name in new[]{"sheetProtection","dataValidations","printOptions","pageMargins","pageSetup","headerFooter","rowBreaks"})
                sheet.Root!.Elements(S+name).Remove();
            var title=sheet.Descendants(S+"c").Single(x=>(string?)x.Attribute("r")=="D2");title.RemoveNodes();title.SetAttributeValue("t","inlineStr");title.Add(new XElement(S+"is",new XElement(S+"t",companyName)));
            var styles=ReadXml("xl/styles.xml");var xfs=styles.Root!.Element(S+"cellXfs")!;
            foreach(var (_,row,_) in Fields)
            {
                var master=sheet.Descendants(S+"c").Single(x=>(string?)x.Attribute("r")=="E"+row);
                var old=int.Parse((string?)master.Attribute("s") ?? "0");var xf=new XElement(xfs.Elements().ElementAt(old));xf.Element(S+"protection")?.Remove();xf.SetAttributeValue("applyProtection","1");xf.Add(new XElement(S+"protection",new XAttribute("locked","0")));var style=xfs.Elements().Count();xfs.Add(xf);
                foreach(var letter in new[]{"E","F","G","H"})
                {
                    var cell=sheet.Descendants(S+"c").SingleOrDefault(x=>(string?)x.Attribute("r")==letter+row);
                    if(cell==null) { cell=new XElement(S+"c",new XAttribute("r",letter+row));master.Parent!.Add(cell); }
                    cell.SetAttributeValue("s",style);
                }
            }
            foreach(var row in sheet.Descendants(S+"row")) { var ordered=row.Elements(S+"c").OrderBy(x=>((string)x.Attribute("r")!)[0]).ToList(); row.ReplaceNodes(ordered); }
            xfs.SetAttributeValue("count",xfs.Elements().Count());WriteXml("xl/styles.xml",styles);
            // Worksheet protection protects layout only. It is not a confidentiality or authorization boundary.
            var properties=sheet.Root!.Element(S+"sheetPr");
            if(properties==null){properties=new XElement(S+"sheetPr");sheet.Root.AddFirst(properties);}
            properties.Elements(S+"pageSetUpPr").Remove();
            properties.Add(new XElement(S+"pageSetUpPr",new XAttribute("fitToPage","1")));
            sheet.Root!.Element(S+"sheetData")!.AddAfterSelf(new XElement(S+"sheetProtection",new XAttribute("sheet","1"),new XAttribute("objects","1"),new XAttribute("scenarios","1")));
            var book=ReadXml("xl/workbook.xml");
            book.Descendants(S+"sheet").Single(x=>(string?)x.Attribute("name")=="Reference").SetAttributeValue("state","hidden");
            var names=new XElement(S+"definedNames");var refs=new XElement(S+"sheetData");var validations=new XElement(S+"dataValidations");
            var col=0;
            foreach(var (field,options) in choices.Where(x=>x.Value.Length>0))
            {
                var letter=((char)('A'+col++)).ToString();var name="CandidateChoices"+field;
                names.Add(new XElement(S+"definedName",new XAttribute("name",name),$"'Reference'!${letter}$1:${letter}${options.Length}"));
                for(var r=0;r<options.Length;r++)
                {
                    var row=refs.Elements(S+"row").SingleOrDefault(x=>(int)x.Attribute("r")! == r+1);
                    if(row==null){row=new XElement(S+"row",new XAttribute("r",r+1));refs.Add(row);}
                    row.Add(new XElement(S+"c",new XAttribute("r",letter+(r+1)),new XAttribute("t","inlineStr"),new XElement(S+"is",new XElement(S+"t",options[r]))));
                }
                var formRow=Fields.Single(x=>x.Field==field).Row;
                validations.Add(new XElement(S+"dataValidation",new XAttribute("type","list"),new XAttribute("allowBlank","1"),new XAttribute("showErrorMessage","1"),new XAttribute("sqref","E"+formRow),new XElement(S+"formula1",name)));
            }
            book.Root!.Element(S+"definedNames")?.Remove();
            names.Add(new XElement(S+"definedName",new XAttribute("name","_xlnm.Print_Area"),new XAttribute("localSheetId","0"),"'Employee Form'!$B$1:$H$43"));
            names.Add(new XElement(S+"definedName",new XAttribute("name","_xlnm.Print_Titles"),new XAttribute("localSheetId","0"),"'Employee Form'!$1:$6"));
            if(names.HasElements) book.Root!.Element(S+"sheets")!.AddAfterSelf(names);
            var reference=ReadXml("xl/worksheets/sheet2.xml");reference.Root!.Element(S+"sheetData")!.ReplaceWith(refs);WriteXml("xl/worksheets/sheet2.xml",reference);
            if(validations.HasElements){validations.SetAttributeValue("count",validations.Elements().Count());sheet.Root.Add(validations);}
            sheet.Root.Add(new XElement(S+"printOptions",new XAttribute("horizontalCentered","1")),new XElement(S+"pageMargins",new XAttribute("left","0.3"),new XAttribute("right","0.3"),new XAttribute("top","0.4"),new XAttribute("bottom","0.4"),new XAttribute("header","0.2"),new XAttribute("footer","0.2")),new XElement(S+"pageSetup",new XAttribute("paperSize","9"),new XAttribute("orientation","portrait"),new XAttribute("fitToWidth","1"),new XAttribute("fitToHeight","0")));
            sheet.Root.Add(new XElement(S+"headerFooter",new XElement(S+"oddFooter","&CEmployee information form&RPage &P of &N")),
                new XElement(S+"rowBreaks",new XAttribute("count","1"),new XAttribute("manualBreakCount","1"),new XElement(S+"brk",new XAttribute("id","25"),new XAttribute("max","16383"),new XAttribute("man","1"))));
            WriteXml("xl/workbook.xml",book);WriteXml("xl/worksheets/sheet1.xml",sheet);
            EmployeeCandidateFormBranding.Apply(zip,companyName,logo);
        }
        return memory.ToArray();
    }
}
