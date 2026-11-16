using HrmsLogin.Services;

namespace HrmsLogin.Models;

public sealed class CandidateFormReviewViewModel
{
    public required RecruitmentInput Input { get; init; }
    public List<ApplicantEmergencyContact> EmergencyContacts { get; init; } = [];
    public List<ApplicantDocument> Documents { get; init; } = [];
    public long? CurrentCvDocumentId { get; init; }
    public required Func<long?, string?> ResolveReferenceName { get; init; }
    public Func<ApplicantDocument, HrmsLogin.Pages.Dashboard.RecruitmentModel.DocumentDisplay>? ResolveDocumentDisplay { get; init; }
    public bool ShowSensitiveDetails { get; init; } = true;
    public bool ShowDocumentsSection { get; init; } = true;
    public bool CanOpenNonCvDocuments { get; init; } = true;
    public bool ShowPreInterviewQuestionnaire { get; init; } = true;
    public bool ShowIdentityBankAndEmergencyCards { get; init; } = true;
    public bool ConversionDataOnly { get; init; }
    public bool AlwaysShowRatings { get; init; }
    public string DocumentsHeading { get; init; } = "Documents";
}

public sealed class CandidateReviewLoadResult
{
    public required RecruitmentInput Input { get; init; }
    public List<ApplicantEmergencyContact> EmergencyContacts { get; init; } = [];
    public List<ApplicantDocument> Documents { get; init; } = [];
    public long? CurrentCvDocumentId { get; init; }
    public ApplicantFillUpForm? FillUpForm { get; init; }
    public List<ApplicantFillUpSubmission> Submissions { get; init; } = [];
    public string? DecryptionError { get; init; }
}
