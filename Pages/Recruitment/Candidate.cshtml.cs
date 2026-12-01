using System.Security.Cryptography;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Recruitment;

[AllowAnonymous, EnableRateLimiting("recruitment-public")]
[RequestSizeLimit(12 * 1024 * 1024)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CandidateModel(
    RecruitmentService service,
    IDataProtectionProvider protection,
    IRecruitmentFileStorage storage,
    IRecruitmentFormConfigService? formConfigService = null,
    HrmsDbContext? db = null
) : PageModel
{
    [BindProperty(SupportsGet = true), Microsoft.AspNetCore.Mvc.ModelBinding.Validation.ValidateNever]
    public string? Token { get; set; } = "";
    [BindProperty] public RecruitmentInput Input { get; set; } = new();
    [BindProperty] public IFormFile? Cv { get; set; }
    [BindProperty] public IFormFile? SignedOfferPdf { get; set; }
    // Only upload forms supply a document category. Questionnaires and offer
    // responses must not inherit implicit required validation for this field.
    [BindProperty] public string? DocumentKind { get; set; } = "CV";
    public CandidateInvitationView? Invitation { get; set; }
    public FormConfigSchema? FormConfig { get; private set; }
    public string? Message { get; set; }
    public bool Finished { get; set; }
    public string CspNonce { get; private set; } = "";

    public List<HrmsLogin.Models.ReferenceValue> References { get; set; } = [];

    public IEnumerable<HrmsLogin.Models.ReferenceValue> Ref(string type) =>
        References.Where(r => r.ReferenceType.TypeCode == type);

    private void Headers()
    {
        CspNonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        HttpContext.Items["CspNonce"] = CspNonce;
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        Response.Headers["Content-Security-Policy"] = $"default-src 'self'; script-src 'self' 'nonce-{CspNonce}'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-src 'self'; object-src 'self'; frame-ancestors 'self';";
    }

    public async Task<IActionResult> OnGetOfferPdfAsync(string? token, bool download = false, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
        if (string.IsNullOrWhiteSpace(token) || token.Length < 32)
            return BadRequest(Loc.T("Invalid or expired invitation link."));

        try
        {
            var (bytes, fileName) = await service.GetCandidateOfferPdfAsync(token, storage, ct);
            if (download)
                return File(bytes, "application/pdf", fileName);
            var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue("inline");
            disposition.SetHttpFileName(fileName);
            Response.Headers.ContentDisposition = disposition.ToString();
            return File(bytes, "application/pdf");
        }
        catch (EmployeeRuleException ex)
        {
            return NotFound(ex.Message);
        }
        catch (FileNotFoundException)
        {
            return NotFound(Loc.T("The offer letter PDF was not found."));
        }
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Headers();
        try
        {
            var isExplicitPreview = string.Equals(Token, "preview", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Request.Query["mode"], "preview", StringComparison.OrdinalIgnoreCase)
                || Request.Query.ContainsKey("preview");

            // Empty, missing, truncated or malformed candidate token must not throw 500 or fall back to interactive preview.
            if (string.IsNullOrWhiteSpace(Token) && !isExplicitPreview && !Request.Query.ContainsKey("mode") && !string.Equals(Request.Query["purpose"], "FILLUP", StringComparison.OrdinalIgnoreCase))
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
                Message = Loc.T("Invalid or expired invitation link. Please check your link or contact HR.");
                return Page();
            }

            if (!string.IsNullOrWhiteSpace(Token) && Token.Length < 32 && !isExplicitPreview)
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
                Message = Loc.T("Invalid or expired invitation link. Please check your link or contact HR.");
                return Page();
            }

            var isPreviewMode = isExplicitPreview
                || (string.IsNullOrWhiteSpace(Token) && (string.Equals(Request.Query["purpose"], "FILLUP", StringComparison.OrdinalIgnoreCase) || Request.Query.ContainsKey("mode")));

            if (isPreviewMode && (string.IsNullOrWhiteSpace(Token) || Token.Length < 32))
            {
                ModelState.Clear();
                var requestedPurpose = Request.Query["purpose"].ToString().ToUpperInvariant();
                var purpose = string.IsNullOrWhiteSpace(requestedPurpose) ? "FILLUP" : requestedPurpose;

                long previewCompanyId = 1;
                // Authenticated HR users can preview their company's form configuration; unauthenticated callers cannot enumerate company IDs.
                var userCompany = User.GetCompanyId();
                if (Request.Query.TryGetValue("companyId", out var cidVal) && long.TryParse(cidVal, out var parsedCid) && parsedCid > 0)
                {
                    if (User.Identity?.IsAuthenticated == true && userCompany.HasValue)
                    {
                        previewCompanyId = userCompany.Value;
                    }
                    else
                    {
                        previewCompanyId = 1;
                    }
                }
                else if (User.Identity?.IsAuthenticated == true && userCompany.HasValue)
                {
                    previewCompanyId = userCompany.Value;
                }

                Invitation = new CandidateInvitationView(
                    purpose,
                    "Candidate Preview",
                    "Senior Software Engineer",
                    "HQ Holdings Sdn Bhd",
                    new RecruitmentInput { PrivacyNoticeVersion = purpose == "FILLUP" ? "RECRUITMENT_FILLUP_V1" : "RECRUITMENT_V1", Status = "NEW" },
                    null,
                    null,
                    null,
                    "Permanent Full-time",
                    0,
                    purpose == "FILLUP" ? "FILLUP_INVITED" : "NEW",
                    null,
                    DateTimeOffset.UtcNow.AddDays(7),
                    1,
                    new(),
                    CompanyId: previewCompanyId,
                    IsPreview: false);
                Input = Invitation.Input;
                References = db != null
                    ? await db.ReferenceValues.AsNoTracking().Include(r => r.ReferenceType)
                        .Where(r => r.DeletedAt == null && r.IsActive && (r.CompanyId == null || r.CompanyId == previewCompanyId) && new[] { "EDUCATION_LEVEL", "GENDER", "RACE", "RELIGION", "NATIONALITY", "MARITAL_STATUS", "TAX_RESIDENCY", "RELATIONSHIP", "BANK" }.Contains(r.ReferenceType.TypeCode))
                        .OrderBy(r => r.SortOrder).ToListAsync(ct)
                    : [];
                var formCode = (purpose == "OFFER") ? "offer" : (purpose == "APPLICATION") ? "apply" : "fillup";
                FormConfig = formConfigService != null
                    ? await formConfigService.GetFormConfigAsync(previewCompanyId, formCode, ct)
                    : RecruitmentFormConfigService.GetDefaultSchema(formCode);
            }
            else
            {
                Invitation = await service.CandidateViewAsync(Token, protection, ct);
                Input = Invitation.Input;
                References = await service.CandidateReferencesAsync(Token, protection, ct);
                var formCode = (Invitation.Purpose == "OFFER") ? "offer" : (Invitation.Purpose == "APPLICATION") ? "apply" : "fillup";
                FormConfig = formConfigService != null
                    ? await formConfigService.GetFormConfigAsync(Invitation.CompanyId, formCode, ct)
                    : RecruitmentFormConfigService.GetDefaultSchema(formCode);
            }

            if (Invitation.Purpose is "FILLUP")
            {
                if (Input.EmergencyContacts.Count == 0)
                    Input.EmergencyContacts.Add(new EmergencyContactInput { IsPrimary = true });
                if (Input.Dependants.Count == 0)
                    Input.Dependants.Add(new DependantInput());
                if (string.IsNullOrWhiteSpace(Input.BankAccountHolderName) && !string.IsNullOrWhiteSpace(Input.FullName))
                    Input.BankAccountHolderName = Input.FullName;
                if (string.IsNullOrWhiteSpace(Input.BankName) && Input.BankId.HasValue)
                    Input.BankName = References.FirstOrDefault(r => r.Id == Input.BankId.Value)?.ValueName;
                if (Input.References.Count == 0)
                {
                    Input.References.Add(new RefereeInput());
                    Input.References.Add(new RefereeInput());
                }
                if (Input.FamilyMembers.Count == 0)
                {
                    Input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Father" });
                    Input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Mother" });
                    Input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Spouse" });
                }
                if (Input.LanguagesProficiency.Count == 0)
                {
                    Input.LanguagesProficiency.Add(new() { Language = "Bahasa Malaysia", WrittenRating = 2, SpokenRating = 2 });
                    Input.LanguagesProficiency.Add(new() { Language = "English Language", WrittenRating = 2, SpokenRating = 2 });
                    Input.LanguagesProficiency.Add(new() { Language = "Other", WrittenRating = 3, SpokenRating = 3 });
                }
                if (Input.Education.Count == 0)
                {
                    Input.Education.Add(new EducationInput());
                }
                if (Input.Employment.Count == 0)
                {
                    Input.Employment.Add(new EmploymentInput());
                }
                if (Input.ProfessionalMemberships.Count == 0)
                {
                    Input.ProfessionalMemberships.Add(new ProfessionalMembershipInput());
                }
            }
        }
        catch (EmployeeRuleException e) { ModelState.AddModelError("", e.Message); }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string operation, CancellationToken ct)
    {
        Headers();
        try
        {
            var isExplicitPreview = string.Equals(Token, "preview", StringComparison.OrdinalIgnoreCase)
                || string.Equals(Request.Query["mode"], "preview", StringComparison.OrdinalIgnoreCase)
                || Request.Query.ContainsKey("preview");

            // Empty, missing, truncated or malformed candidate token must not throw 500 or fall back to interactive preview.
            if (string.IsNullOrWhiteSpace(Token) && !isExplicitPreview && !Request.Query.ContainsKey("mode") && !string.Equals(Request.Query["purpose"], "FILLUP", StringComparison.OrdinalIgnoreCase))
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
                Message = Loc.T("Invalid or expired invitation link. Please check your link or contact HR.");
                ModelState.AddModelError(string.Empty, Loc.T("Invalid or expired invitation link."));
                return Page();
            }

            if (!string.IsNullOrWhiteSpace(Token) && Token.Length < 32 && !isExplicitPreview)
            {
                Response.StatusCode = StatusCodes.Status400BadRequest;
                Message = Loc.T("Invalid or expired invitation link. Please check your link or contact HR.");
                ModelState.AddModelError(string.Empty, Loc.T("Invalid or expired invitation link."));
                return Page();
            }

            var isPreviewMode = isExplicitPreview
                || (string.IsNullOrWhiteSpace(Token) && (string.Equals(Request.Query["purpose"], "FILLUP", StringComparison.OrdinalIgnoreCase) || Request.Query.ContainsKey("mode")));

            if (isPreviewMode && (string.IsNullOrWhiteSpace(Token) || Token.Length < 32))
            {
                ModelState.Remove("Token");
                ModelState.Remove("Input.RowVersion");
                ModelState.Remove("Input.Status");

                var postedInput = Input;
                await OnGetAsync(ct);
                Input = postedInput;
                if (Invitation != null)
                {
                    Invitation = Invitation with { Input = postedInput };
                }

                Response.StatusCode = StatusCodes.Status403Forbidden;
                Message = Loc.T("Submissions and drafts are disabled in preview mode.");
                ModelState.AddModelError(string.Empty, Loc.T("Submissions and drafts are disabled in preview mode."));
                return Page();
            }

            Invitation = await service.CandidateViewAsync(Token, protection, ct);
            var formCode = (Invitation.Purpose == "OFFER") ? "offer" : (Invitation.Purpose == "APPLICATION") ? "apply" : "fillup";
            FormConfig = formConfigService != null
                ? await formConfigService.GetFormConfigAsync(Invitation.CompanyId, formCode, ct)
                : RecruitmentFormConfigService.GetDefaultSchema(formCode);
            if (Invitation.IsPreview)
            {
                Response.StatusCode = StatusCodes.Status403Forbidden;
                Input = Invitation.Input;
                ModelState.Clear();
                throw new EmployeeRuleException(Loc.T("Submissions and drafts are disabled in preview mode."));
            }
            References = await service.CandidateReferencesAsync(Token, protection, ct);
            // Status belongs to HR's shared model, not to any public form.
            ModelState.Remove("Input.Status");
            if (Invitation.Purpose != "FILLUP")
            {
                foreach (var key in ModelState.Keys.Where(k => k.StartsWith("Input.TechnicalRatings", StringComparison.Ordinal)).ToArray())
                    ModelState.Remove(key);
            }
            if (Invitation.Purpose is "APPLICATION" or "FILLUP") RecruitmentPublicValidation.IgnoreUnusedRows(Input, ModelState);
            if (operation is "education" or "employment" or "referee" or "emergency" or "dependant" or "sibling" or "child" or "membership" or "relative" or "directorship")
            {
                if (Invitation.Purpose is not ("APPLICATION" or "FILLUP"))
                    throw new EmployeeRuleException(Loc.T("This action is unavailable."));
                var atLimit = operation switch
                {
                    "education" => Input.Education.Count >= 30,
                    "employment" => Input.Employment.Count >= 30,
                    "referee" => Input.References.Count >= 20,
                    "emergency" => Input.EmergencyContacts.Count >= 10,
                    "dependant" => Input.Dependants.Count >= 20,
                    "sibling" => Input.FamilyMembers.Count >= 30,
                    "child" => Input.FamilyMembers.Count >= 30,
                    "membership" => Input.ProfessionalMemberships.Count >= 20,
                    "relative" => Input.OtherInfo.Relatives.Count >= 20,
                    "directorship" => Input.OtherInfo.Directorships.Count >= 20,
                    _ => true,
                };
                if (atLimit)
                    throw new EmployeeRuleException(Loc.T("The repeating-section limit has been reached."));
                if (operation == "education")
                    Input.Education.Add(new());
                else if (operation == "employment")
                    Input.Employment.Add(new());
                else if (operation == "emergency")
                    Input.EmergencyContacts.Add(new());
                else if (operation == "dependant")
                    Input.Dependants.Add(new());
                else if (operation == "sibling")
                    Input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Sibling" });
                else if (operation == "child")
                    Input.FamilyMembers.Add(new FamilyMemberInput { MemberType = "Child" });
                else if (operation == "membership")
                    Input.ProfessionalMemberships.Add(new());
                else if (operation == "relative")
                    Input.OtherInfo.Relatives.Add(new());
                else if (operation == "directorship")
                    Input.OtherInfo.Directorships.Add(new());
                else
                    Input.References.Add(new());

                await service.SubmitCandidateAsync(Token, Input, "draft", protection, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
                var updatedView = await service.CandidateViewAsync(Token, protection, ct);
                Input.RowVersion = updatedView.Input.RowVersion;
                ModelState.Clear();
                return Page();
            }
            var uploaded = false;
            if (Invitation.Purpose is ("APPLICATION" or "FILLUP") && Cv is not null)
            {
                if((DocumentKind??"").Trim().ToUpperInvariant() is not ("CV" or "SUPPORTING"))
                    throw new RecruitmentFieldRuleException(nameof(DocumentKind),Loc.T("Choose whether this file is the current CV or a supporting document."));
                var file = await storage.StoreAsync(Cv, ct);
                try
                {
                    await service.AddCandidateDocumentAsync(Token, file, DocumentKind, ct);
                }
                catch
                {
                    storage.RemoveUncommitted(file.Key);
                    throw;
                }
                uploaded = true;
            }
            if (operation == "upload")
            {
                if (!uploaded)
                    throw new EmployeeRuleException(Loc.T("Choose your CV or supporting document first."));
                await service.SubmitCandidateAsync(
                    Token,
                    Input,
                    "draft",
                    protection,
                    HttpContext.Connection.RemoteIpAddress?.ToString(),
                    ct
                );
                Invitation = await service.CandidateViewAsync(Token, protection, ct);
                Input = Invitation.Input;
                ModelState.Clear();
                Message =
                    Loc.T("Document uploaded and your draft was saved. Complete your details, then submit the application.");
            }
            else
            {
                if (Invitation.Purpose is "APPLICATION" or "FILLUP")
                {
                    if (operation == "submit") RecruitmentPublicValidation.ValidateSubmission(Input, Invitation.Purpose == "FILLUP", FormConfig, ModelState);
                }
                else if (Invitation.Purpose == "OFFER" && operation == "decline" && string.IsNullOrWhiteSpace(Input.Reason))
                {
                    ModelState.AddModelError("Input.Reason", Loc.T("Enter a reason for declining the offer."));
                }
                else if ((Invitation.Purpose == "OFFER" && operation == "accept") || (Invitation.Purpose == "OFFER_REUPLOAD" && operation == "reupload-signed"))
                {
                    if (SignedOfferPdf == null || SignedOfferPdf.Length == 0)
                        ModelState.AddModelError(nameof(SignedOfferPdf), Loc.T("Upload your signed Offer Letter PDF before submitting."));
                }
                RecruitmentPublicValidation.NormalizeBindingErrors(ModelState);
                if (operation != "draft" && !ModelState.IsValid) return Page();

                StoredRecruitmentFile? storedSignedPdf = null;
                if ((Invitation.Purpose == "OFFER" && operation == "accept") || (Invitation.Purpose == "OFFER_REUPLOAD" && operation == "reupload-signed"))
                {
                    storedSignedPdf = await storage.StoreOfferPdfAsync(SignedOfferPdf!, ct);
                }

                CandidateSubmitResult result;
                try
                {
                    result = await service.SubmitCandidateAsync(Token, Input, operation, protection, HttpContext.Connection.RemoteIpAddress?.ToString(), ct, storedSignedPdf);
                }
                catch
                {
                    if (storedSignedPdf != null) storage.RemoveUncommitted(storedSignedPdf.Key);
                    throw;
                }
                if (operation == "accept" && !string.IsNullOrWhiteSpace(result.NextToken))
                {
                    return RedirectToPage("/Recruitment/Candidate", new { token = result.NextToken });
                }
                Finished = operation != "draft";
                Message = Finished
                    ? (Invitation.Purpose == "FILLUP"
                        ? Loc.T("Thank you! Your employment application form has been successfully submitted to HR. Your response has been recorded, and HR will review your submission before arranging an interview.")
                        : Invitation.Purpose == "OFFER_REUPLOAD"
                        ? Loc.T("Thank you! Your updated signed Offer Letter PDF has been uploaded to HR. A confirmation email has been sent to your personal email address.")
                        : Invitation.Purpose == "OFFER"
                        ? (operation == "decline"
                            ? Loc.T("Thank you. Your offer response has been recorded. You may close this page.")
                            : Loc.T("Thank you for accepting the employment offer! Your signed offer letter PDF and acceptance have been recorded, and a confirmation email has been sent to your personal email address."))
                        : Loc.T("Thank you. Your response has been recorded. You may close this page."))
                    : Loc.T("Draft saved. You can return using this private link before it expires.");
                if(!Finished){var current=await service.CandidateViewAsync(Token,protection,ct);Input.RowVersion=current.Input.RowVersion;ModelState.Remove("Input.RowVersion");}
            }
        }
        catch (Exception e) when (e is EmployeeRuleException or DbUpdateException)
        {
            if (e is RecruitmentFieldRuleException fieldError) ModelState.AddModelError(fieldError.Field, fieldError.Message);
            else RecruitmentPublicValidation.AddRuleError(ModelState, e is EmployeeRuleException ? e.Message : Loc.T("This application changed. Please reload your invitation and try again."));
            RecruitmentPublicValidation.NormalizeBindingErrors(ModelState);
            try { Invitation=await service.CandidateViewAsync(Token,protection,ct); } catch (EmployeeRuleException) { }
        }
        return Page();
    }

}
