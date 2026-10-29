using System.IO.Compression;
using System.Xml.Linq;

namespace HrmsLogin.Services;

/// <summary>Embedded PNG in an aspect-preserving, centered white logo panel. No linked images.</summary>
internal static class EmployeeCandidateFormBranding
{
    internal static void Apply(ZipArchive zip,string companyName,ProcessedPicture? logo)
    {
        XNamespace s="http://schemas.openxmlformats.org/spreadsheetml/2006/main", r="http://schemas.openxmlformats.org/officeDocument/2006/relationships",
            p="http://schemas.openxmlformats.org/package/2006/relationships", c="http://schemas.openxmlformats.org/package/2006/content-types",
            x="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing",a="http://schemas.openxmlformats.org/drawingml/2006/main";
        XDocument Read(string path){using var input=zip.GetEntry(path)!.Open();return XDocument.Load(input);}
        void Write(string path,XDocument doc){zip.GetEntry(path)?.Delete();using var output=zip.CreateEntry(path).Open();doc.Save(output);}
        var sheet=Read("xl/worksheets/sheet1.xml");
        var cells=sheet.Descendants(s+"c").ToDictionary(e=>(string)e.Attribute("r")!);
        void Text(string address,string text){var cell=cells[address];cell.RemoveNodes();cell.SetAttributeValue("t","inlineStr");cell.Add(new XElement(s+"is",new XElement(s+"t",text)));}
        Text("D2",companyName);
        var initials=string.Concat(companyName.Split(' ',StringSplitOptions.RemoveEmptyEntries).Take(2).Select(word=>char.ToUpperInvariant(word[0])));
        Text("B2",logo==null ? (initials.Length==0 ? "HR" : initials) : "");
        Write("xl/worksheets/sheet1.xml",sheet);
        if(logo==null)return;
        // The unified B2:C4 logo area is 168px wide and 84pt (112px) high.
        var scale=Math.Min(148d/logo.Width,96d/logo.Height);var width=Math.Max(1,(long)Math.Round(logo.Width*scale*9525));var height=Math.Max(1,(long)Math.Round(logo.Height*scale*9525));
        var dx=(168L*9525-width)/2;var dy=(112L*9525-height)/2;
        var drawing=new XDocument(new XElement(x+"wsDr",new XAttribute(XNamespace.Xmlns+"a",a),
            new XElement(x+"oneCellAnchor",new XElement(x+"from",new XElement(x+"col",1),new XElement(x+"colOff",dx),new XElement(x+"row",1),new XElement(x+"rowOff",dy)),new XElement(x+"ext",new XAttribute("cx",width),new XAttribute("cy",height)),
                new XElement(x+"pic",new XElement(x+"nvPicPr",new XElement(x+"cNvPr",new XAttribute("id",1),new XAttribute("name","Company logo"),new XAttribute("descr",companyName+" logo")),new XElement(x+"cNvPicPr",new XElement(a+"picLocks",new XAttribute("noChangeAspect","1")))),
                    new XElement(x+"blipFill",new XElement(a+"blip",new XAttribute(r+"embed","logo")),new XElement(a+"stretch",new XElement(a+"fillRect"))),
                    new XElement(x+"spPr",new XElement(a+"xfrm",new XElement(a+"off",new XAttribute("x",0),new XAttribute("y",0)),new XElement(a+"ext",new XAttribute("cx",width),new XAttribute("cy",height))),new XElement(a+"prstGeom",new XAttribute("prst","rect"),new XElement(a+"avLst")))),new XElement(x+"clientData"))));
        Write("xl/drawings/candidate-logo.xml",drawing);
        Write("xl/drawings/_rels/candidate-logo.xml.rels",new(new XElement(p+"Relationships",new XElement(p+"Relationship",new XAttribute("Id","logo"),new XAttribute("Type",r.NamespaceName+"/image"),new XAttribute("Target","../media/candidate-logo.png")))));
        using(var output=zip.CreateEntry("xl/media/candidate-logo.png").Open())output.Write(logo.Bytes);
        var relPath="xl/worksheets/_rels/sheet1.xml.rels";var rels=zip.GetEntry(relPath)==null ? new XDocument(new XElement(p+"Relationships")):Read(relPath);
        rels.Root!.Add(new XElement(p+"Relationship",new XAttribute("Id","hrmsCompanyLogo"),new XAttribute("Type",r.NamespaceName+"/drawing"),new XAttribute("Target","../drawings/candidate-logo.xml")));Write(relPath,rels);
        sheet.Root.Add(new XElement(s+"drawing",new XAttribute(r+"id","hrmsCompanyLogo")));Write("xl/worksheets/sheet1.xml",sheet);
        var content=Read("[Content_Types].xml");if(!content.Root!.Elements(c+"Default").Any(e=>(string?)e.Attribute("Extension")=="png"))content.Root.Add(new XElement(c+"Default",new XAttribute("Extension","png"),new XAttribute("ContentType","image/png")));
        content.Root.Add(new XElement(c+"Override",new XAttribute("PartName","/xl/drawings/candidate-logo.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.drawing+xml")));Write("[Content_Types].xml",content);
    }
}
