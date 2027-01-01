using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class CommunicationAudienceQueryTests
{
    [Fact]
    public void Employee_visibility_and_recipients_translate_audience_filters()
    {
        using var db = new HrmsLogin.Data.HrmsDbContext(new DbContextOptionsBuilder<HrmsLogin.Data.HrmsDbContext>()
            .UseSqlServer("Server=localhost;Database=QueryTranslationOnly;Integrated Security=true").Options);
        var service = new CommunicationsService(db, null!, null!, null!);
        var access = new CommunicationAccess(1, 2, new ModuleAccess(1, "announcements", "announcements",
            "Announcements", "Communications", false, false, false, false, false, false));

        var visibility = service.Visible(access, CommunicationsService.Announcements, DateTimeOffset.UtcNow, false).ToQueryString();
        var recipients = service.Recipients(Guid.NewGuid()).ToQueryString();

        Assert.Contains("communication_audience_department", visibility);
        Assert.Contains("communication_audience_department", recipients);
        Assert.Contains("communication_audience_recipient", visibility);
        Assert.Contains("communication_audience_recipient", recipients);
    }
}

public sealed class CommunicationsTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Communications_are_scoped_by_company_and_published_announcements_queue_email()
    {
        var root = ModuleAuditNavigationMigrationTests.Root();
        var company = ModuleAuditTestSetup.Company();
        var otherCompany = ModuleAuditTestSetup.Company();
        long userId, excludedUserId, departmentId;
        await using (var db = fixture.NewContext())
        {
            db.AddRange(company, otherCompany);
            await db.SaveChangesAsync();
            var department = new Department { CompanyId = company.Id, DepartmentCode = "OPS", DepartmentName = "Operations" };
            var excludedDepartment = new Department { CompanyId = company.Id, DepartmentCode = "FIN", DepartmentName = "Finance" };
            db.AddRange(department, excludedDepartment);
            await db.SaveChangesAsync();
            departmentId = department.Id;
            var employee = new Employee { CompanyId = company.Id, DepartmentId = department.Id, FullName = "Example employee", IsActive = true };
            var excluded = new Employee { CompanyId = company.Id, DepartmentId = excludedDepartment.Id, FullName = "Other department employee", IsActive = true };
            db.AddRange(employee, excluded);
            await db.SaveChangesAsync();
            var user = new UserAccount { EmployeeId = employee.Id, Email = "comms@gmail.com", IsActive = true };
            var excludedUser = new UserAccount { EmployeeId = excluded.Id, Email = "comms-excluded@example.com", IsActive = true };
            db.AddRange(user, excludedUser);
            await db.SaveChangesAsync();
            userId = user.Id;
            excludedUserId = excludedUser.Id;
            var adminRole = new Role { RoleCode = "SUPER_ADMIN", RoleName = "Super Admin", IsActive = true };
            db.Add(adminRole);
            await db.SaveChangesAsync();
            db.UserRoles.Add(new UserRole { UserId = userId, RoleId = adminRole.Id, ValidFrom = new DateOnly(2020, 1, 1) });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("""
                DROP TABLE dbo.communication_audience_recipient, dbo.communication_audience_department, dbo.communication_read, dbo.communication_history, dbo.communication_file,
                    dbo.communication_delivery, dbo.communication_audience, dbo.communication_templates, dbo.communication_items;
                """);
            var migration = await File.ReadAllTextAsync(Path.Combine(root, "Database/209_Communications.sql"));
            await db.Database.ExecuteSqlRawAsync(migration);
            await db.Database.ExecuteSqlRawAsync(migration);
            var audienceMigration = await File.ReadAllTextAsync(Path.Combine(root, "Database/211_CommunicationAudienceAndAcknowledgements.sql"));
            await db.Database.ExecuteSqlRawAsync(audienceMigration);
            await db.Database.ExecuteSqlRawAsync(audienceMigration);
            var individualMigration = await File.ReadAllTextAsync(Path.Combine(root, "Database/233_AnnouncementIndividualRecipients.sql"));
            await db.Database.ExecuteSqlRawAsync(individualMigration);
            await db.Database.ExecuteSqlRawAsync(individualMigration);
            Assert.Equal(3, await db.Set<CommunicationTemplate>().CountAsync());
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(CommunicationsModel).Assembly.GetName().Name,
            ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new Identity(userId, excludedUserId, company.Id, otherCompany.Id));
        builder.Services.AddAuthentication("CommsTest").AddScheme<AuthenticationSchemeOptions, RequestAuthentication>("CommsTest", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddLocalization();
        builder.Services.AddSingleton(new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root, "Resources", "i18n")));
        builder.Services.AddRazorPages();
        builder.Services.AddScoped(_ => fixture.NewContext());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>();
        builder.Services.AddSingleton<ISystemThemeService, TestTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();
        builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>();
        builder.Services.AddScoped<ICompanyContextService, CompanyContextService>();
        builder.Services.AddScoped<ISystemParameterService, SystemParameterService>();
        builder.Services.AddScoped<INavigationPermissionService, TestNavigation>();
        builder.Services.AddScoped<CommunicationsService>();
        var mail = new RecordingEmailSender();
        builder.Services.AddSingleton<IHrmsEmailSender>(mail);
        builder.Services.Configure<NotificationOptions>(o => o.PublicBaseUrl = "https://hrms.example.invalid/");
        await using var host = builder.Build();
        host.UseDeveloperExceptionPage();
        host.UseRouting();
        host.UseAuthentication();
        host.UseAuthorization();
        host.MapRazorPages();
        await host.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };

        const string announcements = "/Dashboard/hr-manager/communications/announcements";
        const string circulars = "/Dashboard/hr-manager/communications/circulars";
        string Token(string html) => WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        static string FormAction(string html, string handler)
        {
            var action = Regex.Matches(html, @"<form\b[^>]*\baction=""([^""]+)""[^>]*>", RegexOptions.IgnoreCase)
                .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value))
                .FirstOrDefault(url => url.Contains($"handler={handler}", StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrEmpty(action), $"The rendered page did not generate a form action for {handler}. {string.Join(" ", Regex.Matches(html, "<form[^>]*>").Select(m => m.Value))}");
            return action!;
        }
        var admin = await client.GetStringAsync(announcements);
        Assert.Contains("New announcement", admin);
        Assert.Contains("Publication schedule", admin);
        var templates = await client.GetStringAsync(announcements + "?area=templates");
        using (var template = await client.PostAsync(FormAction(templates, "Template"), new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(templates), ["action"] = "save",
                ["name"] = "Maintenance template", ["title"] = "Maintenance", ["message"] = "Service window", ["category"] = "Important"
            })))
            Assert.Equal(HttpStatusCode.Redirect, template.StatusCode);
        Assert.Contains("Maintenance template", await client.GetStringAsync(announcements + "?area=templates"));

        var token = Token(admin);
        Assert.NotEmpty(token);
        var data = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["Input.Title"] = "Planned maintenance", ["Input.Message"] = "Service window",
            ["Input.Category"] = "Important", ["Input.DepartmentIds"] = departmentId.ToString(), ["Input.ConfirmedCount"] = "1",
            ["Input.SendEmail"] = "true", ["intent"] = "publish"
        };
        using (var unmatched = await client.PostAsync(announcements, new FormUrlEncodedContent(data)))
            Assert.Equal(HttpStatusCode.BadRequest, unmatched.StatusCode);
        data["Input.ConfirmedCount"] = "2";
        using (var invalid = await client.PostAsync(FormAction(admin, "Save"), new FormUrlEncodedContent(data)))
        {
            Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
            var retry = await invalid.Content.ReadAsStringAsync();
            Assert.Contains("audience count changed", retry);
            Assert.Contains("Planned maintenance", retry);
            Assert.Contains("data-comms-open=\"true\"", retry);
        }
        data["Input.ConfirmedCount"] = "1";
        using var saved = await client.PostAsync(FormAction(admin, "Save"), new FormUrlEncodedContent(data));
        Assert.True(saved.StatusCode == HttpStatusCode.Redirect, await saved.Content.ReadAsStringAsync());
        var announcementDetails = saved.Headers.Location!.OriginalString;
        var detailHtml = await client.GetStringAsync(announcementDetails);
        Assert.Contains("1 eligible recipients · 0 sent", detailHtml);
        var backLink = WebUtility.HtmlDecode(Regex.Match(detailHtml, "class=\"comms-back\" href=\"([^\"]+)\"").Groups[1].Value);
        Assert.Equal(announcements, backLink.Split('?')[0]);
        Assert.Empty(mail.Messages);
        using (var testEmail = await client.PostAsync(FormAction(detailHtml, "Email"), new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(detailHtml), ["test"] = "true" })))
            Assert.Equal(HttpStatusCode.Redirect, testEmail.StatusCode);
        Assert.StartsWith("[Test]", Assert.Single(mail.Messages).Subject);
        Assert.Contains("data-announcement-admin", detailHtml);
        Assert.Contains("Remind all pending (1)", detailHtml);
        using (var reminder = await client.PostAsync(FormAction(detailHtml, "Remind"), new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(detailHtml), ["count"] = "1" })))
        {
            Assert.Equal(HttpStatusCode.Redirect, reminder.StatusCode);
            Assert.Contains("detailTab=ack", reminder.Headers.Location!.OriginalString);
        }
        Assert.Equal("comms@gmail.com", Assert.Single(mail.Messages, message =>
            message.Subject == "Reminder to acknowledge: Planned maintenance").To);
        using (var duplicate = await client.PostAsync(FormAction(detailHtml, "Command"), new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(detailHtml), ["command"] = "duplicate" })))
            Assert.Equal(HttpStatusCode.Redirect, duplicate.StatusCode);

        using (var queued = await client.PostAsync(FormAction(detailHtml, "Email"),
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(detailHtml), ["count"] = "1" })))
            Assert.Equal(HttpStatusCode.Redirect, queued.StatusCode);
        await using (var db = fixture.NewContext())
        {
            var delivery = Assert.Single(await db.Set<CommunicationDelivery>().ToListAsync());
            Assert.Equal("Queued", delivery.State);
            Assert.Equal(company.Id, delivery.CompanyId);
            Assert.Contains("workspace=employee", delivery.Link);
        }

        var scheduledData = new Dictionary<string, string>(data)
        {
            ["Input.Title"] = "Scheduled maintenance", ["Input.PublishLater"] = "true",
            ["Input.StartsAt"] = DateTime.UtcNow.AddDays(2).ToString("yyyy-MM-ddTHH:mm")
        };
        using (var scheduled = await client.PostAsync(FormAction(admin, "Save"), new FormUrlEncodedContent(scheduledData)))
            Assert.Equal(HttpStatusCode.Redirect, scheduled.StatusCode);
        // Select an employee outside the original department audience.
        const string individualTitle = "Individual announcement";
        Assert.Contains("comms-excluded@example.com", admin);
        var individualData = new Dictionary<string, string>(data)
        {
            ["Input.Title"] = individualTitle, ["Input.RecipientUserIds"] = excludedUserId.ToString()
        };
        using (var mixed = await client.PostAsync(FormAction(admin, "Save"), new FormUrlEncodedContent(individualData)))
        {
            Assert.Equal(HttpStatusCode.OK, mixed.StatusCode);
            Assert.Contains("Select only available individual recipients", await mixed.Content.ReadAsStringAsync());
        }
        individualData.Remove("Input.DepartmentIds");
        using (var targeted = await client.PostAsync(FormAction(admin, "Save"), new FormUrlEncodedContent(individualData)))
            Assert.Equal(HttpStatusCode.Redirect, targeted.StatusCode);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HrmsLogin.Data.HrmsDbContext>();
            var service = scope.ServiceProvider.GetRequiredService<CommunicationsService>();
            var item = await db.Set<CommunicationItem>().SingleAsync(i => i.Title == individualTitle);
            ClaimsPrincipal EmployeePrincipal(long id) => new(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, id.ToString()),
                new Claim(CompanyClaims.CompanyId, company.Id.ToString())
            ], "CommsTest"));
            var selected = await service.DashboardAnnouncementsAsync(EmployeePrincipal(excludedUserId), [], default);
            var unselected = await service.DashboardAnnouncementsAsync(EmployeePrincipal(userId), [], default);
            Assert.Contains(selected.Recent, row => row.Id == item.Id && row.Unread);
            Assert.DoesNotContain(unselected.Recent, row => row.Id == item.Id);
            var notification = Assert.Single(await db.NotificationRecipients.Where(n => n.State == item.Id.ToString()).ToListAsync());
            Assert.Equal(excludedUserId, notification.UserId);
            var notificationAccess = ActivatorUtilities.CreateInstance<NotificationAccess>(scope.ServiceProvider);
            Assert.True(await notificationAccess.CanViewAsync(notification, default));
            notification.UserId = userId;
            Assert.False(await notificationAccess.CanViewAsync(notification, default));
            var email = Assert.Single(await db.Set<CommunicationDelivery>().Where(d => d.ItemId == item.Id).ToListAsync());
            Assert.Equal(excludedUserId, email.UserId);
        }

        using (var worker = new CommunicationsEmailWorker(host.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new NotificationOptions()), Microsoft.Extensions.Logging.Abstractions.NullLogger<CommunicationsEmailWorker>.Instance))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            await worker.StartAsync(timeout.Token);
            await using var deliveryCheck = fixture.NewContext();
            while (await deliveryCheck.Set<CommunicationDelivery>().CountAsync(delivery => delivery.State == "Sent", timeout.Token) < 2)
                await Task.Delay(150, timeout.Token);
            await worker.StopAsync(timeout.Token);

            var delivered = Assert.Single(mail.Messages, message => message.Subject == "Planned maintenance");
            Assert.Equal("comms@gmail.com", delivered.To);
            Assert.NotNull(delivered.Html);
            Assert.Contains("Planned maintenance", delivered.Html);
            Assert.Contains("View announcement", delivered.Html);
            Assert.DoesNotContain(mail.Messages, message => message.Subject == "Scheduled maintenance");
            Assert.Equal("comms-excluded@example.com", Assert.Single(mail.Messages, message => message.Subject == individualTitle).To);
            Assert.Equal(1, await deliveryCheck.Set<CommunicationDelivery>().CountAsync(delivery => delivery.State == "Queued"));
        }

        // Verify optional SendEmail = false publishes without queueing email
        var noEmailData = new Dictionary<string, string>(data)
        {
            ["Input.Title"] = "Minor office note",
            ["Input.SendEmail"] = "false"
        };
        using (var noEmailRes = await client.PostAsync(FormAction(admin, "Save"), new FormUrlEncodedContent(noEmailData)))
            Assert.Equal(HttpStatusCode.Redirect, noEmailRes.StatusCode);
        await using (var noEmailCheck = fixture.NewContext())
        {
            var minorItem = await noEmailCheck.Set<CommunicationItem>().SingleAsync(i => i.Title == "Minor office note");
            Assert.Equal(0, await noEmailCheck.Set<CommunicationDelivery>().CountAsync(d => d.ItemId == minorItem.Id));
        }

        var circularAdmin = await client.GetStringAsync(circulars);
        using var upload = new MultipartFormDataContent();
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(circularAdmin), ["Input.Title"] = "Workplace circular", ["Input.Category"] = "HR",
            ["Input.Reference"] = "", ["Input.EffectiveDate"] = "2026-11-27", ["Input.DepartmentIds"] = departmentId.ToString(),
            ["Input.ConfirmedCount"] = "1", ["intent"] = "publish"
        }) upload.Add(new StringContent(value), key);
        upload.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.5\n%%EOF")), "Input.MainPdf", "circular.pdf");
        using var published = await client.PostAsync(FormAction(circularAdmin, "Save"), upload);
        Assert.Equal(HttpStatusCode.Redirect, published.StatusCode);

        await using var check = fixture.NewContext();
        var circular = await check.Set<CommunicationItem>().SingleAsync(i => i.Kind == "circulars");
        Assert.Equal("CIR-2026-001", circular.Reference);
        var file = await check.Set<CommunicationFile>().SingleAsync();
        var download = $"{circulars}/{circular.Id}?handler=File&file={file.Id}&inline=true";
        client.DefaultRequestHeaders.Add("X-Employee", "true");
        var employeeHtml = await client.GetStringAsync(announcements);
        Assert.Contains("Planned maintenance", employeeHtml);
        Assert.DoesNotContain("New announcement", employeeHtml);
        data["__RequestVerificationToken"] = token;
        using var rejected = await client.PostAsync(FormAction(admin, "Save"), new FormUrlEncodedContent(data));
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        var readHtml = await client.GetStringAsync(announcementDetails.Split('?')[0] + "?area=employee");
        Assert.Contains("announcement-detail", readHtml);
        var closeLink = WebUtility.HtmlDecode(Regex.Match(readHtml, "data-close-link=\"([^\"]+)\"").Groups[1].Value);
        Assert.Equal(announcements, closeLink.Split('?')[0]);
        var listAfterClose = await client.GetStringAsync(closeLink);
        Assert.DoesNotContain("data-comms-open=\"true\"", listAfterClose);
        Assert.Contains("data-announcement-popup=\"announcement-detail-", listAfterClose);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync(announcementDetails.Split('?')[0] + "?handler=Read")).StatusCode);
        var library = await client.GetStringAsync(circulars);
        Assert.Contains("November 2026", library);
        Assert.Contains("CIR-2026-001", library);
        var circularDetail = await client.GetStringAsync($"{circulars}/{circular.Id}");
        Assert.Contains("Circular PDF viewer", circularDetail);
        Assert.DoesNotContain("Acknowledge reading", readHtml);
        var previewHtml = await client.GetStringAsync(announcementDetails.Split('?')[0] + "?handler=Preview");
        Assert.Contains("data-announcement-preview", previewHtml);
        Assert.DoesNotContain("Acknowledge reading", previewHtml);

        var action = FormAction(circularDetail, "Acknowledge");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var acknowledged = await client.PostAsync(action, new FormUrlEncodedContent(
                new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(circularDetail) }));
            Assert.Equal(HttpStatusCode.Redirect, acknowledged.StatusCode);
        }
        Assert.Equal(circular.Id, await check.Set<CommunicationRead>()
            .Where(read => read.AcknowledgedAt != null).Select(read => read.ItemId).SingleAsync());
        client.DefaultRequestHeaders.Add("X-Other-Department", "true");
        Assert.DoesNotContain("Planned maintenance", await client.GetStringAsync(announcements));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(download)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Other-Department");
        Assert.Equal("application/pdf", (await client.GetAsync(download)).Content.Headers.ContentType?.MediaType);
        client.DefaultRequestHeaders.Add("X-Other-Company", "true");
        Assert.DoesNotContain("Planned maintenance", await client.GetStringAsync(announcements));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(download)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Other-Company");
        client.DefaultRequestHeaders.Remove("X-Employee");
        var deletePage = await client.GetStringAsync($"{circulars}/{circular.Id}");
        Assert.Contains("1 of 1", deletePage);
        Assert.DoesNotContain("Other department employee", deletePage);
        using var deleted = await client.PostAsync(FormAction(deletePage, "Command"), new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(deletePage), ["command"] = "delete" }));
        Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
        Assert.False(await check.Set<CommunicationItem>().AnyAsync(i => i.Id == circular.Id));
        using var expired = await client.PostAsync(FormAction(detailHtml, "Command"), new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(detailHtml), ["command"] = "expire" }));
        Assert.Equal(HttpStatusCode.Redirect, expired.StatusCode);
        client.DefaultRequestHeaders.Add("X-Employee", "true");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(download)).StatusCode);
        Assert.DoesNotContain("Planned maintenance", await client.GetStringAsync(announcements));
        Assert.Contains("Planned maintenance", await client.GetStringAsync(announcements + "?filter=Past"));

        // Verify announcement binary image + file attachment upload, inline serving, and Option A email summary
        client.DefaultRequestHeaders.Remove("X-Employee");
        var validPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };
        using (var mediaUpload = new MultipartFormDataContent())
        {
            foreach (var (key, value) in new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(admin), ["Input.Title"] = "Company townhall", ["Input.Message"] = "See poster and agenda.",
                ["Input.Category"] = "Info", ["Input.DepartmentIds"] = departmentId.ToString(), ["Input.ConfirmedCount"] = "1",
                ["Input.SendEmail"] = "false", ["intent"] = "publish"
            }) mediaUpload.Add(new StringContent(value), key);
            mediaUpload.Add(new ByteArrayContent(validPng), "Input.Files", "poster.png");
            mediaUpload.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("Agenda item 1")), "Input.Files", "agenda.txt");
            using var mediaSaved = await client.PostAsync(FormAction(admin, "Save"), mediaUpload);
            Assert.Equal(HttpStatusCode.Redirect, mediaSaved.StatusCode);
        }
        var townhall = await check.Set<CommunicationItem>().SingleAsync(i => i.Title == "Company townhall");
        var townhallFiles = await check.Set<CommunicationFile>().Where(f => f.ItemId == townhall.Id).OrderBy(f => f.Name).ToListAsync();
        Assert.Equal(2, townhallFiles.Count);
        var posterFile = townhallFiles.Single(f => f.Name == "poster.png");
        Assert.Equal("image/png", (await client.GetAsync($"{announcements}/{townhall.Id}?handler=File&file={posterFile.Id}&inline=true")).Content.Headers.ContentType?.MediaType);
        await check.Companies.Where(c => c.Id == company.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LogoUrl, "https://example.com/company-logo.png"));
        var townhallEmail = await new CommunicationsService(check, null!, null!, null!).BuildEmailAsync(townhall, "comms@gmail.com", company.Id, "https://hrms.example.invalid/test");
        Assert.Contains("https://example.com/company-logo.png", townhallEmail.Html);
        Assert.Contains("2 attachments included", townhallEmail.Html);
        Assert.Contains("poster.png", townhallEmail.Html);
        Assert.Contains("agenda.txt", townhallEmail.Html);
        Assert.NotNull(townhallEmail.InlineImages);
        Assert.Contains(townhallEmail.InlineImages!, img => img.ContentType == "image/png");

        // Verify circular description, unified upload without PDF, and removing an uploaded file on edit
        var circPage = await client.GetStringAsync(circulars);
        using (var circUpload = new MultipartFormDataContent())
        {
            foreach (var (key, value) in new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(circPage), ["Input.Title"] = "Office map update",
                ["Input.Message"] = "Updated floor plan and notes.", ["Input.Category"] = "General",
                ["Input.Reference"] = "", ["Input.EffectiveDate"] = "2026-12-01", ["Input.DepartmentIds"] = departmentId.ToString(),
                ["Input.ConfirmedCount"] = "1", ["intent"] = "publish"
            }) circUpload.Add(new StringContent(value), key);
            circUpload.Add(new ByteArrayContent(validPng), "Input.Files", "floorplan.png");
            circUpload.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("Desk assignments")), "Input.Files", "notes.txt");
            using var circSaved = await client.PostAsync(FormAction(circPage, "Save"), circUpload);
            Assert.Equal(HttpStatusCode.Redirect, circSaved.StatusCode);
        }
        var mapCircular = await check.Set<CommunicationItem>().SingleAsync(i => i.Title == "Office map update");
        Assert.Equal("Updated floor plan and notes.", mapCircular.Message);
        var mapFiles = await check.Set<CommunicationFile>().Where(f => f.ItemId == mapCircular.Id).OrderBy(f => f.Name).ToListAsync();
        Assert.Equal(2, mapFiles.Count);
        var mapDetailHtml = await client.GetStringAsync($"{circulars}/{mapCircular.Id}");
        Assert.Contains("Updated floor plan and notes.", mapDetailHtml);
        Assert.Contains("floorplan.png", mapDetailHtml);
        Assert.Contains("notes.txt", mapDetailHtml);

        var fileToRemove = mapFiles.Single(f => f.Name == "notes.txt");
        using (var editUpload = new MultipartFormDataContent())
        {
            foreach (var (key, value) in new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = Token(mapDetailHtml), ["Input.Title"] = "Office map update",
                ["Input.Message"] = "Updated floor plan only.", ["Input.Category"] = "General",
                ["Input.Reference"] = mapCircular.Reference ?? "", ["Input.EffectiveDate"] = "2026-12-01",
                ["Input.DepartmentIds"] = departmentId.ToString(), ["Input.ConfirmedCount"] = "1",
                ["Input.Version"] = Convert.ToBase64String(mapCircular.Version),
                ["Input.RemovedFileIds"] = fileToRemove.Id.ToString(), ["intent"] = "update"
            }) editUpload.Add(new StringContent(value), key);
            using var edited = await client.PostAsync(FormAction(mapDetailHtml, "Save"), editUpload);
            Assert.Equal(HttpStatusCode.Redirect, edited.StatusCode);
        }
        var remainingMapFiles = await check.Set<CommunicationFile>().AsNoTracking().Where(f => f.ItemId == mapCircular.Id).ToListAsync();
        Assert.Equal("floorplan.png", Assert.Single(remainingMapFiles).Name);
    }

    private sealed record Identity(long UserId, long ExcludedUserId, long CompanyId, long OtherCompanyId);
    private sealed class RequestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder, Identity identity) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var company = Request.Headers.ContainsKey("X-Other-Company") ? identity.OtherCompanyId : identity.CompanyId;
            var user = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, (Request.Headers.ContainsKey("X-Other-Department") ? identity.ExcludedUserId : identity.UserId).ToString()),
                new Claim(ClaimTypes.Role, "HR_MANAGER"),
                new Claim(CompanyClaims.CompanyId, company.ToString())
            ], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, Scheme.Name)));
        }
    }

    private sealed class TestNavigation(IHttpContextAccessor http) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default)
        {
            var manage = http.HttpContext?.Request.Headers.ContainsKey("X-Employee") != true;
            return Task.FromResult<ModuleAccess?>(slug is "announcements" or "circulars"
                ? new(1, slug, slug, slug, "Communications", manage, manage, manage, manage, false, false) : null);
        }
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) =>
            Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? user, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
