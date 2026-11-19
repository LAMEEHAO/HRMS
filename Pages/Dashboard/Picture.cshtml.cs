using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize, RequestSizeLimit(6 * 1024 * 1024), RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024), ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PictureModel(ProfileImageService images, INavigationPermissionService navigation) : PageModel
{
    public IActionResult OnGet() => NotFound();
    public async Task<IActionResult> OnPostAsync(string roleDashboard, string kind, long id, string version, IFormFile? picture,
        int rotation, double zoom = 1, double panX = 0, double panY = 0, bool fit = false, bool wide = false, CancellationToken ct = default)
    {
        try
        {
            if ((await navigation.GetDefinitionAsync(User, ct))?.Slug != roleDashboard) return Forbid();
            if (picture == null || !ModelState.IsValid) return BadRequest(new { error = HrmsLogin.Services.Localization.Loc.T("Choose an image and check the crop settings.") });
            return new JsonResult(await images.SaveAsync(User, kind, id, version ?? "", picture, new(rotation, zoom, panX, panY, fit, wide), ct));
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (PictureRuleException e) { return BadRequest(new { error = HrmsLogin.Services.Localization.Loc.T(e.Message) }); }
        catch (PictureBusyException) { return StatusCode(429, new { error = HrmsLogin.Services.Localization.Loc.T("Image processing is busy. Please try again shortly.") }); }
        catch (DbUpdateConcurrencyException) { return StatusCode(409, new { error = HrmsLogin.Services.Localization.Loc.T("This record changed. Refresh before uploading again.") }); }
    }
}
