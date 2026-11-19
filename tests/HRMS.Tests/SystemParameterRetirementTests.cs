using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class SystemParameterRetirementTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Theory]
    [InlineData(null)]
    [InlineData(1L)]
    [InlineData(2L)]
    [InlineData(3L)]
    public async Task RetiredBrandingIsNotExposedEditableOrReseeded(long? companyId)
    {
        await using var db = fixture.NewContext();
        var legacy = new SystemSetting
        {
            CompanyId = companyId, SettingKey = "parameter.system_name",
            ValueJson = "{\"value\":\"Previous custom branding\"}", CreatedAt = DateTimeOffset.UtcNow
        };
        var legacyDefaultCompany = new SystemSetting
        {
            CompanyId = companyId, SettingKey = "parameter.default_company", IsOverride = companyId.HasValue,
            ValueJson = "{\"name\":\"Default Company\",\"category\":\"General\",\"value\":\"1\",\"dataType\":\"Company\",\"editable\":true}",
            CreatedAt = DateTimeOffset.UtcNow
        };
        var country = new SystemSetting
        {
            CompanyId = companyId, SettingKey = "parameter.default_country", IsOverride = true,
            ValueJson = "{\"value\":\"Singapore\"}", CreatedAt = DateTimeOffset.UtcNow
        };
        db.SystemSettings.AddRange(legacy, legacyDefaultCompany, country);
        await db.SaveChangesAsync();
        var claims = companyId.HasValue ? new[] { new Claim(CompanyClaims.CompanyId, companyId.ToString()!) } : [];
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext
        { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) } };
        var service = new SystemParameterService(db, new CurrentCompanyContext(http));

        var parameters = await service.GetSafeParametersAsync();
        Assert.DoesNotContain(parameters, p => p.Code == "SYSTEM_NAME" || p.Name == "System Name");
        Assert.DoesNotContain(parameters, p => p.Code == "DEFAULT_COMPANY" || p.Name == "Default Company");
        Assert.Null(service.ToView(legacy));
        Assert.Null(service.ToView(legacyDefaultCompany));
        Assert.Null(await service.FindSafeSettingAsync(legacy.Id));
        Assert.Null(await service.FindSafeSettingAsync(legacyDefaultCompany.Id));
        Assert.Equal("Singapore", (await service.GetRuntimeValuesAsync()).DefaultCountry);
        Assert.Equal("HQ HRMS", (await service.GetRuntimeValuesAsync()).SystemName);

        legacy.IsActive = false;
        legacy.DeletedAt = DateTimeOffset.UtcNow;
        legacyDefaultCompany.IsActive = false;
        legacyDefaultCompany.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        await service.EnsureReadyAsync();
        Assert.Equal(1, await db.SystemSettings.CountAsync(s => s.CompanyId == companyId && s.SettingKey == "parameter.system_name"));
        Assert.Equal(1, await db.SystemSettings.CountAsync(s => s.CompanyId == companyId && s.SettingKey == "parameter.default_company"));
        Assert.Contains(parameters, p => p.Code == "DEFAULT_COUNTRY");
        Assert.Contains(parameters, p => p.Code == "SESSION_TIMEOUT");
    }
}
