using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Stores the global new-user temporary password in the existing system_settings table.
/// The browser, audits and database never receive the readable value: only an ASP.NET
/// Data Protection ciphertext is persisted. Company overrides are deliberately unsupported.
/// </summary>
public sealed class DatabaseOnboardingPasswordProvider(
    HrmsDbContext db,
    IDataProtectionProvider dataProtection,
    IConfiguration configuration,
    IHrmsAuditWriter audit) : IManageableOnboardingPasswordProvider
{
    public const string SettingKey = "security.default_new_user_password";
    public const string DisplayName = "Default New User Password";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDataProtector _protector = dataProtection.CreateProtector("HRMS.SystemParameter.DefaultNewUserPassword.v1");

    // These compatibility properties intentionally expose only the legacy configuration
    // source. Production callers use the asynchronous database-backed methods below.
    private string? Legacy => configuration[OnboardingPasswordProvider.ConfigurationKey];
    public bool IsConfigured => PasswordPolicy.IsStrong(Legacy);
    public string? DefaultPassword => IsConfigured ? Legacy : null;
    public bool IsDefault(string? password) => !string.IsNullOrEmpty(password)
        && !string.IsNullOrEmpty(Legacy)
        && string.Equals(password, Legacy, StringComparison.Ordinal);

    public async Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) =>
        await GetDefaultPasswordAsync(cancellationToken) is not null;

    public async Task<string?> GetDefaultPasswordAsync(CancellationToken cancellationToken = default)
    {
        var setting = await EnsureSettingAsync(cancellationToken);
        if (!setting.IsActive) return null;
        var payload = Read(setting.ValueJson);
        if (string.IsNullOrWhiteSpace(payload.EncryptedValue)) return null;
        try
        {
            var protectedBytes = Convert.FromBase64String(payload.EncryptedValue);
            var plainBytes = _protector.Unprotect(protectedBytes);
            try
            {
                var value = Encoding.UTF8.GetString(plainBytes);
                return PasswordPolicy.IsStrong(value) ? value : null;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }

    public async Task<bool> IsDefaultAsync(string? password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(password)) return false;
        var configured = await GetDefaultPasswordAsync(cancellationToken);
        return configured is not null && string.Equals(configured, password, StringComparison.Ordinal);
    }

    public async Task<OnboardingPasswordStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var setting = await EnsureSettingAsync(cancellationToken);
        var actorId = setting.UpdatedBy ?? setting.CreatedBy;
        var actor = actorId.HasValue
            ? await db.Users.AsNoTracking().Where(value => value.Id == actorId.Value)
                .Select(value => value.Email).FirstOrDefaultAsync(cancellationToken) ?? $"User #{actorId}"
            : "System";
        return new(await GetDefaultPasswordAsync(cancellationToken) is not null,
            setting.UpdatedAt ?? setting.CreatedAt, actor);
    }

    public async Task SaveAsync(string password, long? actorUserId, CancellationToken cancellationToken = default)
    {
        if (!PasswordPolicy.IsStrong(password)) throw new ArgumentException(PasswordPolicy.Message, nameof(password));
        var setting = await EnsureSettingAsync(cancellationToken);
        var plainBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            var protectedBytes = _protector.Protect(plainBytes);
            setting.ValueJson = Serialize(Convert.ToBase64String(protectedBytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
        setting.IsSensitive = true;
        setting.IsActive = true;
        setting.IsOverride = false;
        setting.CompanyId = null;
        setting.UpdatedAt = DateTimeOffset.UtcNow;
        setting.UpdatedBy = actorUserId;
        audit.Record("SystemSetting", AuditAction.Update, setting.Id,
            "Replaced the global default password for new user accounts.",
            new { Code = "DEFAULT_NEW_USER_PASSWORD", Scope = "Global", IsConfigured = true });
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<SystemSetting> EnsureSettingAsync(CancellationToken cancellationToken)
    {
        var setting = await db.SystemSettings.FirstOrDefaultAsync(value =>
            value.CompanyId == null && value.SettingKey == SettingKey && value.DeletedAt == null,
            cancellationToken);
        if (setting is null)
        {
            setting = new SystemSetting
            {
                CompanyId = null,
                SettingKey = SettingKey,
                ValueJson = Serialize(null),
                Description = "Temporary password used only when a new employee login account is created.",
                IsSensitive = true,
                IsActive = true,
                IsOverride = false,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.SystemSettings.Add(setting);
            await db.SaveChangesAsync(cancellationToken);
        }

        // Seamlessly migrate an existing user-secret/environment value once. The readable
        // value remains outside audit data and is never placed in ValueJson.
        var payload = Read(setting.ValueJson);
        if (string.IsNullOrWhiteSpace(payload.EncryptedValue) && PasswordPolicy.IsStrong(Legacy))
        {
            var bytes = Encoding.UTF8.GetBytes(Legacy!);
            try { setting.ValueJson = Serialize(Convert.ToBase64String(_protector.Protect(bytes))); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
            setting.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }
        return setting;
    }

    private static string Serialize(string? encryptedValue) => JsonSerializer.Serialize(new PasswordMetadata(
        DisplayName, "Security", "Password", true, encryptedValue), JsonOptions);

    private static PasswordMetadata Read(string json)
    {
        try { return JsonSerializer.Deserialize<PasswordMetadata>(json, JsonOptions) ?? new(); }
        catch (JsonException) { return new(); }
    }

    private sealed record PasswordMetadata(
        string? Name = null,
        string? Category = null,
        string? DataType = null,
        bool? Editable = null,
        string? EncryptedValue = null);
}
