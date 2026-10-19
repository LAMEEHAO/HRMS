using System.Security.Cryptography;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Recruitment;

[AllowAnonymous, EnableRateLimiting("recruitment-public")]
[RequestSizeLimit(6 * 1024 * 1024)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CandidateModel(
    RecruitmentService service,
    IDataProtectionProvider protection,
    IRecruitmentFileStorage storage,
    IRecruitmentFormConfigService? formConfigService = null
) : PageModel
{
    [BindProperty(SupportsGet = true)] public string Token { get; set; } = "";
    [BindProperty] public RecruitmentInput Input { get; set; } = new();
    [BindProperty] public IFormFile? Cv { get; set; }
    // Only upload forms supply a document category. Questionnaires and offer
    // responses must not inherit implicit required validation for this field.
    [BindProperty] public string? DocumentKind { get; set; } = "CV";
    public CandidateInvitationView? Invitation { get; set; }
    public FormConfigSchema? FormConfig { get; private set; }
    public string? Message { get; set; }
    public bool Finished { get; set; }
    public List<HrmsLogin.Models.ReferenceValue> References { get; set; } = [];

    public IEnumerable<HrmsLogin.Models.ReferenceValue> Ref(string type) =>
        References.Where(r => r.ReferenceType.TypeCode == type);

    private void Headers()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["X-Frame-Options"] = "DENY";
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Headers();
        try
        {
            Invitation = await service.CandidateViewAsync(Token, protection, ct);
            Input = Invitation.Input;
            References = await service.CandidateReferencesAsync(Token, protection, ct);
            var formCode = Invitation.Purpose == "OFFER" ? "offer" : Invitation.Purpose == "PREHIRE" ? "prehire" : "fillup";
            FormConfig = formConfigService != null
                ? await formConfigService.GetFormConfigAsync(Invitation.CompanyId, formCode, ct)
                : RecruitmentFormConfigService.GetDefaultSchema(formCode);
            if (Invitation.Purpose == "PREHIRE")
            {
                if (Input.EmergencyContacts.Count == 0)
                    Input.EmergencyContacts.Add(new EmergencyContactInput { IsPrimary = true });
                if (Input.Dependants.Count == 0)
                    Input.Dependants.Add(new DependantInput());
                if (string.IsNullOrWhiteSpace(Input.BankAccountHolderName))
                    Input.BankAccountHolderName = Invitation.Name;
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
            Invitation = await service.CandidateViewAsync(Token, protection, ct);
            var formCode = Invitation.Purpose == "OFFER" ? "offer" : Invitation.Purpose == "PREHIRE" ? "prehire" : "fillup";
            FormConfig = formConfigService != null
                ? await formConfigService.GetFormConfigAsync(Invitation.CompanyId, formCode, ct)
                : RecruitmentFormConfigService.GetDefaultSchema(formCode);
            if (Invitation.IsPreview)
            {
                Response.StatusCode=StatusCodes.Status403Forbidden;
                Input=Invitation.Input;ModelState.Clear();
                throw new EmployeeRuleException("Submissions and drafts are disabled in preview mode.");
            }
            References = await service.CandidateReferencesAsync(Token, protection, ct);
            // Status belongs to HR's shared model, not to any public form.
            ModelState.Remove("Input.Status");
            if (Invitation.Purpose is "APPLICATION" or "FILLUP" or "PREHIRE") RecruitmentPublicValidation.IgnoreUnusedRows(Input, ModelState);
            if (Invitation.Purpose == "FILLUP" && (operation is not ("draft" or "submit") || Cv != null))
                throw new EmployeeRuleException("Your application details and documents are already on file. Use Save draft or Submit to HR for the pre-interview questionnaire.");
            if (operation is "education" or "employment" or "referee" or "emergency" or "dependant")
            {
                if (Invitation.Purpose is not ("APPLICATION" or "FILLUP" or "PREHIRE"))
                    throw new EmployeeRuleException("This action is unavailable.");
                var atLimit = operation switch
                {
                    "education" => Input.Education.Count >= 30,
                    "employment" => Input.Employment.Count >= 30,
                    "referee" => Input.References.Count >= 20,
                    "emergency" => Input.EmergencyContacts.Count >= 10,
                    "dependant" => Input.Dependants.Count >= 20,
                    _ => true,
                };
                if (atLimit)
                    throw new EmployeeRuleException("The repeating-section limit has been reached.");
                if (operation == "education")
                    Input.Education.Add(new());
                else if (operation == "employment")
                    Input.Employment.Add(new());
                else if (operation == "emergency")
                    Input.EmergencyContacts.Add(new());
                else if (operation == "dependant")
                    Input.Dependants.Add(new());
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
                    throw new RecruitmentFieldRuleException(nameof(DocumentKind),"Choose whether this file is the current CV or a supporting document.");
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
                    throw new EmployeeRuleException("Choose your CV or supporting document first.");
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
                    "Document uploaded and your draft was saved. Complete your details, then submit the application.";
            }
            else
            {
                if (Invitation.Purpose is "APPLICATION" or "FILLUP")
                {
                    if (operation == "submit") RecruitmentPublicValidation.ValidateSubmission(Input, Invitation.Purpose == "FILLUP", ModelState);
                }
                else if (Invitation.Purpose == "PREHIRE" && operation == "submit")
                {
                    RecruitmentPublicValidation.ValidatePreHireSubmission(Input, FormConfig, ModelState);
                }
                else if (Invitation.Purpose == "OFFER" && operation == "decline" && string.IsNullOrWhiteSpace(Input.Reason))
                {
                    ModelState.AddModelError("Input.Reason", "Enter a reason for declining the offer.");
                }
                RecruitmentPublicValidation.NormalizeBindingErrors(ModelState);
                if (operation != "draft" && !ModelState.IsValid) return Page();
                var result = await service.SubmitCandidateAsync(Token, Input, operation, protection, HttpContext.Connection.RemoteIpAddress?.ToString(), ct);
                if (operation == "accept" && !string.IsNullOrWhiteSpace(result.NextToken))
                {
                    return RedirectToPage("/Recruitment/Candidate", new { token = result.NextToken });
                }
                Finished = operation != "draft";
                Message = Finished
                    ? (Invitation.Purpose == "PREHIRE"
                        ? "Thank you! Your pre-employment details have been submitted to HR. HR will now create your company email and HRMS account and send your company email login instructions to your personal email."
                        : "Thank you. Your response has been recorded. You may close this page.")
                    : "Draft saved. You can return using this private link before it expires.";
                if(!Finished){var current=await service.CandidateViewAsync(Token,protection,ct);Input.RowVersion=current.Input.RowVersion;ModelState.Remove("Input.RowVersion");}
            }
        }
        catch (Exception e) when (e is EmployeeRuleException or DbUpdateException)
        {
            if (e is RecruitmentFieldRuleException fieldError) ModelState.AddModelError(fieldError.Field, fieldError.Message);
            else RecruitmentPublicValidation.AddRuleError(ModelState, e is EmployeeRuleException ? e.Message : "This application changed. Please reload your invitation and try again.");
            RecruitmentPublicValidation.NormalizeBindingErrors(ModelState);
            try { Invitation=await service.CandidateViewAsync(Token,protection,ct); } catch (EmployeeRuleException) { }
        }
        return Page();
    }

}
