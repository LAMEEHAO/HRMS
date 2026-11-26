using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace HrmsLogin.Services;

public sealed record CompanyEmailSettingsView(
    long? ScopeCompanyId,
    bool HasCompanyOverride,
    bool IsInheritedFromGlobal,
    bool IsUsingServerFallback,
    bool IsConfigured,
    string ScopeLabel,
    string? FromEmail,
    string? FromName,
    string? ReplyTo,
    bool UseCustomSmtp,
    string? SmtpHost,
    int SmtpPort,
    bool EnableSsl,
    string? SmtpUsername,
    bool HasSmtpPassword,
    bool RequiresPasswordReset,
    DateTimeOffset? UpdatedAt,
    string UpdatedByName,
    byte[] RowVersion);

public sealed record CompanyEmailSettingsWriteInput(
    string? FromEmail,
    string? FromName,
    string? ReplyTo,
    bool UseCustomSmtp,
    string? SmtpHost,
    int? SmtpPort,
    bool EnableSsl,
    string? SmtpUsername,
    string? SmtpPassword,
    byte[]? RowVersion = null);

public sealed record ResolvedEmailSenderConfig(
    string Host,
    int Port,
    bool EnableSsl,
    string? Username,
    string? Password,
    string FromEmail,
    string FromName,
    string? ReplyTo,
    string Source);

public sealed record CompanyEmailValidationError(string Field, string Message);

public interface ICompanyEmailSettingsService
{
    Task<CompanyEmailSettingsView> GetViewAsync(long? scopeCompanyId, CancellationToken ct = default);
    Task<ResolvedEmailSenderConfig?> ResolveEffectiveAsync(
        long? companyId,
        bool preferAccountingFallback = false,
        CancellationToken ct = default);
    bool HasConfiguredEmail(long? companyId = null);
    IReadOnlyList<CompanyEmailValidationError> ValidateInput(
        long? scopeCompanyId,
        CompanyEmailSettingsWriteInput input,
        bool hasExistingPassword,
        bool hasFallbackSmtp);
    Task<IReadOnlyList<CompanyEmailValidationError>> ValidateForScopeAsync(
        long? scopeCompanyId,
        CompanyEmailSettingsWriteInput input,
        CancellationToken ct = default);
    Task<CompanyEmailSettingsView> SaveAsync(
        long? scopeCompanyId,
        CompanyEmailSettingsWriteInput input,
        long? actorUserId,
        CancellationToken ct = default);
    Task ResetToGlobalAsync(
        long companyId,
        byte[]? rowVersion,
        long? actorUserId,
        CancellationToken ct = default);
}

