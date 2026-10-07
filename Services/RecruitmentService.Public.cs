using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace HrmsLogin.Services;

public sealed record PublicVacancyView(long VacancyId, string Company, string VacancyCode, string Title,
    string Position, string Department, string? Site, string? EmploymentType, string? Description,
    string? Requirements, DateOnly OpeningDate, DateOnly? ClosingDate, int Openings,
    IReadOnlyList<ReferenceValue> Sources);

public sealed partial class RecruitmentService
{
    private sealed record PublicVacancyToken(long CompanyId,long VacancyId,long ExpiresAtUnix);
    private const string PublicVacancyPurpose = "Recruitment.PublicVacancy.v1";

    public async Task<string> CreatePublicVacancyTokenAsync(long vacancyId,IDataProtectionProvider protection,CancellationToken ct)
    {
        if(security!=null)_=await security.AccessAsync(RecruitmentModuleSlugs.Canonical,ct);
        var vacancy=await db.Set<JobVacancy>().AsNoTracking().SingleOrDefaultAsync(v=>v.Id==vacancyId&&v.CompanyId==Company&&v.DeletedAt==null,ct)
            ??throw new EmployeeRuleException("Vacancy is unavailable in this company.");
        await EnsureVacancyAcceptingAsync(vacancy,ct);
        var expiry=DateTimeOffset.UtcNow.AddDays(30);
        var payload=JsonSerializer.Serialize(new PublicVacancyToken(vacancy.CompanyId,vacancy.Id,expiry.ToUnixTimeSeconds()));
        return WebEncoders.Base64UrlEncode(protection.CreateProtector(PublicVacancyPurpose).Protect(System.Text.Encoding.UTF8.GetBytes(payload)));
    }

    public async Task<PublicVacancyView> PublicVacancyAsync(string token,IDataProtectionProvider protection,CancellationToken ct)
    {
        var payload=ReadVacancyToken(token,protection);
        publicCompany=payload.CompanyId;
        try
        {
            var vacancy=await db.Set<JobVacancy>().AsNoTracking().SingleOrDefaultAsync(v=>v.Id==payload.VacancyId&&v.CompanyId==payload.CompanyId&&v.DeletedAt==null,ct)
                ??throw PublicVacancyUnavailable();
            await EnsureVacancyAcceptingAsync(vacancy,ct);
            var detail=await(from v in db.Set<JobVacancy>().AsNoTracking()
                join c in db.Companies.AsNoTracking() on v.CompanyId equals c.Id
                join p in db.Positions.AsNoTracking() on v.PositionId equals p.Id
                join d in db.Departments.AsNoTracking() on p.DepartmentId equals d.Id
                where v.Id==vacancy.Id&&c.IsActive&&c.DeletedAt==null
                select new{Company=c.CompanyName,Position=p.PositionTitle,Department=d.DepartmentName}).SingleOrDefaultAsync(ct)
                ??throw PublicVacancyUnavailable();
            var site=vacancy.BranchId.HasValue?await db.BranchSites.Where(b=>b.Id==vacancy.BranchId&&b.CompanyId==payload.CompanyId&&b.IsActive&&b.DeletedAt==null).Select(b=>b.SiteName).SingleOrDefaultAsync(ct):null;
            var employment=vacancy.EmploymentTypeId.HasValue?await db.ReferenceValues.Where(r=>r.Id==vacancy.EmploymentTypeId&&r.IsActive&&r.DeletedAt==null).Select(r=>r.ValueName).SingleOrDefaultAsync(ct):null;
            var sources=await db.ReferenceValues.AsNoTracking().Include(r=>r.ReferenceType)
                .Where(r=>r.ReferenceType.TypeCode=="APPLICATION_SOURCE"&&r.IsActive&&r.DeletedAt==null&&(r.CompanyId==null||r.CompanyId==payload.CompanyId))
                .OrderByDescending(r=>r.CompanyId).ThenBy(r=>r.SortOrder).ToListAsync(ct);
            return new(vacancy.Id,detail.Company,vacancy.VacancyCode,vacancy.Title,detail.Position,detail.Department,site,employment,
                vacancy.Description,vacancy.Requirements,vacancy.OpeningDate,vacancy.ClosingDate,vacancy.Openings,sources);
        }
        finally{publicCompany=null;}
    }

