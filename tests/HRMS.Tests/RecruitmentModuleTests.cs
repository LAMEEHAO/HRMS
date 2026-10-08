using HrmsLogin.Services;
using Xunit;

namespace HrmsLogin.Tests;

public sealed class RecruitmentModuleTests
{
    [Fact]
    public void CanMoveApplication_AllowsShortlistedToInterviewDirectly()
    {
        Assert.True(RecruitmentRules.CanMoveApplication("SHORTLISTED", "INTERVIEW"));
    }

    [Fact]
    public void CanMoveApplication_AllowsReadyForInterviewToInterview()
    {
        Assert.True(RecruitmentRules.CanMoveApplication("READY_FOR_INTERVIEW", "INTERVIEW"));
    }

    [Fact]
    public void PublicApplicationInput_MapsCleanlyToRecruitmentInput()
    {
        var input = new PublicApplicationInput
        {
            FullName = "Jane Candidate",
            PersonalEmail = "jane@example.com",
            MobileNo = "+60123456789",
            ExpectedSalary = 5000m,
            DataConsent = true
        };

        var recruitmentInput = input.ToRecruitmentInput();

        Assert.Equal("Jane Candidate", recruitmentInput.FullName);
        Assert.Equal("jane@example.com", recruitmentInput.PersonalEmail);
        Assert.Equal("+60123456789", recruitmentInput.MobileNo);
        Assert.Equal(5000m, recruitmentInput.ExpectedSalary);
        Assert.True(recruitmentInput.DataConsent);
    }

    [Fact]
    public void ApplicationDecisionInput_MapsCleanlyToWorkflowInput()
    {
        var input = new ApplicationDecisionInput
        {
            ApplicationId = 42,
            RowVersion = "AAAA",
            Action = "OFFER",
            Notes = "Approved by hiring team",
            SendRejectionEmail = false
        };

        var workflowInput = input.ToWorkflowInput();

        Assert.Equal(42, workflowInput.ApplicationId);
        Assert.Equal("AAAA", workflowInput.RowVersion);
        Assert.Equal("OFFER", workflowInput.Action);
        Assert.Equal("Approved by hiring team", workflowInput.Notes);
        Assert.False(workflowInput.SendRejectionEmail);
    }

    [Fact]
    public void GetDocumentDisplay_DetectsMissingFileCorrectly()
    {
        var doc = new Models.ApplicantDocument
        {
            Id = 87,
            ApplicationId = 157,
            FileObjectKey = "18af453e22584e17879904fad25abdf1.pdf",
            Metadata = "{\"kind\":\"CV\",\"fileName\":\"Lam Ee Hao CV.pdf\",\"contentType\":\"application/pdf\",\"scan\":\"clean\"}",
            Checksum = "A7E81B56E711CC44FE523E527E5B0E3D4FC208DC240A9E2A90DA85E8BDDEB296",
            UploadedAt = DateTimeOffset.UtcNow
        };

        var mockStorage = new MockMissingFileStorage();
        var display = Pages.Dashboard.RecruitmentModel.GetDocumentDisplay(doc, mockStorage);

        Assert.Equal("Lam Ee Hao CV.pdf", display.FileName);
        Assert.Equal("CV", display.Kind);
        Assert.True(display.IsClean);
        Assert.False(display.Exists);
    }

    [Fact]
    public void GetDocumentDisplay_DetectsExistingFileCorrectly()
    {
        var doc = new Models.ApplicantDocument
        {
            Id = 88,
            ApplicationId = 158,
            FileObjectKey = "18af453e22584e17879904fad25abdf1.pdf",
            Metadata = "{\"kind\":\"CV\",\"fileName\":\"Existing CV.pdf\",\"contentType\":\"application/pdf\",\"scan\":\"clean\"}",
            Checksum = "A7E81B56E711CC44FE523E527E5B0E3D4FC208DC240A9E2A90DA85E8BDDEB296",
            UploadedAt = DateTimeOffset.UtcNow
        };

        var mockStorage = new MockExistingFileStorage();
        var display = Pages.Dashboard.RecruitmentModel.GetDocumentDisplay(doc, mockStorage);

        Assert.Equal("Existing CV.pdf", display.FileName);
        Assert.True(display.Exists);
    }

    private sealed class MockMissingFileStorage : IRecruitmentFileStorage
    {
        public bool Exists(string key) => false;
        public Stream Read(string key) => throw new FileNotFoundException();
        public void RemoveUncommitted(string key) { }
        public Task<bool> ScanAsync(string key, CancellationToken ct) => Task.FromResult(false);
        public Task<StoredRecruitmentFile> StoreAsync(Microsoft.AspNetCore.Http.IFormFile file, CancellationToken ct) => throw new NotImplementedException();
    }

    private sealed class MockExistingFileStorage : IRecruitmentFileStorage
    {
        public bool Exists(string key) => true;
        public Stream Read(string key) => new MemoryStream();
        public void RemoveUncommitted(string key) { }
        public Task<bool> ScanAsync(string key, CancellationToken ct) => Task.FromResult(true);
        public Task<StoredRecruitmentFile> StoreAsync(Microsoft.AspNetCore.Http.IFormFile file, CancellationToken ct) => throw new NotImplementedException();
    }
}
