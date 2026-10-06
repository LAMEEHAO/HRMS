using System.Security.Cryptography;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class FormSubmissionTokenService(HrmsDbContext db)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);

    public async Task<string> IssueAsync(long userId, long companyId, string purpose, CancellationToken cancellationToken)
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var now = DateTimeOffset.UtcNow;
        db.FormSubmissionTokens.Add(new FormSubmissionToken
        {
            TokenHash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)),
            UserId = userId,
            CompanyId = companyId,
            Purpose = purpose,
            CreatedAt = now,
            ExpiresAt = now.Add(Lifetime)
        });
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    public async Task<bool> ConsumeAsync(
        string? token,
        long userId,
        long companyId,
        string purpose,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 256) return false;
        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
        var now = DateTimeOffset.UtcNow;
        var changed = await db.FormSubmissionTokens
            .Where(value => value.TokenHash == hash && value.UserId == userId
                && value.CompanyId == companyId && value.Purpose == purpose
                && value.ConsumedAt == null && value.ExpiresAt >= now)
            .ExecuteUpdateAsync(update => update.SetProperty(value => value.ConsumedAt, now), cancellationToken);
        return changed == 1;
    }
}