    public Task<string> StartPublicApplicationAsync(string token,RecruitmentInput input,IDataProtectionProvider protection,CancellationToken ct)
        =>lifecycle.TransactionAsync(async()=>
        {
            var payload=ReadVacancyToken(token,protection);
            publicCompany=payload.CompanyId;
            try
            {
                var vacancy=await db.Set<JobVacancy>().SingleOrDefaultAsync(v=>v.Id==payload.VacancyId&&v.CompanyId==payload.CompanyId&&v.DeletedAt==null,ct)
                    ??throw PublicVacancyUnavailable();
                await EnsureVacancyAcceptingAsync(vacancy,ct);
                if(string.IsNullOrWhiteSpace(input.FullName)||string.IsNullOrWhiteSpace(input.PersonalEmail)||string.IsNullOrWhiteSpace(input.MobileNo))
                    throw new EmployeeRuleException("Enter your full name, personal email and mobile number.");
                if(!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(input.PersonalEmail)
                    ||!System.Text.RegularExpressions.Regex.IsMatch(input.MobileNo,@"^[0-9+()\- ]{6,50}$"))
                    throw new EmployeeRuleException("Review your personal email and mobile number.");
                if(!input.DataConsent)throw new EmployeeRuleException("Confirm the recruitment privacy notice to continue.");
                await OptionalReference(input.SourceId,"APPLICATION_SOURCE",ct);
                input.VacancyId=vacancy.Id;input.Id=null;input.PrivacyNoticeVersion="RECRUITMENT_V1";ClearPreHire(input);
                await ValidateDuplicatesAsync(input,ct);
                var app=new JobApplication{VacancyId=vacancy.Id,AppliedCompanyId=payload.CompanyId,AppliedPositionId=vacancy.PositionId,
                    ApplicationNo=await PublicApplicationNumberAsync(ct),ApplicationDate=Now,
                    StatusId=await RefAsync("APPLICATION_STATUS","INVITED",ct),SourceId=input.SourceId,
                    ExpectedSalary=input.ExpectedSalary,NoticePeriodDays=input.NoticePeriodDays,CoverNote=input.CoverNote,CreatedAt=Now};
                db.Add(app);await db.SaveChangesAsync(ct);
                db.Add(new ApplicantPersonalDetail{ApplicationId=app.Id,FullName=input.FullName.Trim(),PersonalEmail=input.PersonalEmail.Trim(),
                    MobileNo=input.MobileNo.Trim(),Address=input.Address,AddressCity=input.AddressCity,AddressPostcode=input.AddressPostcode,
                    AddressState=input.AddressState,AddressCountry=input.AddressCountry,CreatedAt=Now});
                db.Add(new ApplicantDeclaration{ApplicationId=app.Id,DataConsent=input.DataConsent,PrivacyNoticeVersion=input.PrivacyNoticeVersion,CreatedAt=Now});
                AddHistory(app.Id,null,"","INVITED","Candidate started a public application.");
                await db.SaveChangesAsync(ct);
                if(messaging==null)throw new EmployeeRuleException("Candidate messaging is unavailable. Contact the recruitment team.");
                var privateToken=await messaging.InviteAsync(payload.CompanyId,app,"APPLICATION",null,ct);
                await db.SaveChangesAsync(ct);
                var invitation=await db.Set<ApplicationInvitation>().SingleAsync(i=>i.ApplicationId==app.Id&&i.Purpose=="APPLICATION"&&i.RevokedAt==null&&i.ConsumedAt==null,ct);
                input.RowVersion=Convert.ToBase64String(invitation.RowVersion);
                var draft=JsonSerializer.SerializeToUtf8Bytes(input);
                if(draft.Length>100000)throw new EmployeeRuleException("The application draft is too large.");
                invitation.DraftCiphertext=protection.CreateProtector("Recruitment.CandidateDraft.v1").Protect(draft);invitation.UpdatedAt=Now;
                audit.Record("JobApplication",AuditAction.Create,app.Id,"Candidate started a public application.",new{companyId=payload.CompanyId,vacancyId=vacancy.Id});
                return privateToken;
            }
            finally{publicCompany=null;}
        },ct);

    private PublicVacancyToken ReadVacancyToken(string token,IDataProtectionProvider protection)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(token)||token.Length>4096)throw new InvalidOperationException();
            var json=protection.CreateProtector(PublicVacancyPurpose).Unprotect(WebEncoders.Base64UrlDecode(token));
            var payload=JsonSerializer.Deserialize<PublicVacancyToken>(json)??throw new InvalidOperationException();
            if(payload.CompanyId<=0||payload.VacancyId<=0||payload.ExpiresAtUnix<DateTimeOffset.UtcNow.ToUnixTimeSeconds())throw new InvalidOperationException();
            return payload;
        }
        catch(Exception ex) when(ex is not OperationCanceledException){throw PublicVacancyUnavailable();}
    }

    private async Task EnsureVacancyAcceptingAsync(JobVacancy vacancy,CancellationToken ct)
    {
        var today=await TodayAsync(ct);
        var status=await CodeAsync(vacancy.StatusId,ct);
        if(!vacancy.IsActive||status!="OPEN"||vacancy.OpeningDate>today||vacancy.ClosingDate<today||await ReservedOpeningsAsync(vacancy.Id,ct)>=vacancy.Openings)
            throw PublicVacancyUnavailable();
    }
    private async Task<string> PublicApplicationNumberAsync(CancellationToken ct)
    {
        var today=await TodayAsync(ct);
        var output=new SqlParameter("@result",SqlDbType.VarChar,100){Direction=ParameterDirection.Output};
        await db.Database.ExecuteSqlRawAsync("EXEC dbo.sp_next_hrms_business_number @counter_type=@type,@company_id=@company,@prefix=@prefix,@counter_year=@year,@position_abbreviation=@abbr,@generated_number=@result OUTPUT",
            [new SqlParameter("@type","APPLICATION_NO"),new SqlParameter("@company",DBNull.Value),new SqlParameter("@prefix","APP"),new SqlParameter("@year",today.Year),new SqlParameter("@abbr",DBNull.Value),output],ct);
        return (string)output.Value;
    }
    private static EmployeeRuleException PublicVacancyUnavailable()=>new("This vacancy is closed or no longer accepting applications.");
}
