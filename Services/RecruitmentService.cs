using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed partial class RecruitmentService(HrmsDbContext db, EmployeeLifecycleService lifecycle, IHrmsAuditWriter audit,
    PersonalDataProtector protector, EmployeeCreationService employeeCreation,
    RecruitmentSecurity? security = null, RecruitmentMessaging? messaging = null, RecruitmentSettings? settings = null,
    ICompanyTimeService? companyTime = null,
    IRecruitmentFormConfigService? formConfigService = null,
    IRecruitmentFileStorage? fileStorage = null)
{
    private long? publicCompany;
    private long Company => publicCompany ?? lifecycle.CompanyId;
    private long? Actor => publicCompany.HasValue ? null : lifecycle.Actor;
    internal byte[] ProtectArchiveReason(string reason) => protector.Encrypt(reason)!;
    private Task<DateOnly> TodayAsync(CancellationToken ct) => companyTime?.GetTodayForCompanyAsync(Company, ct) ?? lifecycle.TodayAsync(ct);
    private async Task<long> RefAsync(string type, string code, CancellationToken ct)
    {
        var id = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == type && r.ValueCode == code && r.IsActive && r.DeletedAt == null
            && (r.CompanyId == null || r.CompanyId == Company)).OrderByDescending(r => r.CompanyId).Select(r => r.Id).FirstOrDefaultAsync(ct);
        if (id > 0) return id;
        if (type == "OFFER_STATUS" && code is "DRAFT" or "PENDING_APPROVAL" or "RETURNED_FOR_REVISION" or "REJECTED" or "APPROVED" or "SENT" or "ACCEPTED" or "DECLINED" or "EXPIRED")
            return await lifecycle.ReferenceAsync(type, code, ct);
        throw new EmployeeRuleException(Loc.T("The {0} / {1} reference is unavailable.", type, code));
    }
    private async Task ValidateRefAsync(long? id, string type, CancellationToken ct)
    {
        if (!id.HasValue) throw new EmployeeRuleException(Loc.T("Select a valid {0}.", type.Replace('_', ' ').ToLowerInvariant()));
        var hasAnyTypeValues = await db.ReferenceValues.AnyAsync(r => r.ReferenceType.TypeCode == type && r.IsActive && r.DeletedAt == null, ct);
        if (!hasAnyTypeValues) return;
        if (!await db.ReferenceValues.AnyAsync(r => r.Id == id && r.ReferenceType.TypeCode == type && r.IsActive && r.DeletedAt == null
            && (r.CompanyId == null || r.CompanyId == Company), ct)) throw new EmployeeRuleException(Loc.T("Select a valid {0}.", type.Replace('_', ' ').ToLowerInvariant()));
    }
    private async Task<long> ResolveBankIdAsync(string? bankName, long? bankId, long? companyId, CancellationToken ct)
    {
        var targetCompany = companyId ?? Company;
        var bankType = await db.ReferenceTypes.FirstOrDefaultAsync(t => t.TypeCode == "BANK", ct);
        if (bankType == null)
        {
            bankType = new ReferenceType { TypeCode = "BANK", Name = "Bank", IsActive = true };
            db.Add(bankType);
            await db.SaveChangesAsync(ct);
        }

        if (bankId.HasValue && bankId.Value > 0)
        {
            var valid = await db.ReferenceValues.AnyAsync(r =>
                r.Id == bankId.Value && r.ReferenceTypeId == bankType.Id && r.IsActive && r.DeletedAt == null
                && (r.CompanyId == null || r.CompanyId == targetCompany), ct);
            if (valid) return bankId.Value;

            var hasAnyBankValues = await db.ReferenceValues.AnyAsync(r => r.ReferenceTypeId == bankType.Id && r.IsActive && r.DeletedAt == null, ct);
            if (!hasAnyBankValues) return bankId.Value;
        }

        if (string.IsNullOrWhiteSpace(bankName)) return 0;
        var trimmed = bankName.Trim();

        var existing = await db.ReferenceValues.FirstOrDefaultAsync(r =>
            r.ReferenceTypeId == bankType.Id && r.DeletedAt == null && r.IsActive
            && (r.CompanyId == null || r.CompanyId == targetCompany)
            && (r.ValueName.ToLower() == trimmed.ToLower() || r.ValueCode.ToLower() == trimmed.ToLower()), ct);
        if (existing != null) return existing.Id;

        var systemWide = await db.ReferenceValues.FirstOrDefaultAsync(r =>
            r.ReferenceTypeId == bankType.Id && r.DeletedAt == null && r.IsActive && r.CompanyId == null
            && (r.ValueName.ToLower() == trimmed.ToLower() || r.ValueCode.ToLower() == trimmed.ToLower()), ct);
        if (systemWide != null) return systemWide.Id;

        var normalizedTrimmed = System.Text.RegularExpressions.Regex.Replace(trimmed.ToLowerInvariant(), "[^a-z0-9]", "");
        var candidates = await db.ReferenceValues.Where(r =>
            r.ReferenceTypeId == bankType.Id && r.DeletedAt == null && r.IsActive
            && (r.CompanyId == null || r.CompanyId == targetCompany)).ToListAsync(ct);
        var fuzzyMatch = candidates.FirstOrDefault(r =>
            System.Text.RegularExpressions.Regex.Replace(r.ValueName.ToLowerInvariant(), "[^a-z0-9]", "") == normalizedTrimmed
            || System.Text.RegularExpressions.Regex.Replace(r.ValueCode.ToLowerInvariant(), "[^a-z0-9]", "") == normalizedTrimmed);
        if (fuzzyMatch != null) return fuzzyMatch.Id;

        // Resolve to existing "OTHER" / "OTHERS" or return 0 instead of assigning an arbitrary bank
        var otherBank = candidates.FirstOrDefault(r =>
            string.Equals(r.ValueCode, "OTHER", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.ValueCode, "OTHERS", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.ValueName, "Other", StringComparison.OrdinalIgnoreCase)
            || string.Equals(r.ValueName, "Others", StringComparison.OrdinalIgnoreCase));
        if (otherBank != null) return otherBank.Id;

        return 0;
    }
