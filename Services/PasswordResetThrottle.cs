using System.Threading.RateLimiting;

namespace HrmsLogin.Services;

/// <summary>
/// Per-email limit for Forgot Password, built on the same System.Threading.RateLimiting
/// primitives as the ASP.NET Core rate limiter. (The per-IP limit is the "password-reset"
/// policy registered in Program.cs; the email is in the POST body, which a middleware
/// partition key cannot read.) Unknown emails are counted too, so the limit itself says
/// nothing about whether an account exists.
/// </summary>
public sealed class PasswordResetThrottle : IDisposable
{
    public const int PermitLimit = 3;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(email =>
        RateLimitPartition.GetFixedWindowLimiter(email, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = PermitLimit,
            Window = Window,
            QueueLimit = 0,
            AutoReplenishment = true
        }));

    /// <summary>True when another reset email may be attempted for this address.</summary>
    public bool TryAcquire(string email)
    {
        using var lease = _limiter.AttemptAcquire(email.Trim().ToLowerInvariant());
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
