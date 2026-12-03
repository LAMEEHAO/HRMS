using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    private static async Task CheckCandidateDetailsHttpAsync(HttpClient client,Scenario s)
    {
        client.DefaultRequestHeaders.Remove("X-Interview-Test-User");
        client.DefaultRequestHeaders.Add("X-Interview-Test-User",s.Hr.ToString());
        var careers=await client.GetAsync("/careers");
        Assert.Equal(HttpStatusCode.OK,careers.StatusCode);
        Assert.DoesNotContain("/Recruitment/PrivacyNotice",await careers.Content.ReadAsStringAsync());
        var response=await client.GetAsync($"/Dashboard/hr-manager/recruitment/candidates-applicants?mode=view&id={s.Application}");
        var html=await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        Assert.Contains("Privacy consent",html);Assert.Contains("Internal record review",html);
        Assert.Contains("candidate-stage-card",html);Assert.Contains("candidate-document-card",html);
        Assert.Contains("candidate-document-actions",html);
        Assert.Matches("<fieldset[^>]*disabled",html);
        Assert.Contains("name=\"Input.DataConsent\"",html);
        Assert.Contains("name=\"Input.Reopen\"",html);
        Assert.DoesNotContain("data-recruitment-list",html);
        Assert.True(Regex.Matches(html,"/Dashboard/recruitment-document/").Count>=2);
        Assert.Contains("/css/recruitment-ui.css",html);
        Assert.Matches("aria-current=\"page\"[^>]*href=\"[^\"]*/recruitment/candidates-applicants",html);
        foreach(var stage in new[]{"RecruitmentCandidates","RecruitmentOffers","RecruitmentInterviews","RecruitmentRequisitions","RecruitmentVacancies"})
        {
            response=await client.GetAsync($"/Dashboard/{stage}?roleDashboard=hr-manager");
            Assert.True(response.StatusCode==HttpStatusCode.OK,await response.Content.ReadAsStringAsync());
        }
        // Render every tab's empty archive with the real Razor application.
        // Search-query translation has a separate pre-existing backend defect.
        foreach(var section in new[]{"job-vacancies","candidates-applicants","employee-fill-up-forms","interviews","job-offers"})
        {
            response=await client.GetAsync($"/Dashboard/hr-manager/recruitment/{section}?RecordView=archived");
            html=await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode==HttpStatusCode.OK,html);
            Assert.Contains($"data-recruitment-section=\"{section}\"",html);
            Assert.Contains("No records to display",html);
            Assert.Contains("Try adjusting your filters",html);
            Assert.Contains("<span>Search</span>",html);
            Assert.DoesNotContain("<details class=\"recruitment-archive-tools\" open",html);
            Assert.Contains("aria-current=\"page\"",html);
            if(section=="interviews")
            {
                Assert.Contains("Interview records, scroll horizontally for more columns",html);
                Assert.Contains("Scroll horizontally to view all interview details",html);
            }
            if(section=="job-offers")
            {
                Assert.DoesNotContain("offer-workflow-settings",html);
                var setupResponse=await client.GetAsync("/Dashboard/OfferApprovalSetup?roleDashboard=hr-manager");
                Assert.Equal(HttpStatusCode.OK,setupResponse.StatusCode);
                var setupHtml=await setupResponse.Content.ReadAsStringAsync();
                Assert.Contains("offer approval workflow",setupHtml);
                Assert.Contains("name=\"OfferWorkflowInput.Id\"",setupHtml);

                var hubResponse=await client.GetAsync("/Dashboard/RecruitmentSetup?roleDashboard=hr-manager");
                Assert.Equal(HttpStatusCode.OK,hubResponse.StatusCode);
                var hubHtml=await hubResponse.Content.ReadAsStringAsync();
                Assert.Contains("Offer letter templates",hubHtml);
                Assert.DoesNotContain("Onboarding user groups setup",hubHtml);

                var groupsSetupResponse=await client.GetAsync("/Dashboard/hr-manager/recruitment-user-groups-setup");
                Assert.Equal(HttpStatusCode.OK,groupsSetupResponse.StatusCode);
                var groupsSetupHtml=await groupsSetupResponse.Content.ReadAsStringAsync();
                Assert.Contains("Assignable User Groups",groupsSetupHtml);
                Assert.Contains("name=\"AssignableRoleIds\"",groupsSetupHtml);

                var tokenMatch = Regex.Match(groupsSetupHtml, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
                Assert.True(tokenMatch.Success);
                var checkboxMatches = Regex.Matches(groupsSetupHtml, @"name=""AssignableRoleIds""\s+value=""(\d+)""");
                Assert.True(checkboxMatches.Count >= 1);
                var formValues = new List<KeyValuePair<string, string>>
                {
                    new("__RequestVerificationToken", WebUtility.HtmlDecode(tokenMatch.Groups[1].Value))
                };
                foreach (Match m in checkboxMatches)
                {
                    formValues.Add(new("AssignableRoleIds", m.Groups[1].Value));
                }
                var saveGroupsResp = await client.PostAsync("/Dashboard/hr-manager/recruitment-user-groups-setup", new FormUrlEncodedContent(formValues));
                Assert.Equal(HttpStatusCode.Redirect, saveGroupsResp.StatusCode);

                var templatesResponse=await client.GetAsync("/Dashboard/hr-manager/offer-letter-templates");
                Assert.Equal(HttpStatusCode.OK,templatesResponse.StatusCode);
                var templatesHtml=await templatesResponse.Content.ReadAsStringAsync();
                Assert.Contains("STANDARD_PERMANENT",templatesHtml);
                Assert.Contains("FIXED_TERM_CONTRACT",templatesHtml);
                Assert.Contains("EXECUTIVE_OFFER",templatesHtml);
            }
        }
    }

    private static async Task CheckConvertDossierHttpAsync(HttpClient client, HrmsLogin.Data.HrmsDbContext db, Scenario s, Microsoft.AspNetCore.DataProtection.IDataProtectionProvider protection)
    {
        var offerStatusRt = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
            db.ReferenceTypes, t => t.TypeCode == "OFFER_STATUS");
        if (offerStatusRt == null)
        {
            offerStatusRt = new HrmsLogin.Models.ReferenceType { TypeCode = "OFFER_STATUS", Name = "Offer Status", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(offerStatusRt);
            await db.SaveChangesAsync();
        }
        var acceptedStatus = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
            db.ReferenceValues, v => v.ReferenceTypeId == offerStatusRt.Id && v.ValueCode == "ACCEPTED" && v.CompanyId == null);
        if (acceptedStatus == null)
        {
            acceptedStatus = new HrmsLogin.Models.ReferenceValue { ReferenceTypeId = offerStatusRt.Id, ValueCode = "ACCEPTED", ValueName = "Offer Accepted", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(acceptedStatus);
            await db.SaveChangesAsync();
        }

        var personal = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Set<HrmsLogin.Models.ApplicantPersonalDetail>(), p => p.ApplicationId == s.Application && p.DeletedAt == null);
        var personalProtector = protection.CreateProtector("HRMS.PersonalData.v1");
        personal.DateOfBirth ??= new DateOnly(1990, 1, 1);
        personal.PassportExpiryDate = new DateOnly(2031, 6, 15);
        personal.WorkPassType = "EP Cat 1";
        personal.PermanentAddress ??= "456 Perm St, 50000";
        personal.EncryptedNricOrPassport = personalProtector.Protect(System.Text.Encoding.UTF8.GetBytes("900101-14-1234"));

        if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
                db.Set<HrmsLogin.Models.ApplicantDependent>(), d => d.ApplicationId == s.Application && d.DeletedAt == null))
        {
            db.Add(new HrmsLogin.Models.ApplicantDependent
            {
                ApplicationId = s.Application,
                FullName = "Junior Fic",
                DateOfBirth = new DateOnly(2019, 5, 1),
                CreatedAt = DateTimeOffset.UtcNow
            });
        }

        var statutory = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
            db.Set<HrmsLogin.Models.ApplicantStatutoryInfo>(), st => st.ApplicationId == s.Application && st.DeletedAt == null);
        if (statutory == null)
        {
            statutory = new HrmsLogin.Models.ApplicantStatutoryInfo
            {
                ApplicationId = s.Application,
                AccountHolderName = "Fictional Applicant Full",
                EncryptedBankAccountNo = personalProtector.Protect(System.Text.Encoding.UTF8.GetBytes("1234567890")),
                BankAccountNoLast4 = "7890",
                EncryptedEpfNo = personalProtector.Protect(System.Text.Encoding.UTF8.GetBytes("EPF123456")),
                EncryptedSocsoNo = personalProtector.Protect(System.Text.Encoding.UTF8.GetBytes("SOCSO654")),
                EncryptedEisNo = personalProtector.Protect(System.Text.Encoding.UTF8.GetBytes("EIS321")),
                EncryptedIncomeTaxNo = personalProtector.Protect(System.Text.Encoding.UTF8.GetBytes("TAX789")),
                PrehireSubmittedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            };
            db.Add(statutory);
        }

        var offer = new HrmsLogin.Models.JobOffer
        {
            ApplicationId = s.Application,
            PositionId = s.Position,
            OfferNo = $"OFF-CONV-{Guid.NewGuid().ToString("N")[..6]}",
            OfferDate = DateOnly.FromDateTime(DateTime.UtcNow),
            BasicSalary = 5500m,
            StatusId = acceptedStatus.Id,
            AcceptedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(offer);
        await db.SaveChangesAsync();

        if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
                db.Roles, r => r.RoleCode == "EMPLOYEE" && r.DeletedAt == null))
        {
            db.Add(new HrmsLogin.Models.Role { RoleCode = "EMPLOYEE", RoleName = "Employee", IsSystemRole = true, IsActive = true, CreatedAt = DateTimeOffset.UtcNow });
        }
        var restrictedTestRole = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
            db.Roles, r => r.RoleCode == "SUPER_ADMIN" && r.DeletedAt == null);
        if (restrictedTestRole == null)
        {
            restrictedTestRole = new HrmsLogin.Models.Role { RoleCode = "SUPER_ADMIN", RoleName = "Super Admin", IsSystemRole = true, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(restrictedTestRole);
        }
        await db.SaveChangesAsync();

        if (!await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
                db.RecruitmentRestrictedRoles, r => r.CompanyId == s.Company && r.RoleId == restrictedTestRole.Id))
        {
            db.Add(new HrmsLogin.Models.RecruitmentRestrictedRole
            {
                CompanyId = s.Company,
                RoleId = restrictedTestRole.Id,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var testGrade = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(
            db.JobGrades, g => g.GradeCode == "TEST_CEO");
        if (testGrade == null)
        {
            testGrade = new HrmsLogin.Models.JobGrade { GradeCode = "TEST_CEO", GradeName = "Executive Lead", GradeLevel = 8, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(testGrade);
            await db.SaveChangesAsync();
        }
        var offerPosition = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Positions, p => p.Id == s.Position);
        offerPosition.JobGradeId = testGrade.Id;
        var hrEmployee = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Employees, e => e.Id == s.Hr);
        hrEmployee.PositionId = offerPosition.Id;
        hrEmployee.JobGradeId = testGrade.Id;
        hrEmployee.SuperiorId = null;
        await db.SaveChangesAsync();

        var convertResp = await client.GetAsync($"/Dashboard/hr-manager/recruitment/job-offers?mode=convert&id={offer.Id}");
        var convertHtml = await convertResp.Content.ReadAsStringAsync();
        Assert.True(convertResp.StatusCode == HttpStatusCode.OK, convertHtml);
        var userGroupSelectMatch = Regex.Match(convertHtml, @"<select[^>]*name=""Input\.UserGroupId""[^>]*>[\s\S]*?</select>");
        Assert.True(userGroupSelectMatch.Success);
        Assert.Contains(">Employee</option>", userGroupSelectMatch.Value);
        Assert.DoesNotContain(">Super Admin</option>", userGroupSelectMatch.Value);
        Assert.DoesNotMatch(@"<option value=""\d+""[^>]*selected", userGroupSelectMatch.Value);

        var supervisorSelectMatch = Regex.Match(convertHtml, @"<select[^>]*name=""Input\.SuperiorId""[^>]*>[\s\S]*?</select>");
        Assert.True(supervisorSelectMatch.Success);
        Assert.Contains("replaces", supervisorSelectMatch.Value);
        Assert.Contains($"<option value=\"{s.Hr}\">", supervisorSelectMatch.Value);
        Assert.Contains("Supervisors with a higher grade level are listed (same tier is allowed only for the highest active job grade).", convertHtml);
        foreach (var expected in new[]
        {
            "Employee Fill-Up Form Received",
            "data-prehire-tab=\"all\"",
            "Personal, Identity &amp; Addresses",
            "Dependants (1)",
            "EP Cat 1",
            "0312345678",
            "Ipoh",
            "456 Perm St, 50000",
            "Junior Fic",
            "Dean List",
            "IEEE",
            "Mandarin",
            "Rel Fic",
            "Side Venture",
            "fictional.pdf",
            "Recruitment privacy consent",
            "Company Operational Conversion Settings"
        })
        {
            Assert.Contains(expected, convertHtml);
        }

        foreach (var excluded in new[]
        {
            "Old IC No.",
            "A9988776",
            "Expected Salary",
            "Present Basic Salary",
            "Presently pursuing course",
            "Part-time MSc",
            "Current employment",
            "Current Test Corp",
            "Health &amp; medical",
            "Asthma",
            "Professional references",
            "Involved in any IR cases",
            "Resolved 2021",
            "Vacancy discovery",
            "Pre-Interview Evaluation Questions"
        })
        {
            Assert.DoesNotContain(excluded, convertHtml);
        }
    }
}