private DateTimeOffset Now => DateTimeOffset.UtcNow;
    private void Stamp<T>(T entity, bool create) where T : class
    {
        var entry = db.Entry(entity);
        if (create) { entry.Property("CreatedAt").CurrentValue = Now; entry.Property("CreatedBy").CurrentValue = Actor; }
        if (entry.Metadata.FindProperty("UpdatedAt") != null) { entry.Property("UpdatedAt").CurrentValue = Now; entry.Property("UpdatedBy").CurrentValue = Actor; }
    }
    public void Version<T>(T entity, string? encoded, bool allowArchived = false) where T : class
    {
        if (!allowArchived && entity is IRecruitmentArchivable { ArchivedAt: not null })
            throw new EmployeeRuleException(Loc.T("This record is archived. Restore it before making changes."));
        byte[] version;
        try { version = Convert.FromBase64String(encoded ?? ""); }
        catch (FormatException) { throw new EmployeeRuleException(Loc.T("Refresh this record before saving.")); }
        var current = db.Entry(entity).Property<byte[]>("RowVersion");
        if (version.Length != 8 || !version.SequenceEqual(current.CurrentValue!)) throw new EmployeeRuleException(Loc.T("This record changed. Refresh and try again."));
        current.OriginalValue = version;
    }
    private async Task<JobApplication> ApplicationAsync(long id, CancellationToken ct) =>
        await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == id && a.AppliedCompanyId == Company && a.DeletedAt == null && a.ArchivedAt == null
            && db.Set<JobVacancy>().Any(v => v.Id == a.VacancyId && v.CompanyId == Company && v.DeletedAt == null && v.ArchivedAt == null), ct)
        ?? throw new EmployeeRuleException(Loc.T("Application is unavailable in this company."));
    private async Task<Position> PositionAsync(long id, CancellationToken ct) =>
        await db.Positions.SingleOrDefaultAsync(p => p.Id == id && p.CompanyId == Company && p.IsActive && p.DeletedAt == null, ct)
        ?? throw new EmployeeRuleException(Loc.T("Select an active position in this company."));
    private async Task OptionalReference(long? id, string type, CancellationToken ct) { if (id.HasValue) await ValidateRefAsync(id,type,ct); }

    public Task<long> SaveAsync(string section, RecruitmentInput input, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        if (security != null)
        {
            await security.RequireAsync(input.Id.HasValue ? "edit" : "create", ct, RecruitmentStageAccess.ForSection(section));
            if (section is "candidates-applicants" or "job-offers") await security.RequireAsync("sensitive", ct, RecruitmentStageAccess.ForSection(section));
        }
        long id = section switch {
            "job-vacancies" => await VacancyAsync(input, ct),
            "candidates-applicants" => await ApplicantAsync(input, ct),
            "interviews" => await InterviewAsync(input, ct),
            "job-offers" => await OfferAsync(input, ct),
            _ => throw new EmployeeRuleException(Loc.T("This section is read only."))
        };
        audit.Record("Recruitment", input.Id.HasValue ? AuditAction.Update : AuditAction.Create, id,
            $"Saved {section.Replace('-', ' ')}.", new { section, companyId = Company, recordId = id, status = input.Status });
        return id;
    }, ct);

    private async Task<long> VacancyAsync(RecruitmentInput i, CancellationToken ct, bool fromRequisition = false)
    {
        if (!i.Id.HasValue && !fromRequisition) throw new EmployeeRuleException(Loc.T("Create vacancy details within a requisition, not from Job Vacancies."));
        if(i.RequisitionId.HasValue)
        {
            var source=await db.Set<JobRequisition>().AsNoTracking().SingleOrDefaultAsync(r=>r.Id==i.RequisitionId&&r.CompanyId==Company&&r.DeletedAt==null,ct)
                ??throw new EmployeeRuleException(Loc.T("Hiring request is unavailable in this company."));
            i.PositionId=source.PositionId??0;i.TargetStartDate=source.TargetStartDate;
        }
        var p = await PositionAsync(i.PositionId, ct);
        if (string.IsNullOrWhiteSpace(i.Title) || i.Openings < 1 || i.Openings > 100000 || i.OpeningDate.Year < 1900 || i.ClosingDate < i.OpeningDate)
            throw new EmployeeRuleException(Loc.T("Enter a title, positive openings and valid vacancy dates."));
        if (i.HiringManagerId.HasValue && !await db.Employees.AnyAsync(e => e.Id == i.HiringManagerId && e.CompanyId == Company && e.IsActive && e.DeletedAt == null, ct))
            throw new EmployeeRuleException(Loc.T("Choose an active hiring manager in this company."));
        if (i.Status is not ("DRAFT" or "OPEN" or "CLOSED" or "CANCELLED")) throw new EmployeeRuleException(Loc.T("Select a valid vacancy status."));
        var v = i.Id.HasValue ? await db.Set<JobVacancy>().SingleOrDefaultAsync(v => v.Id == i.Id && v.CompanyId == Company && v.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Vacancy is unavailable.")) : new JobVacancy { CompanyId = Company, VacancyCode = await lifecycle.NumberAsync("VACANCY_CODE","VAC",ct,p.PositionCode) };
        var oldStatus=i.Id.HasValue?await CodeAsync(v.StatusId,ct):"";
        if(!RecruitmentRules.CanMoveVacancy(oldStatus,i.Status))
            throw new EmployeeRuleException(Loc.T("A vacancy in {0} cannot move to {1}.", oldStatus.Replace('_',' '), i.Status.Replace('_',' ')));
        if (i.Id.HasValue) Version(v,i.RowVersion); else db.Add(v);
        if (i.Id.HasValue)
        {
            var protectedSpecification = v.RequisitionId.HasValue && await CombinedRequisitionReadyAsync(ct)
                && await db.Set<RequisitionVacancyDraft>().AnyAsync(d => d.RequisitionId == v.RequisitionId && d.CompanyId == Company, ct);
            if (protectedSpecification && (v.Title != i.Title?.Trim() || v.Description != i.Description || v.Requirements != i.Requirements || v.Openings != i.Openings
                || v.BranchId != i.VacancyBranchId || v.EmploymentTypeId != i.VacancyEmploymentTypeId || v.HiringManagerId != i.HiringManagerId))
                throw new EmployeeRuleException(Loc.T("These vacancy details were approved with the requisition and are locked. Submit a new requisition for material changes."));
            if (security != null && (!await security.CanEditVacancySalaryAsync(ct) || protectedSpecification))
            {
                if ((i.SalaryMinimum.HasValue && i.SalaryMinimum != v.SalaryMinimum) || (i.SalaryMaximum.HasValue && i.SalaryMaximum != v.SalaryMaximum))
                    throw new EmployeeRuleException(Loc.T("The salary range is restricted to authorised HR and locked after combined approval."));
                i.SalaryMinimum = v.SalaryMinimum; i.SalaryMaximum = v.SalaryMaximum;
            }
        }
        if (i.Id.HasValue && v.PositionId != p.Id && await db.Set<JobApplication>().AnyAsync(a => a.VacancyId == v.Id && a.DeletedAt == null, ct))
            throw new EmployeeRuleException(Loc.T("This vacancy has applications. Create a new vacancy to hire for another position."));
        await ValidateVacancyAsync(v, p, i, oldStatus, ct);
        v.PositionId=p.Id; v.Title=i.Title.Trim(); v.Description=i.Description; v.Openings=i.Openings; v.OpeningDate=i.OpeningDate; v.ClosingDate=i.ClosingDate;
        v.TargetStartDate=i.TargetStartDate;v.HiringManagerId=i.HiringManagerId;
        v.PublicSummary=string.IsNullOrWhiteSpace(i.PublicSummary)?null:i.PublicSummary.Trim();
        v.PublicBenefits=string.IsNullOrWhiteSpace(i.PublicBenefits)?null:i.PublicBenefits.Trim();
        v.ShowSalaryOnCareerPage=i.ShowSalaryOnCareerPage;
        if(string.IsNullOrWhiteSpace(v.PublicSlug))
        {
            v.PublicSlug=await CareerSlugHelper.GenerateJobSlugAsync(db,Company,v.Title,v.VacancyCode,v.Id,ct);
        }
        if (!i.Id.HasValue || !v.RecruiterUserId.HasValue) v.RecruiterUserId=lifecycle.Actor;
        v.StatusId=await lifecycle.ReferenceAsync("VACANCY_STATUS",i.Status,ct); v.IsActive=i.Status == "OPEN";
        Stamp(v,!i.Id.HasValue); await db.SaveChangesAsync(ct);
        await UpdateRequisitionAllocationAsync(v.RequisitionId,ct);await db.SaveChangesAsync(ct);
        if(oldStatus!=i.Status)audit.Record("Job vacancy",AuditAction.Update,v.Id,"Vacancy status changed.",new{companyId=Company,oldStatus,newStatus=i.Status});
        return v.Id;
    }

    private async Task<long> ApplicantAsync(RecruitmentInput i, CancellationToken ct)
    {
        var preHire = i.Id.HasValue && await db.Set<JobOffer>().AnyAsync(o=>o.ApplicationId==i.Id&&o.AcceptedAt!=null&&o.DeletedAt==null,ct);
        if(!preHire)
        {
            ClearPreHire(i);i.GenderId=i.RaceId=i.ReligionId=i.NationalityId=i.MaritalStatusId=null;
        }
        var today = await TodayAsync(ct);
        RecruitmentPublicValidation.NormalizeInput(i, today);
        if (!i.DateOfBirth.HasValue && MalaysianNricParser.TryParseDateOfBirth(i.IdentityNumber, today, out var parsedDob))
            i.DateOfBirth = parsedDob;
        if (string.IsNullOrWhiteSpace(i.FullName) || string.IsNullOrWhiteSpace(i.PersonalEmail) || !i.DataConsent || string.IsNullOrWhiteSpace(i.PrivacyNoticeVersion))
            throw new EmployeeRuleException(Loc.T("Full name, email, PDPA consent and the privacy notice version are required."));
        if (!EmployeeFieldValidation.IsValidPersonName(i.FullName))
            throw new EmployeeRuleException(Loc.T("Enter a valid full name using letters and Malaysian name punctuation only."));
        if (!string.IsNullOrWhiteSpace(i.PreferredName) && !EmployeeFieldValidation.IsValidPersonName(i.PreferredName))
            throw new EmployeeRuleException(Loc.T("Enter a valid preferred name using letters and Malaysian name punctuation only."));
        if (!EmployeeFieldValidation.IsValidEmail(i.PersonalEmail))
            throw new EmployeeRuleException(Loc.T("Enter a valid personal email."));
        if (!string.IsNullOrWhiteSpace(i.MobileNo) && !EmployeeFieldValidation.IsValidPhone(i.MobileNo))
            throw new EmployeeRuleException(Loc.T("Enter a valid mobile number."));
        if (!string.IsNullOrWhiteSpace(i.AddressPostcode) && !EmployeeFieldValidation.IsValidPostcode(i.AddressPostcode, i.AddressCountry))
            throw new EmployeeRuleException(Loc.T("Enter a valid postcode."));
        if (!string.IsNullOrWhiteSpace(i.IdentityNumber) && !EmployeeFieldValidation.IsValidMalaysianNric(i.IdentityNumber, today))
            throw new EmployeeRuleException(Loc.T("Enter a valid 12-digit Malaysian NRIC / IC number (e.g. 900101-14-1234)."));
        if (!string.IsNullOrWhiteSpace(i.PassportNumber) && !EmployeeFieldValidation.IsValidPassport(i.PassportNumber))
            throw new EmployeeRuleException(Loc.T("Enter a valid passport number (6 to 20 letters or digits)."));
        if (!string.IsNullOrWhiteSpace(i.EpfNo) && !EmployeeFieldValidation.IsValidEpf(i.EpfNo))
            throw new EmployeeRuleException(Loc.T("Enter a valid EPF number (7 to 9 digits)."));
        if (!string.IsNullOrWhiteSpace(i.SocsoNo) && !EmployeeFieldValidation.IsValidSocso(i.SocsoNo, today))
            throw new EmployeeRuleException(Loc.T("Enter a valid SOCSO number (12-digit NRIC or 8–15 alphanumeric foreign worker number)."));
        if (!string.IsNullOrWhiteSpace(i.IncomeTaxNo) && !EmployeeFieldValidation.IsValidIncomeTaxTin(i.IncomeTaxNo))
            throw new EmployeeRuleException(Loc.T("Enter a valid LHDN income tax number (e.g. IG12345678900)."));
        if (i.DateOfBirth >= today || i.ExpectedSalary < 0 || i.NoticePeriodDays < 0)
            throw new EmployeeRuleException(Loc.T("Review date of birth, salary and notice period."));
        if (string.Join(", ", new[]{i.Address,i.AddressCity,i.AddressPostcode,i.AddressState,i.AddressCountry}.Where(x=>!string.IsNullOrWhiteSpace(x))).Length > 500)
            throw new EmployeeRuleException(Loc.T("The complete address must be 500 characters or fewer."));
        if (i.Status is not ("INVITED" or "NEW" or "SCREENING" or "SHORTLISTED" or "ON_HOLD" or "INTERVIEW" or "OFFER" or "REJECTED" or "WITHDRAWN")) throw new EmployeeRuleException(Loc.T("Select a valid application status."));
        var vacancy = await db.Set<JobVacancy>().SingleOrDefaultAsync(v => v.Id == i.VacancyId && v.CompanyId == Company && v.DeletedAt == null,ct)
            ?? throw new EmployeeRuleException(Loc.T("Select a vacancy in this company."));
        if (vacancy.ArchivedAt != null) throw new EmployeeRuleException(Loc.T("Restore the vacancy before changing its applications."));
        if (!i.Id.HasValue && (!vacancy.IsActive || vacancy.ClosingDate < today)) throw new EmployeeRuleException(Loc.T("This vacancy is closed."));
        var candidateIdentity = await CandidateIdentityAsync(i.PersonalEmail, ct);
        await ValidateDuplicatesAsync(i, ct);
        var a = i.Id.HasValue ? await ApplicationAsync(i.Id.Value,ct) : new JobApplication { AppliedCompanyId=Company,ApplicationNo=await lifecycle.NumberAsync("APPLICATION_NO","APP",ct),ApplicationDate=Now,FormConfigVersion=formConfigService != null ? formConfigService.GetFormConfigAsync(Company, "apply", ct).GetAwaiter().GetResult().Version : 1 };
        if (a.ConvertedEmployeeId.HasValue) throw new EmployeeRuleException(Loc.T("This application has been converted. Maintain its employee profile instead."));
        if (publicCompany.HasValue && i.Id.HasValue)
        {
            var ownedEmail = await db.Set<ApplicantPersonalDetail>().Where(p => p.ApplicationId == a.Id && p.DeletedAt == null).Select(p => p.PersonalEmail).SingleAsync(ct);
            if (RecruitmentRules.Email(i.PersonalEmail) != RecruitmentRules.Email(ownedEmail)) throw new EmployeeRuleException(Loc.T("The application email cannot be changed through this link. Contact HR."));
        }
        a.CandidateIdentityId = candidateIdentity.Id;
        if(i.Id.HasValue&&RecruitmentRules.IsClosed(await CodeAsync(a.StatusId,ct))&&!i.Reopen)throw new EmployeeRuleException(Loc.T("This application is closed. Reopen it to Screening with approval and a reason before editing."));
        if (i.Id.HasValue) { Version(a,i.RowVersion); if (a.VacancyId!=vacancy.Id) throw new EmployeeRuleException(Loc.T("An existing application's vacancy cannot be changed.")); } else db.Add(a);
        await OptionalReference(i.SourceId,"APPLICATION_SOURCE",ct);
        a.VacancyId=vacancy.Id;a.AppliedPositionId=vacancy.PositionId;
        if (!i.Id.HasValue) a.StatusId = await RefAsync("APPLICATION_STATUS","NEW",ct);
        else
        {
            var current=await CodeAsync(a.StatusId,ct);
            if(i.Status!=current && i.Status is "INTERVIEW" or "OFFER")throw new EmployeeRuleException(Loc.T("Use interview scheduling or Hiring decisions to move to this stage."));
            if(current=="INVITED"&&!publicCompany.HasValue)throw new EmployeeRuleException(Loc.T("The candidate must submit the invitation before HR can edit it."));
            await MoveApplicationAsync(a, i.Status, i.Reason, ct, i.Reopen);
        }
        if(!publicCompany.HasValue)a.SourceId=i.SourceId;
        a.ExpectedSalary=i.ExpectedSalary;a.NoticePeriodDays=i.NoticePeriodDays;a.AvailabilityDate=i.AvailabilityDate;a.CoverNote=i.CoverNote;Stamp(a,!i.Id.HasValue);await db.SaveChangesAsync(ct);
        if (!i.Id.HasValue) AddHistory(a.Id, null, "", "NEW", null);
        var p=await db.Set<ApplicantPersonalDetail>().SingleOrDefaultAsync(p=>p.ApplicationId==a.Id,ct);
        if(p==null){p=new(){ApplicationId=a.Id};db.Add(p);Stamp(p,true);} else Stamp(p,false);
        foreach(var pair in new[]{(i.GenderId,"GENDER"),(i.RaceId,"RACE"),(i.ReligionId,"RELIGION"),(i.NationalityId,"NATIONALITY"),(i.MaritalStatusId,"MARITAL_STATUS"),(i.TaxResidencyId,"TAX_RESIDENCY")}) await OptionalReference(pair.Item1,pair.Item2,ct);
        p.FullName=i.FullName;p.DateOfBirth=i.DateOfBirth;p.PlaceOfBirth=i.PlaceOfBirth;p.GenderId=i.GenderId;p.RaceId=i.RaceId;p.ReligionId=i.ReligionId;p.NationalityId=i.NationalityId;p.MaritalStatusId=i.MaritalStatusId;
        p.PassportExpiryDate=i.PassportExpiryDate;p.WorkPassType=i.WorkPassType;p.WorkPassExpiryDate=i.WorkPassExpiryDate;
        p.Address=i.Address;p.AddressCity=i.AddressCity;p.AddressPostcode=i.AddressPostcode;p.AddressState=i.AddressState;p.AddressCountry=i.AddressCountry;p.PersonalEmail=i.PersonalEmail;p.MobileNo=i.MobileNo;
        if(!string.IsNullOrWhiteSpace(i.IdentityNumber)){p.EncryptedNricOrPassport=protector.Encrypt(i.IdentityNumber);p.NricOrPassportBlindIndex=protector.BlindIndex(i.IdentityNumber);}
        if(!string.IsNullOrWhiteSpace(i.PassportNumber)){p.EncryptedPassportNo=protector.Encrypt(i.PassportNumber);p.PassportNoBlindIndex=protector.BlindIndex(i.PassportNumber);}
        var statutory=await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s=>s.ApplicationId==a.Id,ct);
        if(statutory==null){statutory=new(){ApplicationId=a.Id};db.Add(statutory);Stamp(statutory,true);}else Stamp(statutory,false);
        if(!string.IsNullOrWhiteSpace(i.EpfNo))statutory.EncryptedEpfNo=protector.Encrypt(i.EpfNo);
        if(!string.IsNullOrWhiteSpace(i.SocsoNo))statutory.EncryptedSocsoNo=protector.Encrypt(i.SocsoNo);
        if(!string.IsNullOrWhiteSpace(i.IncomeTaxNo))statutory.EncryptedIncomeTaxNo=protector.Encrypt(i.IncomeTaxNo);
        statutory.TaxResidencyId=i.TaxResidencyId;
        var consent=await db.Set<ApplicantDeclaration>().SingleOrDefaultAsync(d=>d.ApplicationId==a.Id,ct);
        if(consent==null){consent=new(){ApplicationId=a.Id};db.Add(consent);Stamp(consent,true);}else Stamp(consent,false);
        consent.DataConsent=i.DataConsent;consent.PrivacyNoticeVersion=i.PrivacyNoticeVersion;
        if (consent.SubmittedAt is null && i.DataConsent) consent.SubmittedAt=Now;
        await SaveBackgroundAsync(a.Id,i,ct);
        return a.Id;
    }

    private async Task SaveBackgroundAsync(long id, RecruitmentInput i, CancellationToken ct)
    {
        if(i.Education.Count>30||i.Employment.Count>30||i.References.Count>30)throw new EmployeeRuleException(Loc.T("Use at most 30 entries in each background section."));
        foreach(var row in i.Education.Where(x=>!string.IsNullOrWhiteSpace(x.Institution)))
        {
            await ValidateRefAsync(row.EducationLevelId,"EDUCATION_LEVEL",ct);
            if(row.StartYear is <1900 || row.EndYear<row.StartYear || row.EndYear>(await TodayAsync(ct)).Year+10)throw new EmployeeRuleException(Loc.T("Review education years."));
            var e=row.Id.HasValue?await db.Set<ApplicantEducation>().SingleOrDefaultAsync(x=>x.Id==row.Id&&x.ApplicationId==id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException(Loc.T("Education entry is unavailable.")):new ApplicantEducation{ApplicationId=id};
            if(!row.Id.HasValue)db.Add(e);Stamp(e,!row.Id.HasValue);e.EducationLevelId=row.EducationLevelId;e.Institution=EmployeeFieldValidation.NormalizeUpper(row.Institution)!;e.FieldOfStudy=EmployeeFieldValidation.NormalizeUpper(row.FieldOfStudy);e.GradeOrCgpa=EmployeeFieldValidation.NormalizeUpper(row.GradeOrCgpa);e.StartYear=row.StartYear;e.EndYear=row.EndYear;e.HonorsAwards=EmployeeFieldValidation.NormalizeUpper(row.HonorsAwards);
        }
        var retainedEducation = i.Education.Where(row => row.Id.HasValue && !string.IsNullOrWhiteSpace(row.Institution)).Select(row => row.Id!.Value).ToArray();
        foreach (var removed in await db.Set<ApplicantEducation>().Where(row => row.ApplicationId == id && row.DeletedAt == null && !retainedEducation.Contains(row.Id)).ToListAsync(ct))
        { removed.DeletedAt = Now; Stamp(removed, false); }
        foreach(var row in i.Employment.Where(x=>!string.IsNullOrWhiteSpace(x.CompanyName)))
        {
            if(string.IsNullOrWhiteSpace(row.Position)||row.EndDate<row.StartDate||row.LastSalary<0)throw new EmployeeRuleException(Loc.T("Review employment position, dates and salary."));
            var e=row.Id.HasValue?await db.Set<ApplicantEmploymentHistory>().SingleOrDefaultAsync(x=>x.Id==row.Id&&x.ApplicationId==id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException(Loc.T("Employment entry is unavailable.")):new ApplicantEmploymentHistory{ApplicationId=id};
            if(!row.Id.HasValue)db.Add(e);Stamp(e,!row.Id.HasValue);e.CompanyName=EmployeeFieldValidation.NormalizeUpper(row.CompanyName)!;e.Position=EmployeeFieldValidation.NormalizeUpper(row.Position)!;e.StartDate=row.StartDate;e.EndDate=row.EndDate;e.CommencingSalary=row.CommencingSalary;e.LastSalary=row.LastSalary;e.ReasonForLeaving=row.ReasonForLeaving;
        }
        var retainedEmployment = i.Employment.Where(row => row.Id.HasValue && !string.IsNullOrWhiteSpace(row.CompanyName)).Select(row => row.Id!.Value).ToArray();
        foreach (var removed in await db.Set<ApplicantEmploymentHistory>().Where(row => row.ApplicationId == id && row.DeletedAt == null && !retainedEmployment.Contains(row.Id)).ToListAsync(ct))
        { removed.DeletedAt = Now; Stamp(removed, false); }
        foreach(var row in i.References.Where(x=>!string.IsNullOrWhiteSpace(x.RefereeName)))
        {
            if(!row.ConsentObtained)throw new EmployeeRuleException(Loc.T("Confirm the referee's consent before storing their contact details."));
            var refName = EmployeeFieldValidation.NormalizeUpper(row.RefereeName);
            var refPhone = EmployeeFieldValidation.NormalizePhone(row.ContactNo);
            var refEmail = EmployeeFieldValidation.NormalizeEmail(row.Email);
            if (!EmployeeFieldValidation.IsValidPersonName(refName)) throw new EmployeeRuleException(Loc.T("Enter a valid referee name."));
            if (refPhone != null && !EmployeeFieldValidation.IsValidPhone(refPhone)) throw new EmployeeRuleException(Loc.T("Enter a valid phone number."));
            if (refEmail != null && !EmployeeFieldValidation.IsValidEmail(refEmail)) throw new EmployeeRuleException(Loc.T("Enter a valid email address."));
            var e=row.Id.HasValue?await db.Set<ApplicantReference>().SingleOrDefaultAsync(x=>x.Id==row.Id&&x.ApplicationId==id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException(Loc.T("Reference is unavailable.")):new ApplicantReference{ApplicationId=id};
            if(!row.Id.HasValue)db.Add(e);Stamp(e,!row.Id.HasValue);e.RefereeName=refName!;e.Relationship=EmployeeFieldValidation.NormalizeUpper(row.Relationship);e.ContactNo=refPhone;e.Email=refEmail;e.CompanyName=EmployeeFieldValidation.NormalizeUpper(row.CompanyName);e.Occupation=EmployeeFieldValidation.NormalizeUpper(row.Occupation);e.YearsKnown=row.YearsKnown;e.ConsentObtained=row.ConsentObtained;
        }
        var retainedReferences = i.References.Where(row => row.Id.HasValue && !string.IsNullOrWhiteSpace(row.RefereeName)).Select(row => row.Id!.Value).ToArray();
        foreach (var removed in await db.Set<ApplicantReference>().Where(row => row.ApplicationId == id && row.DeletedAt == null && !retainedReferences.Contains(row.Id)).ToListAsync(ct))
        { removed.DeletedAt = Now; Stamp(removed, false); }
    }

    private async Task<long> InterviewAsync(RecruitmentInput i, CancellationToken ct)
    {
        var access = await security!.InterviewAccessAsync(ct);
        if (access.DataScope is not ("COMPANY" or "ORGANIZATION")) throw new EmployeeRuleException(Loc.T("Company recruitment access is required to schedule interviews."));
        var a=await ApplicationAsync(i.ApplicationId,ct);
        if(a.ConvertedEmployeeId.HasValue)throw new EmployeeRuleException(Loc.T("The application has already been converted."));
        var e=i.Id.HasValue?await db.Set<ApplicationInterview>().SingleOrDefaultAsync(x=>x.Id==i.Id&&x.ApplicationId==a.Id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException(Loc.T("Interview is unavailable.")):new ApplicationInterview{ApplicationId=a.Id};
        if(i.Id.HasValue)
        {
            Version(e,i.RowVersion);
            if(e.FeedbackLockedAt!=null||e.OnHoldAt!=null)throw new EmployeeRuleException(Loc.T("This round is locked or on hold. Use the decision workflow to continue."));
            if(e.RoundNo!=i.RoundNo)throw new EmployeeRuleException(Loc.T("An existing interview cannot change its round number."));
        }
        var expectedRound = 1;
        var roundSkipped = false;
        if(!i.Id.HasValue)
        {
            if(await db.Set<ApplicationInterview>().AnyAsync(x=>x.ApplicationId==a.Id&&x.DeletedAt==null&&(x.OnHoldAt!=null||(x.CancelledAt==null&&x.FeedbackLockedAt==null
                &&!db.ReferenceValues.Any(r=>r.Id==x.StatusId&&(r.ValueCode=="CANCELLED"||r.ValueCode=="NO_SHOW")))),ct))
                throw new EmployeeRuleException(Loc.T("Finish the current interview and request the next round before scheduling another."));
            var latestNonCancelled = await db.Set<ApplicationInterview>().AsNoTracking()
                .Where(x => x.ApplicationId == a.Id && x.DeletedAt == null && x.CancelledAt == null && !db.ReferenceValues.Any(r => r.Id == x.StatusId && r.ValueCode == "CANCELLED"))
                .OrderByDescending(x => x.RoundNo).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
            if(latestNonCancelled != null)
            {
                var latestStatus = await CodeAsync(latestNonCancelled.StatusId, ct);
                var hasNextRoundDecision = await db.Set<ApplicationDecision>().AnyAsync(d => d.InterviewId == latestNonCancelled.Id && d.DeletedAt == null
                    && db.ReferenceValues.Any(r => r.Id == d.DecisionId && r.ValueCode == "NEXT_ROUND"), ct);
                if(latestStatus == "COMPLETED" && !hasNextRoundDecision)
                    throw new EmployeeRuleException(Loc.T("Record a Next round decision on the completed interview before scheduling another round."));
            }
            expectedRound = await GetNextValidRoundAsync(a.Id, ct);
            if(i.RoundNo <= 0) i.RoundNo = expectedRound;
            if(i.RoundNo < expectedRound)
                throw new EmployeeRuleException(Loc.T("Use round {0}. Completed or active round numbers cannot be reused.", expectedRound));
            if(i.RoundNo > expectedRound)
            {
                if(!i.AllowRoundSkip)
                    throw new EmployeeRuleException(Loc.T("The next sequential round for this candidate is Round {0}. To skip a round, an authorized coordinator must enable the round-skip exception and enter a reason.", expectedRound));
                await security.RequireInterviewCoordinatorAsync(ct);
                InterviewReason(i.Reason);
                roundSkipped = true;
            }
            if(i.Status is not ("SCHEDULED" or "RESCHEDULED" or "PENDING_SLOT_SELECTION"))throw new EmployeeRuleException(Loc.T("Create an interview with Scheduled or Pending Slot Selection status."));
            db.Add(e);
        }
        await ValidateInterviewAsync(a, i, ct);
        if(i.RoundNo is <1 or >100||(i.Status!="PENDING_SLOT_SELECTION"&&i.ScheduledEnd<=i.ScheduledStart))throw new EmployeeRuleException(Loc.T("Enter a round from 1–100 and an end time after the start."));
        if(i.Status is not ("SCHEDULED" or "COMPLETED" or "CANCELLED" or "RESCHEDULED" or "NO_SHOW" or "PENDING_SLOT_SELECTION"))throw new EmployeeRuleException(Loc.T("Select a valid interview status."));
        var oldStatus=i.Id.HasValue?await CodeAsync(e.StatusId,ct):"";
        if(oldStatus is "CANCELLED" or "NO_SHOW" or "COMPLETED")throw new EmployeeRuleException(Loc.T("This historical interview is read-only. Use its review actions or schedule a new round."));
        if(i.Status is "COMPLETED" or "NO_SHOW"&&e.ScheduledStart>Now)throw new EmployeeRuleException(Loc.T("An interview cannot complete or record a no-show before it starts."));
        // If an existing interview was in PENDING_SLOT_SELECTION and a specific date/time is now being saved manually:
        if (i.Id.HasValue && oldStatus == "PENDING_SLOT_SELECTION" && (i.Status == "PENDING_SLOT_SELECTION" || string.IsNullOrWhiteSpace(i.Status)))
        {
            i.Status = "SCHEDULED";
        }

        var timeChanged = i.Id.HasValue && (e.ScheduledStart != i.ScheduledStart || e.ScheduledEnd != i.ScheduledEnd);
        var rescheduled = i.Id.HasValue && (timeChanged || i.Status == "RESCHEDULED") && oldStatus != "PENDING_SLOT_SELECTION";
        if (rescheduled && i.Status == "SCHEDULED") i.Status = "RESCHEDULED";
        if (rescheduled && string.IsNullOrWhiteSpace(i.Reason)) i.Reason = "Interview rescheduled by coordinator.";
        if (i.Id.HasValue && (rescheduled || i.Status is "CANCELLED" or "NO_SHOW")) InterviewReason(i.Reason);
        if (rescheduled && await db.Set<InterviewFeedback>().AnyAsync(f => f.InterviewId == e.Id && f.DeletedAt == null, ct)) throw new EmployeeRuleException(Loc.T("An interview with evaluations cannot be rescheduled. Preserve this round and arrange another."));
        i.InterviewMode=string.IsNullOrWhiteSpace(i.InterviewMode)?(string.IsNullOrWhiteSpace(i.MeetingUrl)?"ONSITE":"VIRTUAL"):i.InterviewMode;
        if(i.InterviewMode is not ("ONSITE" or "VIRTUAL"))throw new EmployeeRuleException(Loc.T("Choose virtual or on-site mode."));
        if(i.Status!="PENDING_SLOT_SELECTION"&&(i.InterviewMode=="VIRTUAL"&&string.IsNullOrWhiteSpace(i.MeetingUrl)||i.InterviewMode=="ONSITE"&&string.IsNullOrWhiteSpace(i.Location)))throw new EmployeeRuleException(Loc.T("Enter an HTTPS meeting link for virtual interviews or a location for on-site interviews."));
        if(i.SchedulingNotes?.Length>2000||i.Location?.Length>300||i.MeetingUrl?.Length>1000)throw new EmployeeRuleException(Loc.T("Review the length of the scheduling details."));
        await OptionalReference(i.InterviewTypeId,"INTERVIEW_TYPE",ct);await OptionalReference(i.OutcomeId,"INTERVIEW_OUTCOME",ct);
        await SnapshotInterviewCriteriaAsync(e,a,i,ct);
        e.InterviewerEmployeeId=i.LeadInterviewerId??i.InterviewerIds.FirstOrDefault();
        e.RoundNo=i.RoundNo;e.ScheduledStart=i.ScheduledStart;e.ScheduledEnd=i.ScheduledEnd;e.InterviewTypeId=i.InterviewTypeId;e.StatusId=await lifecycle.ReferenceAsync("INTERVIEW_STATUS",i.Status,ct);e.OutcomeId=i.OutcomeId;e.Location=i.Location;e.MeetingUrl=i.MeetingUrl;
        if(i.Status=="CANCELLED")e.CancelledAt??=Now;
        Stamp(e,!i.Id.HasValue);
        e.InterviewMode=i.InterviewMode;
        if(await security.IsInterviewCoordinatorAsync(ct)&&await BlindInterviewAsync(a.Id,ct)==null)e.SchedulingNotes=i.SchedulingNotes;
        else if(i.SchedulingNotes!=null)throw new EmployeeRuleException(Loc.T("Only an independent HR coordinator may change internal scheduling notes."));
        e.CalendarSequence++;
        if (i.Status == "COMPLETED" && !e.DecisionDueDate.HasValue)
            e.DecisionDueDate = RecruitmentRules.DecisionDue(await TodayAsync(ct), settings == null ? 3 : await settings.NumberAsync(Company,"RECRUITMENT_DECISION_DAYS",3,1,30,ct));
        Stamp(a,false);await db.SaveChangesAsync(ct);
        if(roundSkipped)
        {
            InterviewEvent(e,"ROUND_SKIPPED",$"Skipped from expected Round {expectedRound} to Round {i.RoundNo}: {i.Reason!.Trim()}");
            audit.Record("Recruitment interview",AuditAction.Update,e.Id,"Interview round skip exception",new{companyId=Company,expectedRound,assignedRound=i.RoundNo,reason=i.Reason!.Trim()});
            await db.SaveChangesAsync(ct);
        }
        await SaveInterviewersAsync(e,i,ct);
        InterviewEvent(e,!i.Id.HasValue?(i.Status=="PENDING_SLOT_SELECTION"?"INVITED":"SCHEDULED"):i.Status=="NO_SHOW"?"NO_SHOW":i.Status=="CANCELLED"?"CANCELLED":rescheduled?"RESCHEDULED":"UPDATED",i.Reason??"Interview details updated.");
        if (i.Status is "SCHEDULED" or "RESCHEDULED") await MoveApplicationAsync(a,"INTERVIEW",null,ct);
        if (messaging != null && i.Status is not "PENDING_SLOT_SELECTION") await messaging.InterviewAsync(Company,a,e,i.InterviewerIds,ct);
        await db.SaveChangesAsync(ct);
        return e.Id;
    }


    private async Task<long> OfferAsync(RecruitmentInput i, CancellationToken ct)
    {
        var a = await ApplicationAsync(i.ApplicationId, ct);
        if (i.PositionId <= 0) i.PositionId = a.AppliedPositionId;
        var p = await PositionAsync(i.PositionId, ct);
        var stage = await CodeAsync(a.StatusId, ct);
        if (RecruitmentRules.IsClosed(stage) || a.ConvertedEmployeeId.HasValue)
            throw new EmployeeRuleException(Loc.T("Reopen the application before creating an offer."));
        if (stage != "OFFER")
            throw new EmployeeRuleException(Loc.T("Record the hiring decision to offer before creating an offer."));

        if (!i.Id.HasValue && await db.Set<JobOffer>().AnyAsync(o => o.ApplicationId == a.Id && o.DeletedAt == null
            && db.ReferenceValues.Any(r => r.Id == o.StatusId && r.ValueCode != "REJECTED" && r.ValueCode != "DECLINED" && r.ValueCode != "EXPIRED"), ct))
            throw new EmployeeRuleException(Loc.T("This application already has an active offer. Update that offer instead."));

        if (i.PositionId != a.AppliedPositionId)
            throw new EmployeeRuleException(Loc.T("The offered position must match this application."));

        if (string.Equals(i.OfferAction, "draft", StringComparison.OrdinalIgnoreCase))
            i.Status = "DRAFT";
        else if (string.Equals(i.OfferAction, "submit", StringComparison.OrdinalIgnoreCase))
            i.Status = "PENDING_APPROVAL";
        else if (string.IsNullOrWhiteSpace(i.Status))
            i.Status = "DRAFT";

        var vacancy = await db.Set<JobVacancy>().SingleAsync(v => v.Id == a.VacancyId && v.CompanyId == Company && v.DeletedAt == null, ct);
        long? empTypeId = i.EmploymentTypeId > 0 ? i.EmploymentTypeId : vacancy.EmploymentTypeId;
        if (empTypeId.HasValue)
            await OptionalReference(empTypeId, "EMPLOYMENT_TYPE", ct);

        if (i.BasicSalary <= 0 || i.BasicSalary > 999999999999m || i.OfferDate.Year < 1900 || !i.ExpiryDate.HasValue
            || i.ExpiryDate < i.OfferDate || !i.ProposedStartDate.HasValue || i.ProposedStartDate < i.OfferDate)
            throw new EmployeeRuleException(Loc.T("Enter valid offer dates, an expiry date, a start date and a positive salary."));

        if (i.ProbationMonths is < 0 or > 24)
            throw new EmployeeRuleException(Loc.T("Probation period must be between 0 and 24 months."));

        i.SalaryFrequency = string.IsNullOrWhiteSpace(i.SalaryFrequency) ? "MONTHLY" : i.SalaryFrequency.Trim().ToUpperInvariant();
        if (i.SalaryFrequency is not ("MONTHLY" or "ANNUAL" or "DAILY" or "HOURLY"))
            throw new EmployeeRuleException(Loc.T("Choose a valid salary frequency."));

        i.OfferTemplateCode = string.IsNullOrWhiteSpace(i.OfferTemplateCode) ? "UPLOADED_PDF" : i.OfferTemplateCode.Trim().ToUpperInvariant();
        if (i.OfferTemplateCode is not ("UPLOADED_PDF" or "STANDARD_PERMANENT" or "FIXED_TERM_CONTRACT" or "EXECUTIVE_OFFER"))
            throw new EmployeeRuleException(Loc.T("Choose an approved offer letter format."));

        if (i.SpecialTerms?.Length > 2000)
            throw new EmployeeRuleException(Loc.T("Special terms / remarks cannot exceed 2,000 characters."));

        var empTypeCode = empTypeId.HasValue
            ? await db.ReferenceValues.Where(r => r.Id == empTypeId.Value).Select(r => r.ValueCode).FirstOrDefaultAsync(ct)
            : null;
        var isFixedTerm = empTypeCode is "CONTRACT" or "FIXED_TERM" or "TEMPORARY" || i.OfferTemplateCode == "FIXED_TERM_CONTRACT";
        if (i.ContractEndDate.HasValue && i.ContractEndDate <= i.ProposedStartDate)
            throw new EmployeeRuleException(Loc.T("Contract end date must be after the proposed start date."));
        if (isFixedTerm && i.Status == "PENDING_APPROVAL" && !i.ContractEndDate.HasValue && empTypeCode is "CONTRACT" or "FIXED_TERM")
            throw new EmployeeRuleException(Loc.T("Enter the contract end date for a fixed-term contract offer."));

        var isNew = !i.Id.HasValue;
        var o = i.Id.HasValue
            ? await db.Set<JobOffer>().SingleOrDefaultAsync(x => x.Id == i.Id && x.ApplicationId == a.Id && x.DeletedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Offer is unavailable."))
            : new JobOffer { ApplicationId = a.Id, OfferNo = await lifecycle.NumberAsync("OFFER_NO", "OFF", ct) };

        var previous = i.Id.HasValue ? await CodeAsync(o.StatusId, ct) : "";
        if (i.Id.HasValue) Version(o, i.RowVersion); else db.Add(o);

        if (previous is "ACCEPTED" or "REJECTED" or "DECLINED" or "EXPIRED")
            throw new EmployeeRuleException(Loc.T("This offer is finalized. Create a new offer if needed."));
        if (!RecruitmentRules.CanMoveOffer(previous, i.Status))
            throw new EmployeeRuleException(Loc.T("This offer status change is not allowed."));

        // Prevent bypassing the approval workflow or Send Offer action by posting APPROVED or SENT directly
        if (i.Status is "APPROVED" or "SENT" && previous != i.Status)
            throw new EmployeeRuleException(Loc.T("Direct status changes to Approved or Sent are not permitted. Submit the offer through the approval workflow and use Send Offer after approval."));

        var hasNewPdf = !string.IsNullOrWhiteSpace(i.OfferPdfFileKey);
        var effectivePdfKey = hasNewPdf ? i.OfferPdfFileKey!.Trim() : o.OfferPdfFileKey;
        var effectivePdfName = hasNewPdf ? i.OfferPdfFileName?.Trim() : o.OfferPdfFileName;
        var effectivePdfChecksum = hasNewPdf ? i.OfferPdfChecksum?.Trim() : o.OfferPdfChecksum;

        if (i.Status == "PENDING_APPROVAL" && string.IsNullOrWhiteSpace(effectivePdfKey))
            throw new EmployeeRuleException(Loc.T("Upload the formal Offer Letter PDF before submitting this offer for approval."));

        var newTermsHash = RecruitmentRules.ComputeOfferTermsHash(
            p.Id, empTypeId, i.BasicSalary, i.SalaryFrequency, i.ProposedStartDate, i.ProbationMonths, i.ContractEndDate, i.OfferTemplateCode, i.SpecialTerms, effectivePdfChecksum);

        var changedMaterialTerms = !isNew && (!string.IsNullOrEmpty(o.TermsHash)
            ? o.TermsHash != newTermsHash
            : (o.BasicSalary != i.BasicSalary || o.PositionId != i.PositionId || o.ProposedStartDate != i.ProposedStartDate
                || o.ProbationMonths != i.ProbationMonths || o.EmploymentTypeId != empTypeId
                || o.ContractEndDate != i.ContractEndDate || (o.SpecialTerms ?? "") != (i.SpecialTerms ?? "").Trim()
                || !string.Equals(o.OfferPdfChecksum ?? "", effectivePdfChecksum ?? "", StringComparison.OrdinalIgnoreCase)));

        if (previous == "SENT" && i.Status == "SENT" && changedMaterialTerms)
            throw new EmployeeRuleException(Loc.T("Return the sent offer to Draft before revising its employment terms."));

        var band = await db.CompanyJobGrades.SingleOrDefaultAsync(g => g.CompanyId == Company && g.JobGradeId == p.JobGradeId && g.IsActive && g.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Configure the salary range for this position's company grade first."));
        var outside = i.BasicSalary < band.MinimumSalary || i.BasicSalary > band.MaximumSalary;
        if (outside && string.IsNullOrWhiteSpace(i.OverrideReason))
            throw new EmployeeRuleException(Loc.T("The salary is outside the grade range. Enter an override reason for the approver."));

        if (i.Status == "PENDING_APPROVAL")
        {
            var otherCommitted = await db.Set<JobApplication>().CountAsync(app => app.VacancyId == vacancy.Id && app.DeletedAt == null && app.Id != a.Id
                && (app.ConvertedEmployeeId != null || db.Set<JobOffer>().Any(off => off.ApplicationId == app.Id && off.DeletedAt == null && (off.AcceptedAt != null || db.ReferenceValues.Any(r => r.Id == off.StatusId && (r.ValueCode == "SENT" || r.ValueCode == "APPROVED"))))), ct);
            if (otherCommitted >= vacancy.Openings)
                throw new EmployeeRuleException(Loc.T("All {0} opening(s) for this vacancy are already filled or reserved by active offers.", vacancy.Openings));
        }

        // Handle material revisions after submission or approval (Stage 4D)
        if (previous is "APPROVED" or "PENDING_APPROVAL" or "SENT" && (changedMaterialTerms || i.Status == "DRAFT"))
        {
            if (previous == "SENT" && i.Status == "DRAFT")
            {
                InterviewReason(i.Reason);
                foreach (var inv in await db.Set<ApplicationInvitation>().Where(x => x.ApplicationId == a.Id && x.OfferId == o.Id && x.Purpose == "OFFER" && x.ConsumedAt == null && x.RevokedAt == null).ToListAsync(ct))
                {
                    inv.RevokedAt = Now;
                    inv.UpdatedAt = Now;
                }
                foreach (var mail in await db.Set<RecruitmentEmail>().Where(m => m.ApplicationId == a.Id && m.TemplateCode == "OFFER" && (m.Status == "PENDING" || m.Status == "FAILED")).ToListAsync(ct))
                {
                    mail.Status = "CANCELLED";
                    mail.UpdatedAt = Now;
                }
            }

            var wasApproved = previous == "APPROVED" || o.ApprovedAt.HasValue;
            o.ApprovedBy = null;
            o.ApprovedAt = null;

            var activeRequests = await db.Set<ApprovalRequest>()
                .Where(r => r.CompanyId == Company && r.ProcessCode == JobOfferProcessCode && r.EntityId == o.Id && r.DeletedAt == null && (r.Status == "PENDING" || r.Status == "APPROVED"))
                .ToListAsync(ct);
            foreach (var req in activeRequests)
            {
                req.Status = wasApproved && changedMaterialTerms ? "INVALIDATED" : "CANCELLED";
                req.CompletedAt = Now;
                req.CancellationReason = wasApproved && changedMaterialTerms
                    ? "Invalidated due to material changes to offer terms after approval."
                    : "Cancelled due to offer revision.";
                Stamp(req, false);

                var openTasks = await db.Set<ApprovalTask>()
                    .Where(t => t.ApprovalRequestId == req.Id && t.DeletedAt == null && (t.Status == "PENDING" || t.Status == "QUEUED"))
                    .ToListAsync(ct);
                foreach (var ot in openTasks)
                {
                    ot.Status = "CANCELLED";
                    Stamp(ot, false);
                }
            }

            if (wasApproved && changedMaterialTerms)
            {
                audit.Record("Job offer", AuditAction.Update, o.Id, "Offer approval invalidated due to material changes",
                    new { companyId = Company, offerId = o.Id, previousStatus = previous, newStatus = i.Status });
            }
        }

        o.PositionId = p.Id;
        o.EmploymentTypeId = empTypeId;
        o.OfferDate = i.OfferDate;
        o.ProposedStartDate = i.ProposedStartDate;
        o.BasicSalary = i.BasicSalary;
        o.SalaryFrequency = i.SalaryFrequency;
        o.ProbationMonths = i.ProbationMonths;
        o.ContractEndDate = i.ContractEndDate;
        o.OfferTemplateCode = i.OfferTemplateCode;
        o.SpecialTerms = string.IsNullOrWhiteSpace(i.SpecialTerms) ? null : i.SpecialTerms.Trim();
        if (hasNewPdf)
        {
            o.OfferPdfFileKey = effectivePdfKey;
            o.OfferPdfFileName = effectivePdfName;
            o.OfferPdfChecksum = effectivePdfChecksum;
            o.OfferPdfUploadedAt = Now;
            o.OfferPdfUploadedBy = Actor;
        }
        o.ExpiryDate = i.ExpiryDate;
        o.SalaryOverride = outside;
        o.OverrideReason = i.OverrideReason;
        o.TermsHash = newTermsHash;

        if (i.Status == "PENDING_APPROVAL")
        {
            o.SubmittedBy = Actor ?? o.CreatedBy;
            o.SubmittedAt = Now;
            o.ReturnedReason = null;
        }

        if (i.Status is "ACCEPTED" or "REJECTED" or "DECLINED" or "EXPIRED")
            await DecideOfferAsync(a, o, i.Status, i.Reason, ct);
        else
            o.StatusId = await RefAsync("OFFER_STATUS", i.Status, ct);

        Stamp(o, isNew);
        Stamp(a, false);
        await db.SaveChangesAsync(ct);

        if (previous != i.Status)
            AddHistory(a.Id, o.Id, previous, i.Status, i.Reason);

        if (i.Status == "DRAFT")
        {
            audit.Record("Job offer", isNew ? AuditAction.Create : AuditAction.Update, o.Id,
                isNew ? "Offer drafted" : (changedMaterialTerms ? "Offer materially revised" : "Offer draft updated"),
                new { companyId = Company, offerNo = o.OfferNo, basicSalary = o.BasicSalary, startDate = o.ProposedStartDate });
        }
        else if (i.Status == "PENDING_APPROVAL" && (previous != "PENDING_APPROVAL" || changedMaterialTerms || isNew))
        {
            audit.Record("Job offer", isNew ? AuditAction.Create : AuditAction.Update, o.Id,
                "Offer submitted for approval",
                new { companyId = Company, offerNo = o.OfferNo, basicSalary = o.BasicSalary, startDate = o.ProposedStartDate });
            await InitiateOfferApprovalWorkflowAsync(a, o, ct);
        }

        return o.Id;
    }

    public Task<EmployeeCreationResult> ConvertAsync(RecruitmentInput i, CancellationToken ct, ProcessedPicture? profilePicture = null) => lifecycle.TransactionAsync(async () =>
    {
        if (security != null) await security.RequireConversionAsync(ct);
        var offer = await db.Set<JobOffer>().SingleOrDefaultAsync(value => value.Id == i.Id && value.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Offer is unavailable."));
        var application = await ApplicationAsync(offer.ApplicationId, ct); Version(offer, i.RowVersion);
        if (application.ConvertedEmployeeId.HasValue) throw new EmployeeRuleException(Loc.T("This application is already converted."));
        if (await CodeAsync(application.StatusId, ct) != "OFFER") throw new EmployeeRuleException(Loc.T("Only an application in the Offer stage can be converted."));
        var accepted = await lifecycle.ReferenceAsync("OFFER_STATUS", "ACCEPTED", ct);
        if (offer.StatusId != accepted || offer.AcceptedAt == null || offer.ProposedStartDate == null)
            throw new EmployeeRuleException(Loc.T("Only an accepted offer with a start date can be converted."));
        if (i.ProbationMonths is < 0 or > 24) throw new EmployeeRuleException(Loc.T("Probation must be between 0 and 24 months."));

        var personal = await db.Set<ApplicantPersonalDetail>().SingleOrDefaultAsync(value => value.ApplicationId == application.Id && value.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Complete the applicant's personal information first."));
        if ((personal.EncryptedNricOrPassport is null || personal.NricOrPassportBlindIndex is null) && (personal.EncryptedPassportNo is null || personal.PassportNoBlindIndex is null)
            || !personal.DateOfBirth.HasValue || string.IsNullOrWhiteSpace(personal.MobileNo))
            throw new EmployeeRuleException(Loc.T("Complete NRIC or passport number, date of birth and mobile number in the employee fill-up form before conversion."));
        if (!await db.Set<ApplicantDeclaration>().AnyAsync(value => value.ApplicationId == application.Id && value.DataConsent && value.DeletedAt == null, ct))
            throw new EmployeeRuleException(Loc.T("Record the applicant's PDPA consent first."));

        var vacancy = await db.Set<JobVacancy>().SingleAsync(value => value.Id == application.VacancyId && value.CompanyId == Company && value.DeletedAt == null, ct);
        var filled = await db.Set<JobApplication>().CountAsync(value => value.VacancyId == vacancy.Id && value.ConvertedEmployeeId != null && value.DeletedAt == null, ct);
        if (filled >= vacancy.Openings) throw new EmployeeRuleException(Loc.T("This vacancy has already filled all available openings."));

        var statutory = await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(value => value.ApplicationId == application.Id && value.DeletedAt == null, ct);
        var effectiveProbation = i.ProbationMonths >= 0 ? i.ProbationMonths : offer.ProbationMonths;
        var statusId = await lifecycle.ReferenceAsync("EMPLOYMENT_STATUS", effectiveProbation == 0 ? "CONFIRMED" : "PROBATION", ct);
        var education = await db.Set<ApplicantEducation>().AsNoTracking().Where(value => value.ApplicationId == application.Id && value.DeletedAt == null).ToListAsync(ct);
        var employment = await db.Set<ApplicantEmploymentHistory>().AsNoTracking().Where(value => value.ApplicationId == application.Id && value.DeletedAt == null).ToListAsync(ct);
        var emergency = await db.Set<ApplicantEmergencyContact>().AsNoTracking().Where(value => value.ApplicationId == application.Id && value.DeletedAt == null).OrderByDescending(value => value.IsPrimary).ToListAsync(ct);
        var applicantDependants = await db.Set<ApplicantDependent>().AsNoTracking().Where(value => value.ApplicationId == application.Id && value.DeletedAt == null).ToListAsync(ct);

        var address = string.Join(", ", new[] { personal.Address, personal.AddressCity, personal.AddressPostcode, personal.AddressState, personal.AddressCountry }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var effectiveEmpType = i.EmploymentTypeId > 0 ? i.EmploymentTypeId : (offer.EmploymentTypeId ?? vacancy.EmploymentTypeId ?? 0);

        if (string.IsNullOrWhiteSpace(i.LoginEmail))
            throw new EmployeeRuleException(Loc.T("Enter a company email address for the employee."));
        var loginEmail = i.LoginEmail.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(loginEmail, @"^[^@\s]+@[^@\s]+\.[^@\s]+$") || loginEmail.Length > 320)
            throw new EmployeeRuleException(Loc.T("Enter a valid company email address (at most 320 characters)."));
        var normalizedLoginEmail = loginEmail.ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == normalizedLoginEmail, ct))
            throw new EmployeeRuleException(Loc.T("The company email '{0}' is already in use by another user in HRMS. Please enter a different email address.", loginEmail));
        if (!i.UserGroupId.HasValue || i.UserGroupId <= 0)
            throw new EmployeeRuleException(Loc.T("Select an HRMS User Group for the new employee."));
        i.LoginEmail = normalizedLoginEmail;
        await RecruitmentConversionReadiness.RequireAsync(db,application.Id,ct);

        if (statutory?.BankId == null || statutory.EncryptedBankAccountNo == null || string.IsNullOrWhiteSpace(statutory.BankAccountNoLast4))
            throw new EmployeeRuleException(Loc.T("The candidate must have valid bank details recorded before conversion to employee."));

        if (emergency.Count == 0)
            throw new EmployeeRuleException(Loc.T("The candidate must have at least one emergency contact recorded before conversion to employee."));
        var defaultRelId = await db.ReferenceValues
            .Where(r => r.ReferenceType.TypeCode == "RELATIONSHIP" && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == Company))
            .OrderByDescending(r => r.ValueCode == "OTHER" || r.ValueCode == "OTHERS" || r.ValueName == "Other" || r.ValueName == "Others")
            .ThenByDescending(r => r.CompanyId)
            .Select(r => (long?)r.Id)
            .FirstOrDefaultAsync(ct);
        RecruitmentInput? submissionInput = null;
        var latestSubmission = await db.Set<ApplicantFillUpSubmission>().Where(s => s.ApplicationId == application.Id).OrderByDescending(s => s.VersionNo).FirstOrDefaultAsync(ct);
        if (latestSubmission?.ProtectedPayload != null && latestSubmission.ProtectedPayload.Length > 0)
        {
            try
            {
                var payloadJson = protector.CreateProtector("Recruitment.FillUpSubmission.v1").Unprotect(latestSubmission.ProtectedPayload);
                submissionInput = JsonSerializer.Deserialize<RecruitmentInput>(payloadJson);
            }
            catch (Exception ex)
            {
                audit.Record("ApplicantFillUpSubmission", AuditAction.Update, latestSubmission.Id, $"Error: FillUp submission payload could not be decrypted during conversion: {ex.Message}", new { applicationId = application.Id, submissionId = latestSubmission.Id });
                throw new EmployeeRuleException(Loc.T("Unable to decrypt candidate fill-up submission (version {0}). Conversion cannot proceed without candidate declarations and background data: {1}", latestSubmission.VersionNo, ex.Message));
            }
        }

        var isPermSame = string.IsNullOrWhiteSpace(personal.PermanentAddress)
            || personal.PermanentAddress.Trim() == address.Trim()
            || personal.PermanentAddress.Trim() == personal.Address?.Trim();

        var creationInput = new EmployeeCreationInput
        {
            Employment = new NewEmployeeEmployment
            {
                FullName = personal.FullName, PreferredName = personal.PreferredName, BranchId = i.BranchId, PositionId = offer.PositionId, SuperiorId = i.SuperiorId,
                EmploymentTypeId = effectiveEmpType, DateOfJoining = offer.ProposedStartDate, StatusId = statusId, BasicSalary = offer.BasicSalary,
                ProbationEndDate = effectiveProbation == 0 ? null : offer.ProposedStartDate.Value.AddMonths(effectiveProbation),
                ConfirmationDate = effectiveProbation == 0 ? offer.ProposedStartDate : null
            },
            Personal = new NewEmployeePersonal
            {
                PassportExpiryDate = personal.PassportExpiryDate, WorkPassType = personal.WorkPassType, WorkPassExpiryDate = personal.WorkPassExpiryDate,
                DateOfBirth = personal.DateOfBirth, PlaceOfBirth = personal.PlaceOfBirth, AcademicHonors = personal.AcademicHonors ?? submissionInput?.AcademicHonors, GenderId = personal.GenderId, RaceId = personal.RaceId, ReligionId = personal.ReligionId,
                NationalityId = personal.NationalityId, MaritalStatusId = personal.MaritalStatusId
            },
            Contact = new NewEmployeeContact
            {
                PersonalEmail = personal.PersonalEmail, MobileNumber = personal.MobileNo,
                HomePhone = !string.IsNullOrWhiteSpace(i.HomePhone) ? i.HomePhone : submissionInput?.HomePhone,
                CurrentAddress = address,
                PermanentAddress = isPermSame ? address : (personal.PermanentAddress?.Trim() ?? address),
                PermanentSameAsCurrent = isPermSame
            },
            EmergencyContacts = emergency.Select(value => new NewEmployeeEmergencyContact { ContactName = value.ContactName, RelationshipId = value.RelationshipId ?? defaultRelId, ContactNumber = value.ContactNo, Email = value.Email }).ToList(),
            PrimaryEmergencyContact = emergency.FindIndex(value => value.IsPrimary) is var primary && primary >= 0 ? primary : 0,
            Education = education.Select((value, idx) => new NewEmployeeEducation
            {
                SourceApplicantEducationId = value.Id,
                EducationLevelId = value.EducationLevelId,
                Institution = value.Institution,
                FieldOfStudy = value.FieldOfStudy,
                GradeOrCgpa = value.GradeOrCgpa,
                StartYear = value.StartYear,
                EndYear = value.EndYear,
                HonorsAwards = value.HonorsAwards?.Trim()
            }).ToList(),
            EmploymentHistory = employment.Select(value => new NewEmployeePreviousEmployment
            {
                SourceApplicantEmploymentHistoryId = value.Id,
                CompanyName = value.CompanyName,
                Position = value.Position,
                StartDate = value.StartDate,
                EndDate = value.EndDate,
                CommencingSalary = value.CommencingSalary,
                LastSalary = value.LastSalary,
                ReasonForLeaving = value.ReasonForLeaving
            }).ToList(),
            AcknowledgeDuplicate = i.AcknowledgeDuplicate, DuplicateAcknowledgementToken = i.DuplicateAcknowledgementToken,
            LoginAccount = new NewEmployeeLoginAccount { CreateLogin = true, LoginEmail = i.LoginEmail, UserGroupId = i.UserGroupId }
        };

        var result = await employeeCreation.CreateAsync(creationInput, ct, new EmployeeCreationOptions(
            "Accepted offer conversion", "RECRUITMENT_CONVERSION",
            new PreparedIdentity(personal.EncryptedNricOrPassport, personal.NricOrPassportBlindIndex, personal.EncryptedPassportNo, personal.PassportNoBlindIndex),
            statutory is null ? null : new PreparedStatutory(statutory.EncryptedEpfNo, statutory.EncryptedSocsoNo, statutory.EncryptedIncomeTaxNo, statutory.TaxResidencyId),
            profilePicture));

        // Transfer encrypted Bank Account from ApplicantStatutoryInfo
        if (statutory?.BankId != null && statutory.EncryptedBankAccountNo != null && !string.IsNullOrWhiteSpace(statutory.BankAccountNoLast4))
        {
            if (!await db.EmployeeBankAccounts.AnyAsync(b => b.EmployeeId == result.EmployeeId && b.DeletedAt == null, ct))
            {
                db.EmployeeBankAccounts.Add(new EmployeeBankAccount
                {
                    EmployeeId = result.EmployeeId,
                    BankNameId = statutory.BankId,
                    AccountHolderName = EmployeeFieldValidation.NormalizeUpper(!string.IsNullOrWhiteSpace(statutory.AccountHolderName) ? statutory.AccountHolderName : personal.FullName) ?? personal.FullName,
                    EncryptedAccountNumber = statutory.EncryptedBankAccountNo,
                    AccountNumberLast4 = statutory.BankAccountNoLast4,
                    IsPrimary = true,
                    ValidFrom = offer.ProposedStartDate.Value,
                    CreatedAt = Now,
                    CreatedBy = lifecycle.Actor
                });
            }
        }

        // Transfer Family / Dependants from ApplicantDependent
        if (applicantDependants.Count > 0)
        {
            foreach (var dep in applicantDependants)
            {
                var depRelId = dep.RelationshipId ?? defaultRelId;
                db.EmployeeDependents.Add(new EmployeeDependent
                {
                    EmployeeId = result.EmployeeId,
                    FullName = EmployeeFieldValidation.NormalizeUpper(dep.FullName) ?? dep.FullName,
                    RelationshipId = depRelId,
                    DateOfBirth = dep.DateOfBirth,
                    EncryptedIcOrPassport = dep.EncryptedIcOrPassport,
                    CreatedAt = Now,
                    CreatedBy = lifecycle.Actor
                });
            }
            var empPersonal = await db.EmployeePersonalProfiles.SingleOrDefaultAsync(p => p.EmployeeId == result.EmployeeId && p.DeletedAt == null, ct);
            if (empPersonal != null)
            {
                empPersonal.DependentsCount = applicantDependants.Count;
            }
        }

        // Transfer Languages Proficiency from FillUp submission
        if (submissionInput?.LanguagesProficiency != null)
        {
            foreach (var lang in submissionInput.LanguagesProficiency.Where(l => !string.IsNullOrWhiteSpace(l.Language)))
            {
                db.EmployeeLanguages.Add(new EmployeeLanguage
                {
                    EmployeeId = result.EmployeeId,
                    Language = lang.Language.Trim(),
                    WrittenRating = lang.WrittenRating is >= 1 and <= 5 ? lang.WrittenRating : 3,
                    SpokenRating = lang.SpokenRating is >= 1 and <= 5 ? lang.SpokenRating : 3,
                    CreatedAt = Now,
                    CreatedBy = lifecycle.Actor
                });
            }
        }

        // Transfer Professional Memberships from FillUp submission
        if (submissionInput?.ProfessionalMemberships != null)
        {
            foreach (var mem in submissionInput.ProfessionalMemberships.Where(m => !string.IsNullOrWhiteSpace(m.Institution)))
            {
                db.EmployeeProfessionalMemberships.Add(new EmployeeProfessionalMembership
                {
                    EmployeeId = result.EmployeeId,
                    Institution = mem.Institution!.Trim(),
                    GradeOfMembership = mem.GradeOfMembership?.Trim(),
                    DateJoined = mem.DateJoined?.Trim(),
                    CreatedAt = Now,
                    CreatedBy = lifecycle.Actor
                });
            }
        }

        // Transfer Conflicts of Interest (Company Relatives & Directorships) from FillUp submission
        if (submissionInput?.OtherInfo != null)
        {
            if (submissionInput.OtherInfo.Relatives != null)
            {
                foreach (var rel in submissionInput.OtherInfo.Relatives.Where(r => !string.IsNullOrWhiteSpace(r.Name)))
                {
                    db.EmployeeConflictsOfInterest.Add(new EmployeeConflictOfInterest
                    {
                        EmployeeId = result.EmployeeId,
                        DeclarationType = "RELATIVE_IN_COMPANY",
                        PersonOrEntityName = rel.Name!.Trim(),
                        RelationshipOrPosition = rel.Relationship?.Trim(),
                        Details = rel.Designation?.Trim(),
                        CreatedAt = Now,
                        CreatedBy = lifecycle.Actor
                    });
                }
            }

            if (submissionInput.OtherInfo.Directorships != null)
            {
                foreach (var dir in submissionInput.OtherInfo.Directorships.Where(d => !string.IsNullOrWhiteSpace(d.CompanyName)))
                {
                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(dir.DateOfAppointment)) parts.Add($"Appointed: {dir.DateOfAppointment.Trim()}");
                    if (!string.IsNullOrWhiteSpace(dir.TotalSharesHeld)) parts.Add($"Shares: {dir.TotalSharesHeld.Trim()}");
                    if (!string.IsNullOrWhiteSpace(dir.Remark)) parts.Add($"Remark: {dir.Remark.Trim()}");
                    db.EmployeeConflictsOfInterest.Add(new EmployeeConflictOfInterest
                    {
                        EmployeeId = result.EmployeeId,
                        DeclarationType = "DIRECTORSHIP",
                        PersonOrEntityName = dir.CompanyName!.Trim(),
                        RelationshipOrPosition = dir.Occupation?.Trim(),
                        Details = parts.Count > 0 ? string.Join("; ", parts) : null,
                        CreatedAt = Now,
                        CreatedBy = lifecycle.Actor
                    });
                }
            }
        }

        // Transfer Applicant Documents (CV, certificates, supporting docs, signed offer letter) to Employee Documents with file isolation
        var applicantDocs = await db.Set<ApplicantDocument>().Where(d => d.ApplicationId == application.Id && d.DeletedAt == null).ToListAsync(ct);
        var cvDocTypeId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "DOCUMENT_TYPE" && (r.ValueCode == "CV" || r.ValueName == "Cv" || r.ValueName == "CV") && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == Company)).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
        var certDocTypeId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "DOCUMENT_TYPE" && (r.ValueCode == "CERTIFICATE" || r.ValueName == "Certificate") && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == Company)).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
        var employmentLetterDocTypeId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "DOCUMENT_TYPE" && (r.ValueCode == "EMPLOYMENT_LETTER" || r.ValueName == "Employment Letter") && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == Company)).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
        var suppDocTypeId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "DOCUMENT_TYPE" && (r.ValueCode == "SUPPORTING" || r.ValueName == "Supporting") && r.IsActive && r.DeletedAt == null && (r.CompanyId == null || r.CompanyId == Company)).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);

        bool transferredSignedOffer = false;
        foreach (var doc in applicantDocs)
        {
            string? docKind = null;
            if (!string.IsNullOrWhiteSpace(doc.Metadata))
            {
                try
                {
                    using var docMeta = JsonDocument.Parse(doc.Metadata);
                    if (docMeta.RootElement.ValueKind == JsonValueKind.Object &&
                        docMeta.RootElement.TryGetProperty("kind", out var kindProp))
                    {
                        docKind = kindProp.GetString()?.ToUpperInvariant();
                    }
                }
                catch { }
            }

            // Skip superseded signed offer documents so only the active signed offer PDF transfers on conversion.
            if (docKind == "SIGNED_OFFER_LETTER"
                && !string.IsNullOrWhiteSpace(offer.SignedOfferPdfFileKey)
                && !string.Equals(doc.FileObjectKey, offer.SignedOfferPdfFileKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var extension = System.IO.Path.GetExtension(doc.FileObjectKey).ToLowerInvariant();
            var newKey = Guid.NewGuid().ToString("N") + extension;

            // Duplicate stored file in database if it exists to isolate employee document from candidate retention purges
            var existingStoredFile = await db.Set<RecruitmentStoredFile>().FirstOrDefaultAsync(f => f.FileKey == doc.FileObjectKey, ct);
            if (existingStoredFile != null)
            {
                db.Set<RecruitmentStoredFile>().Add(new RecruitmentStoredFile
                {
                    FileKey = newKey,
                    FileData = existingStoredFile.FileData,
                    ContentType = existingStoredFile.ContentType,
                    FileName = existingStoredFile.FileName,
                    Checksum = existingStoredFile.Checksum,
                    CreatedAt = Now
                });
            }

            // Determine target DocumentTypeId
            var targetDocTypeId = doc.DocumentTypeId;
            if (!targetDocTypeId.HasValue)
            {
                targetDocTypeId = docKind switch
                {
                    "CV" => cvDocTypeId,
                    "CERTIFICATE" => certDocTypeId,
                    "SIGNED_OFFER_LETTER" => employmentLetterDocTypeId ?? suppDocTypeId ?? cvDocTypeId,
                    _ => suppDocTypeId ?? cvDocTypeId
                };
            }

            var finalKey = existingStoredFile != null ? newKey : doc.FileObjectKey;
            if (!await db.EmployeeDocuments.AnyAsync(ed => ed.EmployeeId == result.EmployeeId && ed.FileObjectKey == finalKey && ed.DeletedAt == null, ct))
            {
                db.EmployeeDocuments.Add(new EmployeeDocument
                {
                    EmployeeId = result.EmployeeId,
                    DocumentTypeId = targetDocTypeId,
                    FileObjectKey = finalKey,
                    Metadata = doc.Metadata,
                    Checksum = doc.Checksum,
                    CreatedAt = Now,
                    CreatedBy = lifecycle.Actor
                });
            }

            if (!string.IsNullOrWhiteSpace(offer.SignedOfferPdfFileKey)
                && string.Equals(doc.FileObjectKey, offer.SignedOfferPdfFileKey, StringComparison.OrdinalIgnoreCase))
            {
                transferredSignedOffer = true;
            }
        }

        // Backfill signed offer PDF if present on the offer entity but missing from active ApplicantDocument rows
        if (!transferredSignedOffer && !string.IsNullOrWhiteSpace(offer.SignedOfferPdfFileKey))
        {
            var signedStored = await db.Set<RecruitmentStoredFile>().FirstOrDefaultAsync(f => f.FileKey == offer.SignedOfferPdfFileKey, ct);
            var finalSignedKey = offer.SignedOfferPdfFileKey;
            if (signedStored != null)
            {
                finalSignedKey = Guid.NewGuid().ToString("N") + ".pdf";
                db.Set<RecruitmentStoredFile>().Add(new RecruitmentStoredFile
                {
                    FileKey = finalSignedKey,
                    FileData = signedStored.FileData,
                    ContentType = signedStored.ContentType,
                    FileName = signedStored.FileName,
                    Checksum = signedStored.Checksum,
                    CreatedAt = Now
                });
            }

            db.EmployeeDocuments.Add(new EmployeeDocument
            {
                EmployeeId = result.EmployeeId,
                DocumentTypeId = employmentLetterDocTypeId ?? suppDocTypeId ?? cvDocTypeId,
                FileObjectKey = finalSignedKey,
                Metadata = JsonSerializer.Serialize(new
                {
                    kind = "SIGNED_OFFER_LETTER",
                    offerId = offer.Id,
                    offerNo = offer.OfferNo,
                    fileName = offer.SignedOfferPdfFileName ?? "SignedOfferLetter.pdf",
                    contentType = "application/pdf"
                }),
                Checksum = offer.SignedOfferPdfChecksum,
                CreatedAt = Now,
                CreatedBy = lifecycle.Actor
            });
        }
        await db.SaveChangesAsync(ct);

        application.ConvertedEmployeeId = result.EmployeeId;
        application.ConvertedAt = Now;
        await MoveApplicationAsync(application, "HIRED", null, ct);
        Stamp(application, false);
        Stamp(offer, false);
        await db.SaveChangesAsync(ct);

        if (messaging != null && result.UserId.HasValue)
        {
            var issuedLoginEmail = (result.LoginEmail ?? i.LoginEmail ?? string.Empty).Trim();
            var candidatePersonalEmail = (personal.PersonalEmail ?? string.Empty).Trim();
            // 1. Send Company Email account & login instructions to Candidate's PERSONAL email
            //    only when it is a different inbox from the login email receiving the WELCOME setup link.
            if (!string.IsNullOrWhiteSpace(candidatePersonalEmail) &&
                !string.Equals(candidatePersonalEmail, issuedLoginEmail, StringComparison.OrdinalIgnoreCase))
            {
                await messaging.CompanyEmailIssuedAsync(Company, application.Id, personal.FullName, candidatePersonalEmail, issuedLoginEmail, ct: ct);
            }
            // 2. Send HRMS Account setup link (with login email & password setup CTA) to Candidate's login email
            await messaging.WelcomeAsync(Company, application.Id, result.UserId.Value, personal.PersonalEmail, ct);
        }

        await FulfilRequisitionAsync(vacancy.RequisitionId, ct);
        if (filled + 1 >= vacancy.Openings)
        {
            vacancy.StatusId = await lifecycle.ReferenceAsync("VACANCY_STATUS", "CLOSED", ct);
            vacancy.IsActive = false;
            Stamp(vacancy, false);
        }
        audit.Record("JobApplication", AuditAction.Update, application.Id,
            "Accepted offer converted to employee, company email instructions sent to personal email, and HRMS login sent to company email.",
            new { employeeId = result.EmployeeId, offerId = offer.Id, companyId = Company, loginCreated = result.UserId.HasValue, vacancyId = vacancy.Id, vacancyFilled = filled + 1, vacancy.Openings });
        return result;
    }, ct);
}
