using System.IO.Compression;
using System.Net;
using System.Xml.Linq;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace HRMS.Tests;

public sealed class CandidateFormLogoTests
{
    internal static ProcessedPicture Logo(SKColor color,int width=128,int height=64)
    {
        using var surface=SKSurface.Create(new SKImageInfo(width,height));surface.Canvas.Clear(color);
        using var image=surface.Snapshot();using var data=image.Encode(SKEncodedImageFormat.Png,100);return new(data.ToArray(),width,height);
    }
    [Theory]
    [InlineData(128,64)]
    [InlineData(64,128)]
    [InlineData(128,128)]
    public void Embedded_logo_package_is_valid_and_fits_centered_without_distortion(int width,int height)
    {
        var logo=Logo(SKColors.Blue,width,height);var file=EmployeeCandidateForm.Template("Logo company",new Dictionary<int,string[]> { [18]=["Female","Male"] },logo);
        using(var stream=new MemoryStream(file))using(var doc=DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(stream,false))
            Assert.Empty(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(doc));
        using var zip=new ZipArchive(new MemoryStream(file));
        using var png=new MemoryStream();zip.GetEntry("xl/media/candidate-logo.png")!.Open().CopyTo(png);Assert.Equal(logo.Bytes,png.ToArray());
        using var xml=zip.GetEntry("xl/drawings/candidate-logo.xml")!.Open();var drawing=XDocument.Load(xml);XNamespace x="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        var ext=drawing.Descendants(x+"ext").Single();var cx=(long)ext.Attribute("cx")!;var cy=(long)ext.Attribute("cy")!;
        Assert.True(cx<=148*9525 && cy<=96*9525);Assert.Equal((double)width/height,(double)cx/cy,5);
        var from=drawing.Descendants(x+"from").Single();Assert.Equal("1",from.Element(x+"col")!.Value);Assert.Equal("1",from.Element(x+"row")!.Value);
        Assert.True((long)from.Element(x+"colOff")!>=0 && (long)from.Element(x+"rowOff")!>=0);
        var values=EmployeeImportWorkbookTests.Cells();Assert.Equal(values[0],EmployeeImportWorkbook.ReadSource(new MemoryStream(EmployeeCandidateFormTests.Filled(file,values))).Rows[0].Cells[0]);
    }
    [Theory]
    [InlineData("127.0.0.1",false)] [InlineData("10.0.0.1",false)] [InlineData("169.254.169.254",false)]
    [InlineData("192.168.1.2",false)] [InlineData("100.64.0.1",false)] [InlineData("::1",false)]
    [InlineData("fc00::1",false)] [InlineData("fe80::1",false)] [InlineData("::ffff:127.0.0.1",false)]
    [InlineData("2001:db8::1",false)] [InlineData("8.8.8.8",true)] [InlineData("2606:4700::1111",true)]
    public void Remote_logo_addresses_must_be_public(string value,bool expected) => Assert.Equal(expected,CandidateFormLogo.IsPublic(IPAddress.Parse(value)));
    [Fact]
    public async Task Missing_logo_is_optional_and_unsafe_logo_locations_return_actionable_error()
    {
        var protection=new EphemeralDataProtectionProvider();
        Assert.Null(await CandidateFormLogo.LoadAsync(null!,protection,1,null,null,default));
        foreach(var url in new[]{"file:///etc/passwd","http://127.0.0.1/logo.png","http://[::1]/logo.png","/uploads/company-logos/../private.png"})
            await Assert.ThrowsAsync<EmployeeRuleException>(()=>CandidateFormLogo.LoadAsync(null!,protection,1,url,null,default));
    }
    [Fact]
    public async Task Normalizing_logo_trims_transparent_padding_and_preserves_shape()
    {
        using var surface=SKSurface.Create(new SKImageInfo(200,200));surface.Canvas.Clear(SKColors.Transparent);
        using var paint=new SKPaint { Color=SKColors.Blue };surface.Canvas.DrawRect(new SKRect(50,75,150,125),paint);
        using var image=surface.Snapshot();using var png=image.Encode(SKEncodedImageFormat.Png,100);
        var normalized=await CandidateFormLogo.PrepareAsync(png.ToArray(),default);Assert.InRange((double)normalized.Width/normalized.Height,1.98,2.02);
        await Assert.ThrowsAnyAsync<Exception>(()=>CandidateFormLogo.PrepareAsync([1,2,3],default));
    }
}
public sealed partial class EmployeeImportTests
{
    [Fact]
    public async Task Candidate_download_embeds_only_active_company_logo_and_rejects_foreign_managed_image()
    {
        await using var db=fixture.NewContext();var seed=await SeedAsync(db);
        var logoA=CandidateFormLogoTests.Logo(SKColors.Blue);var logoB=CandidateFormLogoTests.Logo(SKColors.Red);
        async Task<Guid> SetLogo(long company,ProcessedPicture logo)
        {
            var id=Guid.NewGuid();db.Add(new ProfileImage {Id=id,CompanyId=company,Kind="COMPANY",Content=protection.CreateProtector("HRMS.ProfileImages.v1",id.ToString("N")).Protect(logo.Bytes),Width=logo.Width,Height=logo.Height,CreatedBy=seed.Actor,CreatedAt=DateTimeOffset.UtcNow});
            (await db.Companies.SingleAsync(x=>x.Id==company)).LogoUrl=ProfileImageService.Url(id);await db.SaveChangesAsync();return id;
        }
        await SetLogo(seed.Company,logoA);var foreignId=await SetLogo(seed.ForeignCompany,logoB);
        byte[] Media(byte[] file){using var zip=new ZipArchive(new MemoryStream(file));using var bytes=new MemoryStream();zip.GetEntry("xl/media/candidate-logo.png")!.Open().CopyTo(bytes);return bytes.ToArray();}
        var a=Services(db,seed);var b=Services(db,seed with {Company=seed.ForeignCompany});
        Assert.NotEqual(Convert.ToBase64String(Media(await a.Service.CandidateTemplateAsync(default))),Convert.ToBase64String(Media(await b.Service.CandidateTemplateAsync(default))));
        a.Nav.CanAddEmployees=false;await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>a.Service.CandidateTemplateAsync(default));a.Nav.CanAddEmployees=true;
        (await db.Companies.SingleAsync(x=>x.Id==seed.Company)).LogoUrl=ProfileImageService.Url(foreignId);await db.SaveChangesAsync();
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>a.Service.CandidateTemplateAsync(default));
    }
}
