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
    IRecruitmentFileStorage storage
) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string Token { get; set; } = "";

    [BindProperty]
    public RecruitmentInput Input { get; set; } = new();

    [BindProperty]
    public IFormFile? Cv { get; set; }

    [BindProperty]
    public string DocumentKind { get; set; } = "CV";
    public CandidateInvitationView? Invitation { get; set; }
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
            References = await service.CandidateReferencesAsync(Token, ct);
        }
        catch (EmployeeRuleException e)
        {
            ModelState.AddModelError("", e.Message);
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string operation, CancellationToken ct)
    {
        Headers();
        try
        {
            Invitation = await service.CandidateViewAsync(Token, protection, ct);
            References = await service.CandidateReferencesAsync(Token, ct);
            if (operation is "education" or "employment" or "referee" or "emergency")
            {
                if (Invitation.Purpose is not ("APPLICATION" or "FILLUP"))
                    throw new EmployeeRuleException("This action is unavailable.");
                var atLimit = operation switch
                {
                    "education" => Input.Education.Count >= 30,
                    "employment" => Input.Employment.Count >= 30,
                    "referee" => Input.References.Count >= 20,
                    "emergency" => Input.EmergencyContacts.Count >= 10,
                    _ => true,
                };
                if (atLimit)
                    throw new EmployeeRuleException(
                        "The repeating-section limit has been reached."
                    );
                if (operation == "education")
                    Input.Education.Add(new());
                else if (operation == "employment")
                    Input.Employment.Add(new());
                else if (operation == "emergency")
                    Input.EmergencyContacts.Add(new());
                else
                    Input.References.Add(new());
                ModelState.Clear();
                return Page();
            }
            var uploaded = false;
            if (Invitation.Purpose is ("APPLICATION" or "FILLUP") && Cv is not null)
            {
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
                ModelState.Remove("Input.Status");
                if (Invitation.Purpose == "FILLUP" && operation == "submit")
                    ValidateFillUpSubmission();
                if (operation != "draft" && !ModelState.IsValid)
                    throw new EmployeeRuleException("Please review the highlighted fields.");
                await service.SubmitCandidateAsync(
                    Token,
                    Input,
                    operation,
                    protection,
                    HttpContext.Connection.RemoteIpAddress?.ToString(),
                    ct
                );
                Finished = operation != "draft";
                Message = Finished
                    ? "Thank you. Your response has been recorded. You may close this page."
                    : "Draft saved. You can return using this private link before it expires.";
                if (!Finished)
                {
                    var current = await service.CandidateViewAsync(Token, protection, ct);
                    Input.RowVersion = current.Input.RowVersion;
                    ModelState.Remove("Input.RowVersion");
                }
            }
        }
        catch (Exception e) when (e is EmployeeRuleException or DbUpdateException)
        {
            ModelState.AddModelError(
                "",
                e is EmployeeRuleException
                    ? e.Message
                    : "This application changed. Please reload your invitation and try again."
            );
            try
            {
                Invitation = await service.CandidateViewAsync(Token, protection, ct);
            }
            catch (EmployeeRuleException) { }
        }
        return Page();
    }

    private void ValidateFillUpSubmission()
    {
        void Required(string key, bool valid, string message)
        {
            if (!valid)
                ModelState.AddModelError(key, message);
        }
        Required(
            "Input.FullName",
            !string.IsNullOrWhiteSpace(Input.FullName),
            "Full name is required."
        );
        Required(
            "Input.PersonalEmail",
            new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(
                Input.PersonalEmail
            ),
            "Enter a valid personal email address."
        );
        Required(
            "Input.MobileNo",
            !string.IsNullOrWhiteSpace(Input.MobileNo),
            "Mobile number is required."
        );
        Required(
            "Input.Address",
            !string.IsNullOrWhiteSpace(Input.Address),
            "Current address is required."
        );
        Required(
            "Input.PermanentAddress",
            !string.IsNullOrWhiteSpace(Input.PermanentAddress),
            "Permanent address is required."
        );
        Required(
            "Input.AvailabilityDate",
            Input.AvailabilityDate.HasValue,
            "Availability date is required."
        );
        Required(
            "Input.InformationDeclaration",
            Input.InformationDeclaration,
            "Confirm that the information is complete and accurate."
        );
        Required(
            "Input.DataConsent",
            Input.DataConsent,
            "Recruitment privacy consent is required."
        );
        Required(
            "Input.EmergencyContacts",
            Input.EmergencyContacts.Any(x => !string.IsNullOrWhiteSpace(x.ContactName)),
            "Add at least one emergency contact."
        );
        for (var index = 0; index < Input.EmergencyContacts.Count; index++)
        {
            var row = Input.EmergencyContacts[index];
            if (string.IsNullOrWhiteSpace(row.ContactName))
                continue;
            Required(
                $"Input.EmergencyContacts[{index}].RelationshipId",
                row.RelationshipId.HasValue,
                "Choose a relationship."
            );
            Required(
                $"Input.EmergencyContacts[{index}].ContactNo",
                !string.IsNullOrWhiteSpace(row.ContactNo),
                "Phone number is required."
            );
        }
    }
}
