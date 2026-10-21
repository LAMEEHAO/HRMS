using System.Security.Cryptography;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages;

[Authorize, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProfileImagesModel(ProfileImageService images) : PageModel
{
    public async Task<IActionResult> OnGetAsync(Guid key, CancellationToken ct)
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff"; Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        try { var bytes = await images.ReadAsync(User, key, ct); return bytes == null ? NotFound() : File(bytes, "image/png"); }
        catch (UnauthorizedAccessException) { return NotFound(); }
        catch (CryptographicException) { return NotFound(); }
    }
}
