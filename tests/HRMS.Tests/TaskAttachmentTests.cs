using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HRMS.Tests;

public sealed class TaskAttachmentTests
{
    private static readonly TaskAttachmentLimits Limits = new(10, 3, 20);
    private static readonly AppraisalTask Assigned = new() { Id = 12, CompanyId = 7, EmployeeId = 11, AssignerId = 15 };
    private static readonly HashSet<long> Nobody = [];

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(11)]
    public void Enforces_each_file_limit(long size)
    {
        var error = Assert.Throws<TaskAttachmentException>(() => TaskAttachmentPolicy.ValidateBatch([size], Limits));
        Assert.Equal("validation", error.Code);
    }

    [Fact]
    public void Enforces_total_size_and_active_task_count()
    {
        TaskAttachmentPolicy.ValidateBatch([10, 10], Limits);
        TaskAttachmentPolicy.ValidateCount(2, 1, Limits);
        Assert.Throws<TaskAttachmentException>(() => TaskAttachmentPolicy.ValidateBatch([8, 8, 8], Limits));
        Assert.Throws<TaskAttachmentException>(() => TaskAttachmentPolicy.ValidateBatch([1, 1, 1, 1], Limits));
        Assert.Throws<TaskAttachmentException>(() => TaskAttachmentPolicy.ValidateCount(2, 2, Limits));
    }

    [Theory]
    [InlineData("report.pdf.EXE")]
    [InlineData("C:\\downloads\\report.ps1. ")]
    [InlineData("report.JS")]
    [InlineData("run.sh")]
    public void Default_policy_blocks_script_extensions(string name)
    {
        var denied = TaskAttachmentPolicy.DeniedExtensions(new ConfigurationBuilder().Build());
        Assert.Equal("blocked", Assert.Throws<TaskAttachmentException>(() => TaskAttachmentPolicy.ValidateName(name, denied)).Code);
    }

    [Fact]
    public void Configured_policy_and_content_signatures_do_not_trust_browser_metadata()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["KpiAppraisal:Tasks:DeniedExtensions:0"] = "zip",
            ["KpiAppraisal:Tasks:MaxFilesPerTask"] = "6"
        }).Build();
        Assert.Equal(6, TaskAttachmentPolicy.Limits(config).MaxFiles);
        Assert.Throws<TaskAttachmentException>(() => TaskAttachmentPolicy.ValidateName("archive.zip", TaskAttachmentPolicy.DeniedExtensions(config)));
        Assert.Equal("blocked", Assert.Throws<TaskAttachmentException>(() => TaskAttachmentPolicy.Inspect("fake.png", "MZ"u8)).Code);
        Assert.Equal("pdf", TaskAttachmentPolicy.Inspect("report.data", "%PDF-1.7"u8).Preview);
        Assert.Equal("text", TaskAttachmentPolicy.Inspect("report.csv", "A,B\n1,2"u8).Preview);
        Assert.Null(TaskAttachmentPolicy.Inspect("fake.jpeg", "<html><script></script></html>"u8).Preview);
        Assert.Null(TaskAttachmentPolicy.Inspect("design.svg", "<svg></svg>"u8).Preview);
        Assert.Equal("report.pdf", TaskAttachmentPolicy.SafeFileName("..\\incoming\\report\u202e.pdf"));
        Assert.EndsWith(".pdf", TaskAttachmentPolicy.SafeFileName(new string('r', 200) + ".pdf"));
    }

    [Fact]
    public void Read_access_requires_company_and_owner_assigner_reporting_or_sensitive_hr_grant()
    {
        Assert.True(TaskAttachmentPolicy.CanRead(Actor("my-tasks", 11), Assigned, Nobody));
        Assert.True(TaskAttachmentPolicy.CanRead(Actor("team-tasks", 15), Assigned, Nobody));
        Assert.True(TaskAttachmentPolicy.CanRead(Actor("team-tasks", 22), Assigned, new HashSet<long> { 11 }));
        Assert.True(TaskAttachmentPolicy.CanRead(Actor("staff-scorecard", null, sensitive: true), Assigned, Nobody));
        Assert.False(TaskAttachmentPolicy.CanRead(Actor("staff-scorecard", null), Assigned, Nobody));
        Assert.False(TaskAttachmentPolicy.CanRead(Actor("team-tasks", 22), Assigned, Nobody));
        Assert.False(TaskAttachmentPolicy.CanRead(Actor("my-tasks", 22), Assigned, Nobody));
        Assert.False(TaskAttachmentPolicy.CanRead(Actor("my-tasks", 11) with { CompanyId = 8 }, Assigned, Nobody));
    }

    [Fact]
    public void Upload_and_remove_require_correct_actor_kind_edit_right_and_unapproved_task()
    {
        var owner = Actor("my-tasks", 11, edit: true);
        var supervisor = Actor("team-tasks", 15, edit: true);
        var submission = new TaskAttachment { UploadedBy = owner.UserId, Kind = TaskAttachmentPolicy.Submission };
        Assert.True(TaskAttachmentPolicy.CanUpload(owner, Assigned, TaskAttachmentPolicy.Submission));
        Assert.True(TaskAttachmentPolicy.CanUpload(supervisor, Assigned, TaskAttachmentPolicy.Material));
        Assert.False(TaskAttachmentPolicy.CanUpload(owner, Assigned, TaskAttachmentPolicy.Material));
        Assert.False(TaskAttachmentPolicy.CanUpload(supervisor, Assigned, TaskAttachmentPolicy.Submission));
        Assert.False(TaskAttachmentPolicy.CanUpload(Actor("my-tasks", 11), Assigned, TaskAttachmentPolicy.Submission));
        Assert.False(TaskAttachmentPolicy.CanUpload(Actor("team-tasks", 22, edit: true), Assigned, TaskAttachmentPolicy.Material));
        Assert.True(TaskAttachmentPolicy.CanRemove(owner, Assigned, submission));
        Assert.False(TaskAttachmentPolicy.CanRemove(supervisor, Assigned, submission));
        Assert.False(TaskAttachmentPolicy.CanRemove(owner with { UserId = 88 }, Assigned, submission));
        Assert.False(TaskAttachmentPolicy.CanRemove(owner, new() { CompanyId = 7, EmployeeId = 11, AssignerId = 15, Status = "APPROVED" }, submission));
        var personal = new AppraisalTask { CompanyId = 7, EmployeeId = 11 };
        Assert.True(TaskAttachmentPolicy.CanUpload(owner, personal, TaskAttachmentPolicy.Material));
        Assert.False(TaskAttachmentPolicy.CanRead(Actor("team-tasks", 15), personal, new HashSet<long> { 11 }));
    }

    [Fact]
    public void Signed_download_url_rejects_other_accounts_tenants_tampering_and_expired_links()
    {
        var provider = new EphemeralDataProtectionProvider();
        var links = new TaskAttachmentLinks(provider);
        var owner = Actor("my-tasks", 11);
        var token = links.Issue(owner, 12);
        Assert.Equal(12L, links.Read(owner, token));
        Assert.Null(links.Read(owner with { UserId = 88 }, token));
        Assert.Null(links.Read(owner with { CompanyId = 8 }, token));
        Assert.Null(links.Read(owner, token.Insert(5, "tampered")));
        var expired = provider.CreateProtector("HRMS.TaskAttachments.Download.v1").ToTimeLimitedDataProtector()
            .Protect(FormattableString.Invariant($"{owner.UserId}:{owner.CompanyId}:12"), DateTimeOffset.UtcNow.AddMinutes(-6));
        Assert.Null(links.Read(owner, expired));
    }

    [Fact]
    public void Superseded_submissions_stay_in_history_but_soft_deleted_files_are_excluded()
    {
        var old = new TaskAttachment { Id = 1, Kind = TaskAttachmentPolicy.Submission, Version = 1 };
        var material = new TaskAttachment { Id = 2, Kind = TaskAttachmentPolicy.Material, Version = 1 };
        var removed = new TaskAttachment { Id = 3, Kind = TaskAttachmentPolicy.Submission, Version = 1, DeletedAt = DateTimeOffset.UtcNow };
        TaskAttachmentPolicy.Supersede([old, material, removed], DateTimeOffset.UtcNow);
        var replacement = new TaskAttachment { Id = 4, Kind = TaskAttachmentPolicy.Submission, Version = 2 };
        var files = new[] { old, material, removed, replacement }.AsQueryable();
        Assert.Equal(new long[] { 2, 4 }, TaskAttachmentPolicy.Listed(files, false).Select(file => file.Id));
        Assert.Equal(new long[] { 1, 2, 4 }, TaskAttachmentPolicy.Listed(files, true).Select(file => file.Id));
        Assert.Null(old.DeletedAt);
        Assert.NotNull(old.SupersededAt);
        Assert.Null(material.SupersededAt);
    }

    private static AppraisalActor Actor(string slug, long? employee, bool edit = false, bool sensitive = false) =>
        new(employee ?? 100, employee, 7, new(1, slug, slug, slug, "KPI & Appraisal",
            edit, edit, false, false, false, sensitive, slug switch { "team-tasks" => "TEAM", "my-tasks" => "SELF", _ => "COMPANY" }));
}
