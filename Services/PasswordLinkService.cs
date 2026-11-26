using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public enum SetupLinkResult
{
    /// <summary>The email was handed to the mail provider.</summary>
    Sent,

    /// <summary>No active account, or the account already set a password.</summary>
    NotEligible,

    /// <summary>Token or mail delivery failed; the reason is logged without secrets.</summary>
    Failed
}

/// <summary>
/// Sends the two emailed password links: "Forgot password" (60 minutes) and the first-password
/// setup link for a new account (48 hours). The recipient is always the login email stored on
/// the user record, read from the database here. It is never taken from a form field, and
/// employee_contact_details.personal_email is never used. Tokens, links and passwords are never
/// logged.
/// </summary>
public sealed class PasswordLinkService(
    HrmsDbContext db,
    IPasswordResetService resets,
    IHrmsEmailSender sender,
    RecruitmentSettings settings,
    ILogger<PasswordLinkService> logger,EmailTemplateRenderer? templates=null)
{
    /// <summary>
    /// Forgot password. Does nothing for an unknown, inactive or deleted account and never
    /// throws because of delivery problems (cancellation excepted).
    /// </summary>
    public async Task SendResetLinkAsync(string typedEmail, string? ipAddress, CancellationToken ct, string? preferredCulture = null)
    {
        long? userId = null;
        try
        {
            var typed = typedEmail.Trim();
            var user = await db.Users.AsNoTracking()
                .Where(x => x.Email == typed && x.IsActive && x.DeletedAt == null)
                .Select(x => new { x.Id, x.Email, x.EmployeeId })
                .FirstOrDefaultAsync(ct);
            if (user is null) return;
            userId = user.Id;

            var root = settings.PublicUrl(string.Empty); // fails before a token exists if the site address is not configured
            var token = await resets.CreateTokenAsync(user.Email, ipAddress, ct, PasswordResetService.ResetLifetime);
            if (token is null) return;

            var link=BuildLink(root,user.Email,token);
            var home=await db.Employees.Where(e=>e.Id==user.EmployeeId&&e.DeletedAt==null).Select(e=>(long?)e.CompanyId).SingleOrDefaultAsync(ct);
            if(templates==null)await sender.SendPasswordResetAsync(user.Email,link,ct);
            else
            {
                var culture=HrmsLogin.Services.Localization.AppCultures.Normalize(preferredCulture)??await EmailLanguage.ForUserAsync(db,user.Id,ct); // active request language wins when provided, else the account holder's saved language
                var rendered=await templates.RenderAsync("PASSWORD_RESET",new Dictionary<string,string>{{"ActionLink",link}},ct,home,culture);
                await sender.SendAsync(new(user.Email,rendered.Subject,rendered.Text,rendered.Html,InlineImages:rendered.Images,CompanyId:home),ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Password reset email was not sent for user {UserId} ({ExceptionType}).", userId, ex.GetType().Name);
        }
    }

    /// <summary>
    /// First-password setup for an account that has never set a password. Used right after
    /// Add Employee commits and by "Resend setup link". Must be called outside any database
    /// transaction. A failure is logged and reported through the result; it never throws.
    /// </summary>
    public async Task<SetupLinkResult> SendSetupLinkAsync(long userId, CancellationToken ct)
    {
        try
        {
            var user = await db.Users.AsNoTracking()
                .Where(x => x.Id == userId && x.IsActive && x.DeletedAt == null && x.PasswordChangedAt == null)
                .Select(x => new { x.Email, x.EmployeeId })
                .FirstOrDefaultAsync(ct);
            if (user is null) return SetupLinkResult.NotEligible;

            var root = settings.PublicUrl(string.Empty);
            var token = await resets.CreateTokenAsync(user.Email, null, ct, PasswordResetService.SetupLifetime);
            if (token is null) return SetupLinkResult.NotEligible;

            var text = "Your HRMS account has been created." + "\n"
                + "Your sign-in email is " + user.Email + "." + "\n\n"
                + "Set your password using this private link (valid for 48 hours):" + "\n"
                + BuildLink(root, user.Email, token) + "\n\n"
                + "If you were not expecting this message, you can ignore it.";
            var home=await db.Employees.Where(e=>e.Id==user.EmployeeId&&e.DeletedAt==null).Select(e=>(long?)e.CompanyId).SingleOrDefaultAsync(ct);
            if(templates==null)await sender.SendAsync(new EmailMessage(user.Email, "Set up your HRMS password", text, CompanyId: home), ct);
            else
            {
                var culture=await EmailLanguage.ForUserAsync(db,userId,ct);
                var rendered=await templates.RenderAsync("PASSWORD_SETUP",new Dictionary<string,string>{{"LoginEmail",user.Email},{"ActionLink",BuildLink(root,user.Email,token)}},ct,home,culture);
                await sender.SendAsync(new(user.Email,rendered.Subject,rendered.Text,rendered.Html,InlineImages:rendered.Images,CompanyId:home),ct);
            }
            return SetupLinkResult.Sent;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Password setup email was not sent for user {UserId} ({ExceptionType}).", userId, ex.GetType().Name);
            return SetupLinkResult.Failed;
        }
    }

    private static string BuildLink(string root, string email, string token) =>
        root + "/ResetPassword?email=" + Uri.EscapeDataString(email) + "&token=" + Uri.EscapeDataString(token);
}
