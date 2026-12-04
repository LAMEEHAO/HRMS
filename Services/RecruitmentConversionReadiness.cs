using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

/// <summary>One non-decrypting readiness check for list hints and the authoritative conversion guard.</summary>
public static class RecruitmentConversionReadiness
{
    // A submission timestamp alone cannot replace complete data. Complete legacy records remain
    // eligible without a new timestamp; employment/offer, capacity and identity checks still run at save.
    public static IQueryable<long> ReadyApplicationIds(HrmsDbContext db) =>
        from p in db.Set<ApplicantPersonalDetail>()
        join s in db.Set<ApplicantStatutoryInfo>() on p.ApplicationId equals s.ApplicationId
        where p.DeletedAt == null && s.DeletedAt == null
            && ((p.EncryptedNricOrPassport != null && p.NricOrPassportBlindIndex != null)
                || (p.EncryptedPassportNo != null && p.PassportNoBlindIndex != null))
            && p.DateOfBirth != null && p.MobileNo != null && p.MobileNo.Trim() != ""
            && s.BankId != null && s.EncryptedBankAccountNo != null && s.BankAccountNoLast4 != null && s.BankAccountNoLast4.Trim() != ""
            && db.Set<ApplicantDeclaration>().Any(d => d.ApplicationId == p.ApplicationId && d.DeletedAt == null && d.DataConsent)
            && db.Set<ApplicantEmergencyContact>().Any(e => e.ApplicationId == p.ApplicationId && e.DeletedAt == null)
        select p.ApplicationId;

    public static IQueryable<long> ReadyOfferIds(HrmsDbContext db) =>
        from offer in db.Set<JobOffer>()
        join app in db.Set<JobApplication>() on offer.ApplicationId equals app.Id
        where offer.DeletedAt==null && offer.ArchivedAt==null && app.DeletedAt==null && app.ArchivedAt==null
            && app.ConvertedEmployeeId==null && offer.AcceptedAt!=null && offer.ProposedStartDate!=null
            && db.ReferenceValues.Any(s=>s.Id==offer.StatusId&&s.ValueCode=="ACCEPTED")
            && db.ReferenceValues.Any(s=>s.Id==app.StatusId&&s.ValueCode=="OFFER")
            && ReadyApplicationIds(db).Contains(app.Id)
        select offer.Id;

    public static async Task RequireAsync(HrmsDbContext db,long applicationId,CancellationToken ct)
    {
        if (!await ReadyApplicationIds(db).ContainsAsync(applicationId,ct))
            throw new EmployeeRuleException(Loc.T("Before conversion, complete identity number, date of birth, mobile number, privacy consent, valid bank details and at least one emergency contact in the employee fill-up form."));
    }

    public static async Task<bool> CanConvertAsync(INavigationPermissionService navigation,ClaimsPrincipal user,CancellationToken ct)
    {
        var offers=await navigation.GetRecruitmentAccessAsync(user,RecruitmentModuleSlugs.Offers,ct);
        var employees=await navigation.GetModuleAccessAsync(user,"employee-list",ct);
        return RecruitmentStageAccess.HasCompanyScope(offers) && (offers!.CanDo("offers.convert_to_employee") || (offers.CanCreate && offers.CanEdit)) && offers.CanViewSensitive
            && employees?.CanCreate==true && employees.CanViewSensitive;
    }
}
