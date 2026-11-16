using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("HRMS.Tests")]
namespace HrmsLogin.Services;

/// <summary>
/// Reuses work only inside one HTTP request. No permission result is shared
/// across requests, identities, companies, or permission-invalidation versions.
/// </summary>
internal static class RequestPermissionSnapshot
{
    internal static string Key(ClaimsPrincipal user, long version, bool companyAuthorization) =>
        "hrms:permission-snapshot:" + version + ":" + companyAuthorization + ":" +
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            user.Identities.Select(identity => new {
                identity.AuthenticationType, identity.IsAuthenticated, identity.NameClaimType, identity.RoleClaimType,
                Claims = identity.Claims.Select(claim => new { claim.Type, claim.Value, claim.ValueType, claim.Issuer, claim.OriginalIssuer })
            }))));

    internal static async Task<T> GetAsync<T>(HttpContext? context, string key, Func<Task<T>> load, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (context is null) return await load();
        Lazy<Task<T>> pending;
        lock (context.Items)
        {
            if (context.Items.TryGetValue(key, out var existing) && existing is Lazy<Task<T>> known) pending = known;
            else context.Items[key] = pending = new Lazy<Task<T>>(load, LazyThreadSafetyMode.ExecutionAndPublication);
        }
        try { return await pending.Value.WaitAsync(ct); }
        catch
        {
            // Do not retain a faulted/cancelled lookup. Never replace it with grants.
            lock (context.Items)
                if ((!pending.IsValueCreated || pending.Value.IsFaulted || pending.Value.IsCanceled)
                    && context.Items.TryGetValue(key, out var existing) && ReferenceEquals(existing, pending)) context.Items.Remove(key);
            throw;
        }
    }
}
