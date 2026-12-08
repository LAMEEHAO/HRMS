using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Recruitment;

[AllowAnonymous, EnableRateLimiting("recruitment-public")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InterviewScheduleModel(RecruitmentService service, IDataProtectionProvider protection) : PageModel
{
    [BindProperty(SupportsGet = true)] public string Token { get; set; } = "";
    [BindProperty] public string? SlotSelection { get; set; }
    [BindProperty] public DateOnly SelectedDate { get; set; }
    [BindProperty] public TimeOnly SelectedTime { get; set; }

    public CandidateBookingPortalView? BookingView { get; set; }
    public string? Message { get; set; }
    public bool BookedSuccessfully { get; set; }

    private void Headers()
    {
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers["X-Frame-Options"] = "DENY";
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Headers();
        if (string.IsNullOrWhiteSpace(Token))
        {
            ModelState.AddModelError("", Loc.T("This interview booking invitation link is missing or invalid."));
            return Page();
        }

        try
        {
            BookingView = await service.GetCandidateBookingViewAsync(Token, protection, ct);
        }
        catch (EmployeeRuleException ex)
        {
            ModelState.AddModelError("", ex.Message);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        Headers();
        if (string.IsNullOrWhiteSpace(Token))
        {
            ModelState.AddModelError("", Loc.T("This interview booking invitation link is missing or invalid."));
            return Page();
        }

        if (!string.IsNullOrWhiteSpace(SlotSelection))
        {
            var parts = SlotSelection.Split('|');
            if (parts.Length == 2 && DateOnly.TryParse(parts[0], out var parsedDate) && TimeOnly.TryParse(parts[1], out var parsedTime))
            {
                SelectedDate = parsedDate;
                SelectedTime = parsedTime;
            }
        }

        if (SelectedDate == default || SelectedTime == default)
        {
            ModelState.AddModelError("", Loc.T("Please select an available 30-minute interview time slot."));
            try { BookingView = await service.GetCandidateBookingViewAsync(Token, protection, ct); } catch { }
            return Page();
        }

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        try
        {
            BookingView = await service.BookInterviewSlotAsync(Token, SelectedDate, SelectedTime, ip, protection, ct);
            BookedSuccessfully = true;
            Message = Loc.T("Your interview session has been successfully scheduled! A calendar confirmation has been sent to your email.");
        }
        catch (EmployeeRuleException ex)
        {
            ModelState.AddModelError("", ex.Message);
            try
            {
                BookingView = await service.GetCandidateBookingViewAsync(Token, protection, ct);
            }
            catch
            {
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            HttpContext.RequestServices.GetRequiredService<ILogger<InterviewScheduleModel>>()
                .LogError(ex, "Candidate interview booking failed.");
            ModelState.AddModelError("", Loc.T("We were unable to complete your booking."));
            try
            {
                BookingView = await service.GetCandidateBookingViewAsync(Token, protection, ct);
            }
            catch
            {
            }
        }

        return Page();
    }
}