/// <summary>
/// Manages per-company and global outgoing sender email and optional SMTP credentials
/// in dbo.system_settings (IsSensitive = true). SMTP passwords are encrypted at rest
/// using ASP.NET Core Data Protection (shared SQL key ring) and are never exposed to
/// the browser or written to audit logs.
/// </summary>
public sealed class CompanyEmailSettingsService(
    HrmsDbContext db,
    IDataProtectionProvider dataProtection,
    IConfiguration configuration,
    IHrmsAuditWriter audit) : ICompanyEmailSettingsService
{
    public const string SettingKey = "email.sender_config";
    public const string ParameterCode = "OUTGOING_EMAIL_SENDER";
    public const string DisplayName = "Outgoing Sender Email";
    public const string CategoryName = "Email";

    private const string ProtectorPurpose = "HRMS.CompanyEmailSettings.v1";
    private const int DefaultSmtpPort = 587;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex SafeHostRegex = new(
        @"^[A-Za-z0-9](?:[A-Za-z0-9.-]{0,251}[A-Za-z0-9])?$",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(100));

    private readonly IDataProtector _protector = dataProtection.CreateProtector(ProtectorPurpose);

    public async Task<CompanyEmailSettingsView> GetViewAsync(long? scopeCompanyId, CancellationToken ct = default)
    {
        var (companyRow, globalRow) = await LoadRowsAsync(scopeCompanyId, asNoTracking: true, ct);
        var server = ReadServerFallback(preferAccountingFallback: false);

        var hasCompanyOverride = scopeCompanyId.HasValue && companyRow is { IsOverride: true, IsActive: true };
        var companyPayload = hasCompanyOverride ? ReadPayload(companyRow!.ValueJson) : null;
        var globalPayload = globalRow is { IsActive: true } ? ReadPayload(globalRow.ValueJson) : null;

        var hasGlobalDb = globalPayload != null && (!string.IsNullOrWhiteSpace(globalPayload.FromEmail) || !string.IsNullOrWhiteSpace(globalPayload.SmtpHost));
        var isInheritedFromGlobal = scopeCompanyId.HasValue && !hasCompanyOverride && hasGlobalDb;
        var isUsingServerFallback = !hasCompanyOverride && !hasGlobalDb && server != null;

        var effectiveFromEmail = FirstNonEmpty(
            companyPayload?.FromEmail,
            globalPayload?.FromEmail,
            server?.FromEmail);
        var effectiveFromName = FirstNonEmpty(
            companyPayload?.FromName,
            globalPayload?.FromName,
            server?.FromName,
            "HQHRMS");
        var effectiveReplyTo = hasCompanyOverride
            ? NormalizeNullable(companyPayload?.ReplyTo)
            : hasGlobalDb
                ? NormalizeNullable(globalPayload?.ReplyTo)
                : NormalizeNullable(server?.ReplyTo);

        var useCustomSmtp = hasCompanyOverride
            ? companyPayload!.UseCustomSmtp
            : !scopeCompanyId.HasValue && !string.IsNullOrWhiteSpace(globalPayload?.SmtpHost);

        string? effectiveHost;
        int effectivePort;
        bool effectiveSsl;
        string? effectiveUser;
        bool hasPassword;
        bool requiresPasswordReset = false;

        if (hasCompanyOverride && companyPayload!.UseCustomSmtp)
        {
            effectiveHost = NormalizeNullable(companyPayload.SmtpHost);
            effectivePort = NormalizePort(companyPayload.SmtpPort);
            effectiveSsl = companyPayload.EnableSsl;
            effectiveUser = NormalizeNullable(companyPayload.SmtpUsername);
            hasPassword = TryInspectPassword(companyPayload.EncryptedSmtpPassword, out requiresPasswordReset);
        }
        else if (globalPayload != null && !string.IsNullOrWhiteSpace(globalPayload.SmtpHost))
        {
            effectiveHost = NormalizeNullable(globalPayload.SmtpHost);
            effectivePort = NormalizePort(globalPayload.SmtpPort);
            effectiveSsl = globalPayload.EnableSsl;
            effectiveUser = NormalizeNullable(globalPayload.SmtpUsername);
            hasPassword = TryInspectPassword(globalPayload.EncryptedSmtpPassword, out requiresPasswordReset);
        }
        else if (server != null)
        {
            effectiveHost = server.Host;
            effectivePort = server.Port;
            effectiveSsl = server.EnableSsl;
            effectiveUser = server.Username;
            hasPassword = !string.IsNullOrWhiteSpace(server.Password);
        }
        else
        {
            effectiveHost = null;
            effectivePort = DefaultSmtpPort;
            effectiveSsl = true;
            effectiveUser = null;
            hasPassword = false;
        }

        var identityRow = scopeCompanyId.HasValue ? companyRow : globalRow;
        var effectiveRow = hasCompanyOverride ? companyRow : globalRow;
        var actorId = effectiveRow?.UpdatedBy ?? effectiveRow?.CreatedBy;
        var actorName = actorId.HasValue
            ? await db.Users.AsNoTracking()
                .Where(u => u.Id == actorId.Value)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(ct) ?? Loc.T("User #{0}", actorId.Value)
            : isUsingServerFallback ? Loc.T("Server configuration") : Loc.T("System");

        var isConfigured = !string.IsNullOrWhiteSpace(effectiveHost)
            && !string.IsNullOrWhiteSpace(effectiveFromEmail)
            && !requiresPasswordReset;

        var scopeLabel = hasCompanyOverride
            ? "Company override"
            : isInheritedFromGlobal
                ? "Inherited from Global"
                : !scopeCompanyId.HasValue && hasGlobalDb
                    ? "Global default"
                    : isUsingServerFallback
                        ? "Server fallback"
                        : "Not configured";

        return new CompanyEmailSettingsView(
            ScopeCompanyId: scopeCompanyId,
            HasCompanyOverride: hasCompanyOverride,
            IsInheritedFromGlobal: isInheritedFromGlobal,
            IsUsingServerFallback: isUsingServerFallback,
            IsConfigured: isConfigured,
            ScopeLabel: scopeLabel,
            FromEmail: effectiveFromEmail,
            FromName: effectiveFromName,
            ReplyTo: effectiveReplyTo,
            UseCustomSmtp: useCustomSmtp,
            SmtpHost: effectiveHost,
            SmtpPort: effectivePort,
            EnableSsl: effectiveSsl,
            SmtpUsername: effectiveUser,
            HasSmtpPassword: hasPassword,
            RequiresPasswordReset: requiresPasswordReset,
            UpdatedAt: effectiveRow?.UpdatedAt ?? effectiveRow?.CreatedAt,
            UpdatedByName: actorName,
            RowVersion: identityRow?.RowVersion ?? []);
    }

    public async Task<ResolvedEmailSenderConfig?> ResolveEffectiveAsync(
        long? companyId,
        bool preferAccountingFallback = false,
        CancellationToken ct = default)
    {
        var (companyRow, globalRow) = await LoadRowsAsync(companyId, asNoTracking: true, ct);
        var server = ReadServerFallback(preferAccountingFallback);

        var companyPayload = companyId.HasValue && companyRow is { IsOverride: true, IsActive: true }
            ? ReadPayload(companyRow.ValueJson)
            : null;
        var globalPayload = globalRow is { IsActive: true }
            ? ReadPayload(globalRow.ValueJson)
            : null;

        var fromEmail = FirstNonEmpty(companyPayload?.FromEmail, globalPayload?.FromEmail, server?.FromEmail);
        var fromName = FirstNonEmpty(companyPayload?.FromName, globalPayload?.FromName, server?.FromName, "HQHRMS")!;
        var replyTo = companyPayload != null
            ? NormalizeNullable(companyPayload.ReplyTo)
            : globalPayload != null && !string.IsNullOrWhiteSpace(globalPayload.FromEmail)
                ? NormalizeNullable(globalPayload.ReplyTo)
                : NormalizeNullable(server?.ReplyTo);

        string? host;
        int port;
        bool enableSsl;
        string? username;
        string? password;
        string source;

        if (companyPayload is { UseCustomSmtp: true } && !string.IsNullOrWhiteSpace(companyPayload.SmtpHost))
        {
            host = companyPayload.SmtpHost.Trim();
            port = NormalizePort(companyPayload.SmtpPort);
            enableSsl = companyPayload.EnableSsl;
            username = NormalizeNullable(companyPayload.SmtpUsername);
            password = UnprotectPassword(companyPayload.EncryptedSmtpPassword);
            source = "CompanyOverride";
        }
        else if (globalPayload != null && !string.IsNullOrWhiteSpace(globalPayload.SmtpHost))
        {
            host = globalPayload.SmtpHost.Trim();
            port = NormalizePort(globalPayload.SmtpPort);
            enableSsl = globalPayload.EnableSsl;
            username = NormalizeNullable(globalPayload.SmtpUsername);
            password = UnprotectPassword(globalPayload.EncryptedSmtpPassword);
            source = companyPayload != null ? "CompanySender+GlobalSmtp" : "GlobalDatabase";
        }
        else if (server != null && !string.IsNullOrWhiteSpace(server.Host))
        {
            host = server.Host;
            port = server.Port;
            enableSsl = server.EnableSsl;
            username = server.Username;
            password = server.Password;
            source = companyPayload != null ? "CompanySender+ServerSmtp" : "ServerConfig";
        }
        else
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromEmail))
            return null;

        return new ResolvedEmailSenderConfig(
            Host: host,
            Port: port,
            EnableSsl: enableSsl,
            Username: username,
            Password: password,
            FromEmail: fromEmail,
            FromName: fromName,
            ReplyTo: replyTo,
            Source: source);
    }

    public bool HasConfiguredEmail(long? companyId = null)
    {
        var server = ReadServerFallback(preferAccountingFallback: false);
        var hasServerHost = !string.IsNullOrWhiteSpace(server?.Host);
        var hasServerFrom = !string.IsNullOrWhiteSpace(server?.FromEmail);
        if (hasServerHost && hasServerFrom) return true;

        try
        {
            var rows = db.SystemSettings.AsNoTracking()
                .Where(s => s.SettingKey == SettingKey
                    && s.DeletedAt == null
                    && s.IsActive
                    && (s.CompanyId == null || (companyId.HasValue && s.CompanyId == companyId.Value && s.IsOverride)))
                .Select(s => new { s.CompanyId, s.IsOverride, s.ValueJson })
                .ToList();

            var companyPayload = companyId.HasValue
                ? rows.Where(r => r.CompanyId == companyId.Value && r.IsOverride)
                      .Select(r => ReadPayload(r.ValueJson))
                      .FirstOrDefault()
                : null;
            var globalPayload = rows.Where(r => r.CompanyId == null)
                .Select(r => ReadPayload(r.ValueJson))
                .FirstOrDefault();

            var effectiveHost = (companyPayload is { UseCustomSmtp: true } && !string.IsNullOrWhiteSpace(companyPayload.SmtpHost))
                ? companyPayload.SmtpHost
                : FirstNonEmpty(globalPayload?.SmtpHost, server?.Host);
            var effectiveFrom = FirstNonEmpty(companyPayload?.FromEmail, globalPayload?.FromEmail, server?.FromEmail);

            return !string.IsNullOrWhiteSpace(effectiveHost) && !string.IsNullOrWhiteSpace(effectiveFrom);
        }
        catch
        {
            return hasServerHost && hasServerFrom;
        }
    }

    public IReadOnlyList<CompanyEmailValidationError> ValidateInput(
        long? scopeCompanyId,
        CompanyEmailSettingsWriteInput input,
        bool hasExistingPassword,
        bool hasFallbackSmtp)
    {
        var errors = new List<CompanyEmailValidationError>();

        var fromEmail = input.FromEmail?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(fromEmail))
            errors.Add(new(nameof(input.FromEmail), Loc.T("Sender email address is required.")));
        else if (!IsValidEmail(fromEmail))
            errors.Add(new(nameof(input.FromEmail), Loc.T("Enter a valid sender email address (for example, hr@company.com).")));

        if (HasControlChars(input.FromName))
            errors.Add(new(nameof(input.FromName), Loc.T("Sender display name contains invalid characters.")));
        else if ((input.FromName?.Trim().Length ?? 0) > 120)
            errors.Add(new(nameof(input.FromName), Loc.T("Sender display name cannot exceed 120 characters.")));

        var replyTo = input.ReplyTo?.Trim();
        if (!string.IsNullOrWhiteSpace(replyTo) && !IsValidEmail(replyTo))
            errors.Add(new(nameof(input.ReplyTo), Loc.T("Enter a valid Reply-To email address.")));

        var isCompanyScope = scopeCompanyId.HasValue;
        var smtpHost = input.SmtpHost?.Trim();
        var smtpUser = input.SmtpUsername?.Trim();
        var smtpPass = input.SmtpPassword;
        var requireSmtpFields = isCompanyScope
            ? input.UseCustomSmtp
            : input.UseCustomSmtp || !string.IsNullOrWhiteSpace(smtpHost) || !string.IsNullOrWhiteSpace(smtpUser) || !string.IsNullOrEmpty(smtpPass) || !hasFallbackSmtp;

        if (requireSmtpFields)
        {
            if (string.IsNullOrWhiteSpace(smtpHost))
                errors.Add(new(nameof(input.SmtpHost), Loc.T("SMTP host is required when configuring an SMTP account.")));
            else if (!IsValidHost(smtpHost))
                errors.Add(new(nameof(input.SmtpHost), Loc.T("Enter a valid SMTP hostname (for example, mail.company.com) without http:// or spaces.")));

            var port = input.SmtpPort ?? DefaultSmtpPort;
            if (port is < 1 or > 65535)
                errors.Add(new(nameof(input.SmtpPort), Loc.T("Enter an SMTP port between 1 and 65535.")));

            if (HasControlChars(smtpUser) || (smtpUser?.Length ?? 0) > 254)
                errors.Add(new(nameof(input.SmtpUsername), Loc.T("SMTP username is invalid or exceeds 254 characters.")));

            if (!string.IsNullOrEmpty(smtpPass) && smtpPass.Length > 500)
                errors.Add(new(nameof(input.SmtpPassword), Loc.T("SMTP password cannot exceed 500 characters.")));

            if (!string.IsNullOrWhiteSpace(smtpUser) && string.IsNullOrEmpty(smtpPass) && !hasExistingPassword)
                errors.Add(new(nameof(input.SmtpPassword), Loc.T("Enter the SMTP password for this mailbox.")));
        }

        return errors;
    }

    public async Task<IReadOnlyList<CompanyEmailValidationError>> ValidateForScopeAsync(
        long? scopeCompanyId,
        CompanyEmailSettingsWriteInput input,
        CancellationToken ct = default)
    {
        var (companyRow, globalRow) = await LoadRowsAsync(scopeCompanyId, asNoTracking: true, ct);
        var targetRow = scopeCompanyId.HasValue ? companyRow : globalRow;
        var existingPayload = targetRow != null ? ReadPayload(targetRow.ValueJson) : null;

        var server = ReadServerFallback(preferAccountingFallback: false);
        var hasFallbackSmtp = !string.IsNullOrWhiteSpace(server?.Host)
            || (scopeCompanyId.HasValue && globalRow is { IsActive: true } && !string.IsNullOrWhiteSpace(ReadPayload(globalRow.ValueJson)?.SmtpHost));

        var sameSmtpAccount = existingPayload != null
            && string.Equals(NormalizeNullable(existingPayload.SmtpHost), NormalizeNullable(input.SmtpHost), StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeNullable(existingPayload.SmtpUsername), NormalizeNullable(input.SmtpUsername), StringComparison.Ordinal);
        var hasExistingPassword = sameSmtpAccount && TryInspectPassword(existingPayload?.EncryptedSmtpPassword, out _);

        return ValidateInput(scopeCompanyId, input, hasExistingPassword, hasFallbackSmtp);
    }

    public async Task<CompanyEmailSettingsView> SaveAsync(
        long? scopeCompanyId,
        CompanyEmailSettingsWriteInput input,
        long? actorUserId,
        CancellationToken ct = default)
    {
        var (companyRow, globalRow) = await LoadRowsAsync(scopeCompanyId, asNoTracking: false, ct);
        var targetRow = scopeCompanyId.HasValue ? companyRow : globalRow;
        var existingPayload = targetRow != null ? ReadPayload(targetRow.ValueJson) : null;

        var server = ReadServerFallback(preferAccountingFallback: false);
        var hasFallbackSmtp = !string.IsNullOrWhiteSpace(server?.Host)
            || (scopeCompanyId.HasValue && globalRow is { IsActive: true } && !string.IsNullOrWhiteSpace(ReadPayload(globalRow.ValueJson)?.SmtpHost));

        var sameSmtpAccount = existingPayload != null
            && string.Equals(NormalizeNullable(existingPayload.SmtpHost), NormalizeNullable(input.SmtpHost), StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeNullable(existingPayload.SmtpUsername), NormalizeNullable(input.SmtpUsername), StringComparison.Ordinal);
        var hasExistingPassword = sameSmtpAccount && TryInspectPassword(existingPayload?.EncryptedSmtpPassword, out _);

        var errors = ValidateInput(scopeCompanyId, input, hasExistingPassword, hasFallbackSmtp);
        if (errors.Count > 0)
            throw new InvalidOperationException(errors[0].Message);

        var now = DateTimeOffset.UtcNow;
        var isCompanyScope = scopeCompanyId.HasValue;
        var useCustomSmtp = isCompanyScope
            ? input.UseCustomSmtp
            : !string.IsNullOrWhiteSpace(input.SmtpHost);

        string? encryptedPassword = null;
        if (useCustomSmtp)
        {
            if (!string.IsNullOrEmpty(input.SmtpPassword))
                encryptedPassword = ProtectPassword(input.SmtpPassword);
            else if (sameSmtpAccount)
                encryptedPassword = existingPayload?.EncryptedSmtpPassword;
        }

        var payload = new StoredEmailConfig(
            FromEmail: input.FromEmail!.Trim(),
            FromName: NormalizeNullable(input.FromName),
            ReplyTo: NormalizeNullable(input.ReplyTo),
            UseCustomSmtp: useCustomSmtp,
            SmtpHost: useCustomSmtp ? NormalizeNullable(input.SmtpHost) : null,
            SmtpPort: useCustomSmtp ? NormalizePort(input.SmtpPort) : DefaultSmtpPort,
            EnableSsl: !useCustomSmtp || input.EnableSsl,
            SmtpUsername: useCustomSmtp ? NormalizeNullable(input.SmtpUsername) : null,
            EncryptedSmtpPassword: encryptedPassword);

        var serialized = JsonSerializer.Serialize(payload, JsonOptions);

        if (targetRow is null)
        {
            targetRow = new SystemSetting
            {
                CompanyId = scopeCompanyId,
                SettingKey = SettingKey,
                ValueJson = serialized,
                Description = "Outgoing sender email and optional SMTP transport configuration.",
                IsSensitive = true,
                IsActive = true,
                IsOverride = isCompanyScope,
                CreatedAt = now,
                CreatedBy = actorUserId,
                UpdatedAt = now,
                UpdatedBy = actorUserId
            };
            db.SystemSettings.Add(targetRow);
        }
        else
        {
            if (input.RowVersion is { Length: > 0 })
                db.Entry(targetRow).Property(x => x.RowVersion).OriginalValue = input.RowVersion;

            targetRow.ValueJson = serialized;
            targetRow.IsSensitive = true;
            targetRow.IsActive = true;
            targetRow.IsOverride = isCompanyScope;
            targetRow.UpdatedAt = now;
            targetRow.UpdatedBy = actorUserId;
        }

        await db.SaveChangesAsync(ct);

        audit.Record(
            "SystemSetting",
            AuditAction.Update,
            targetRow.Id,
            isCompanyScope
                ? $"Updated company outgoing email sender settings ({payload.FromEmail})."
                : $"Updated global outgoing email sender settings ({payload.FromEmail}).",
            new
            {
                Code = ParameterCode,
                Scope = isCompanyScope ? "Company" : "Global",
                CompanyId = scopeCompanyId,
                payload.FromEmail,
                payload.FromName,
                payload.ReplyTo,
                payload.UseCustomSmtp,
                payload.SmtpHost,
                payload.SmtpPort,
                payload.EnableSsl,
                HasUsername = !string.IsNullOrWhiteSpace(payload.SmtpUsername),
                HasPassword = !string.IsNullOrWhiteSpace(payload.EncryptedSmtpPassword)
            });
        await db.SaveChangesAsync(ct);

        return await GetViewAsync(scopeCompanyId, ct);
    }

    public async Task ResetToGlobalAsync(
        long companyId,
        byte[]? rowVersion,
        long? actorUserId,
        CancellationToken ct = default)
    {
        var row = await db.SystemSettings.FirstOrDefaultAsync(
            s => s.CompanyId == companyId && s.SettingKey == SettingKey && s.DeletedAt == null,
            ct);
        if (row is null) return;

        if (rowVersion is { Length: > 0 })
            db.Entry(row).Property(x => x.RowVersion).OriginalValue = rowVersion;

        row.IsOverride = false;
        row.IsSensitive = true;
        row.ValueJson = JsonSerializer.Serialize(new StoredEmailConfig(), JsonOptions);
        row.UpdatedAt = DateTimeOffset.UtcNow;
        row.UpdatedBy = actorUserId;

        audit.Record(
            "SystemSetting",
            AuditAction.Update,
            row.Id,
            "Reset company outgoing email sender settings to inherit Global default.",
            new { Code = ParameterCode, Scope = "InheritedFromGlobal", CompanyId = companyId });

        await db.SaveChangesAsync(ct);
    }

    private async Task<(SystemSetting? CompanyRow, SystemSetting? GlobalRow)> LoadRowsAsync(
        long? companyId,
        bool asNoTracking,
        CancellationToken ct)
    {
        IQueryable<SystemSetting> query = db.SystemSettings;
        if (asNoTracking) query = query.AsNoTracking();

        var rows = await query
            .Where(s => s.SettingKey == SettingKey
                && s.DeletedAt == null
                && (s.CompanyId == null || (companyId.HasValue && s.CompanyId == companyId.Value)))
            .ToListAsync(ct);

        var companyRow = companyId.HasValue ? rows.FirstOrDefault(r => r.CompanyId == companyId.Value) : null;
        var globalRow = rows.FirstOrDefault(r => r.CompanyId == null);
        return (companyRow, globalRow);
    }

    private ResolvedEmailSenderConfig? ReadServerFallback(bool preferAccountingFallback)
    {
        var recHost = NormalizeNullable(configuration["Recruitment:Smtp:Host"]);
        var recFrom = NormalizeNullable(configuration["Recruitment:Smtp:From"]);
        var recPort = configuration.GetValue("Recruitment:Smtp:Port", DefaultSmtpPort);
        var recUser = NormalizeNullable(configuration["Recruitment:Smtp:Username"]);
        var recPass = configuration["Recruitment:Smtp:Password"];
        var recFromName = FirstNonEmpty(configuration["Recruitment:Smtp:FromName"], "HQHRMS")!;
        var recReplyTo = NormalizeNullable(configuration["Recruitment:Smtp:ReplyTo"]);

        var accHost = NormalizeNullable(configuration["Smtp:Host"]);
        var accFrom = NormalizeNullable(configuration["Smtp:From"]);
        var accPort = configuration.GetValue("Smtp:Port", DefaultSmtpPort);
        var accSsl = configuration.GetValue("Smtp:EnableSsl", true);
        var accUser = NormalizeNullable(configuration["Smtp:User"]);
        var accPass = configuration["Smtp:Password"];

        if (preferAccountingFallback && !string.IsNullOrWhiteSpace(accHost) && !string.IsNullOrWhiteSpace(accFrom))
        {
            return new ResolvedEmailSenderConfig(accHost, NormalizePort(accPort), accSsl, accUser, accPass, accFrom, "HQHRMS", null, "ServerConfig");
        }

        if (!string.IsNullOrWhiteSpace(recHost) || !string.IsNullOrWhiteSpace(recFrom))
        {
            return new ResolvedEmailSenderConfig(
                recHost ?? string.Empty,
                NormalizePort(recPort),
                true,
                recUser,
                recPass,
                recFrom ?? string.Empty,
                recFromName,
                recReplyTo,
                "ServerConfig");
        }

        if (!string.IsNullOrWhiteSpace(accHost) || !string.IsNullOrWhiteSpace(accFrom))
        {
            return new ResolvedEmailSenderConfig(
                accHost ?? string.Empty,
                NormalizePort(accPort),
                accSsl,
                accUser,
                accPass,
                accFrom ?? string.Empty,
                "HQHRMS",
                null,
                "ServerConfig");
        }

        return null;
    }

    private string ProtectPassword(string plain)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plain);
        try
        {
            var protectedBytes = _protector.Protect(plainBytes);
            return Convert.ToBase64String(protectedBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    private string? UnprotectPassword(string? encryptedBase64)
    {
        if (string.IsNullOrWhiteSpace(encryptedBase64)) return null;
        try
        {
            var protectedBytes = Convert.FromBase64String(encryptedBase64);
            var plainBytes = _protector.Unprotect(protectedBytes);
            try
            {
                return Encoding.UTF8.GetString(plainBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plainBytes);
            }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private bool TryInspectPassword(string? encryptedBase64, out bool requiresReset)
    {
        requiresReset = false;
        if (string.IsNullOrWhiteSpace(encryptedBase64)) return false;
        var decrypted = UnprotectPassword(encryptedBase64);
        if (decrypted is null)
        {
            requiresReset = true;
            return false;
        }
        return true;
    }

    private static StoredEmailConfig? ReadPayload(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<StoredEmailConfig>(json, JsonOptions); }
        catch (JsonException) { return null; }
    }

    public static bool IsValidEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (trimmed.Length > 254 || HasControlChars(trimmed) || trimmed.Contains(' ')) return false;
        if (!MailboxAddress.TryParse(trimmed, out var parsed)) return false;
        if (!string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase)) return false;
        var at = parsed.Address.IndexOf('@');
        if (at <= 0 || at >= parsed.Address.Length - 3) return false;
        var domain = parsed.Address[(at + 1)..];
        return domain.Contains('.') && !domain.StartsWith('.') && !domain.EndsWith('.');
    }

    public static bool IsValidHost(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (trimmed.Length > 253 || HasControlChars(trimmed)) return false;
        return SafeHostRegex.IsMatch(trimmed);
    }

    private static bool HasControlChars(string? value) =>
        !string.IsNullOrEmpty(value) && value.Any(c => char.IsControl(c));

    private static int NormalizePort(int? port) =>
        port is >= 1 and <= 65535 ? port.Value : DefaultSmtpPort;

    private static string? NormalizeNullable(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private sealed record StoredEmailConfig(
        string? FromEmail = null,
        string? FromName = null,
        string? ReplyTo = null,
        bool UseCustomSmtp = false,
        string? SmtpHost = null,
        int? SmtpPort = null,
        bool EnableSsl = true,
        string? SmtpUsername = null,
        string? EncryptedSmtpPassword = null);
}
