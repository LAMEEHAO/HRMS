using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentMergeIntegrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Theory]
    [InlineData("Production", true, false)]
    [InlineData("Development", false, false)]
    [InlineData("Development", true, true)]
    public async Task Scanner_fallback_requires_development_and_explicit_opt_in(string environment, bool optIn, bool expected)
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        { ["Recruitment:Files:AllowValidatedDownloadsWithoutScanner"]=optIn.ToString() }).Build();
        Assert.Equal(expected,await new CommandRecruitmentFileScanner(config,new TestEnvironment { EnvironmentName=environment }).IsCleanAsync("unused.pdf",CancellationToken.None));
    }

    [Fact]
    public void Existing_interview_workflow_remains_the_default_with_optional_direct_flow()
    {
        using var db=fixture.NewContext();
        Assert.True(new RecruitmentSettings(db,new ConfigurationBuilder().Build()).RequireFillUpBeforeInterview);
        Assert.False(new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        { ["Recruitment:RequireFillUpBeforeInterview"]="false" }).Build()).RequireFillUpBeforeInterview);
    }

    [Fact]
    public async Task Shared_documents_restore_on_another_machine_and_cleanup_both_copies()
    {
        var folder=Directory.CreateTempSubdirectory("hrms-shared-document-test-").FullName;
        using var db=fixture.NewContext();
        var options=(DbContextOptions<HrmsDbContext>)db.GetService<IDbContextOptions>();
        LocalRecruitmentFileStorage Storage(string name) => new(new TestEnvironment { ContentRootPath=Path.Combine(folder,name) },
            new ConfigurationBuilder().Build(),new CleanScanner(),options);
        var first=Storage("first"); var second=Storage("second");
        StoredRecruitmentFile? stored=null;
        var bytes="%PDF-1.4\nShared candidate CV\n%%EOF"u8.ToArray();
        try
        {
            var input=new FormFile(new MemoryStream(bytes),0,bytes.Length,"CV","candidate résumé.pdf")
            { Headers=new HeaderDictionary(),ContentType="application/pdf" };
            stored=await first.StoreAsync(input,CancellationToken.None);
            Assert.True(second.Exists(stored.Key));
            Assert.True(await second.ScanAsync(stored.Key,CancellationToken.None));
            using (var read = second.Read(stored.Key))
            using (var buffer = new MemoryStream())
            {
                await read.CopyToAsync(buffer);
                Assert.Equal(bytes, buffer.ToArray());
            }
            second.RemoveUncommitted(stored.Key);
            Assert.False(second.Exists(stored.Key));
        }
        finally
        {
            if(stored!=null)first.RemoveUncommitted(stored.Key);
            Directory.Delete(folder,true);
        }
    }

    private sealed class CleanScanner : IRecruitmentFileScanner
    { public Task<bool> IsCleanAsync(string path,CancellationToken ct)=>Task.FromResult(true); }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; }="Development";
        public string ApplicationName { get; set; }="HRMS.Tests";
        public string ContentRootPath { get; set; }=Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; }=new NullFileProvider();
        public string WebRootPath { get; set; }="";
        public IFileProvider WebRootFileProvider { get; set; }=new NullFileProvider();
    }
}
