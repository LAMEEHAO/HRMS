using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class RecruitmentService(HrmsDbContext db, EmployeeLifecycleService lifecycle, IHrmsAuditWriter audit,
    PersonalDataProtector protector, ISystemParameterService parameters)
{
    private long Company => lifecycle.CompanyId;
    public Task<bool> SaveOnboardingAsync(OnboardingInput i,CancellationToken ct)=>lifecycle.TransactionAsync(async()=>
    {
        var o=await db.Set<OnboardingCase>().SingleOrDefaultAsync(o=>o.Id==i.Id&&o.DeletedAt==null,ct)
            ??throw new EmployeeRuleException("Onboarding is unavailable.");
        if(!o.EmployeeId.HasValue)throw new EmployeeRuleException("Convert the accepted offer before onboarding.");
        var e=await lifecycle.EmployeeAsync(o.EmployeeId.Value,i.EmployeeVersion,ct);Version(o,i.RowVersion);
        if(o.CompletedAt!=null)throw new EmployeeRuleException("Onboarding is already completed. Maintain the employee record separately.");
        if(!e.IsActive)throw new EmployeeRuleException("Onboarding requires an active employee.");
        switch(i.Operation)
        {
            case "bank":
                await lifecycle.ValidateReferenceAsync(i.BankId,"BANK",ct);
                if(string.IsNullOrWhiteSpace(i.AccountHolder)||string.IsNullOrWhiteSpace(i.AccountNumber))throw new EmployeeRuleException("Bank, account holder and account number are required.");
                var number=string.Concat(i.AccountNumber.Where(char.IsDigit));
                if(number.Length<4||number.Length>40)throw new EmployeeRuleException("Enter a valid bank account number.");
                if(await db.EmployeeBankAccounts.AnyAsync(b=>b.EmployeeId==e.Id&&b.IsPrimary&&b.DeletedAt==null,ct))throw new EmployeeRuleException("A primary bank account already exists. No duplicate account was added.");
                db.EmployeeBankAccounts.Add(new(){EmployeeId=e.Id,BankNameId=i.BankId,AccountHolderName=i.AccountHolder.Trim(),EncryptedAccountNumber=protector.Encrypt(number),AccountNumberLast4=number[^4..],IsPrimary=true,ValidFrom=e.DateOfJoining,CreatedAt=Now,CreatedBy=lifecycle.Actor});
                break;
            case "emergency":
                if(string.IsNullOrWhiteSpace(i.ContactName)||string.IsNullOrWhiteSpace(i.ContactNumber))throw new EmployeeRuleException("Emergency contact name and number are required.");
                await lifecycle.ValidateReferenceAsync(i.RelationshipId,"RELATIONSHIP",ct);
                db.EmployeeEmergencyContacts.Add(new(){EmployeeId=e.Id,ContactName=i.ContactName.Trim(),ContactNumber=i.ContactNumber.Trim(),RelationshipId=i.RelationshipId,IsPrimary=!await db.EmployeeEmergencyContacts.AnyAsync(c=>c.EmployeeId==e.Id&&c.IsPrimary,ct),CreatedAt=Now});
                break;
            case "dependant":
                if(string.IsNullOrWhiteSpace(i.DependantName)||i.DateOfBirth>EmployeeLifecycleService.Today)throw new EmployeeRuleException("Enter a dependant name and valid date of birth.");
                await lifecycle.ValidateReferenceAsync(i.RelationshipId,"RELATIONSHIP",ct);
                db.EmployeeDependents.Add(new(){EmployeeId=e.Id,FullName=i.DependantName.Trim(),RelationshipId=i.RelationshipId,DateOfBirth=i.DateOfBirth,CreatedAt=Now,CreatedBy=lifecycle.Actor});
                var personal=await db.EmployeePersonalProfiles.SingleOrDefaultAsync(p=>p.EmployeeId==e.Id&&p.DeletedAt==null,ct);
                if(personal!=null){personal.DependentsCount=await db.EmployeeDependents.CountAsync(d=>d.EmployeeId==e.Id&&d.DeletedAt==null,ct)+1;personal.UpdatedAt=Now;personal.UpdatedBy=lifecycle.Actor;}
                break;
            case "complete":
                if(!i.DependantsReviewed||!await db.EmployeeBankAccounts.AnyAsync(b=>b.EmployeeId==e.Id&&b.IsPrimary&&b.DeletedAt==null,ct)||!await db.EmployeeEmergencyContacts.AnyAsync(c=>c.EmployeeId==e.Id,ct))throw new EmployeeRuleException("Record a primary bank account, an emergency contact and confirm the dependants review before completing onboarding.");
                o.StatusId=await lifecycle.ReferenceAsync("ONBOARDING_STATUS","COMPLETED",ct);o.CompletedAt=Now;
                break;
            default:throw new EmployeeRuleException("Choose a valid onboarding action.");
        }
        lifecycle.Touch(e);Stamp(o,false);
        audit.Record("Onboarding",AuditAction.Update,o.Id,"Onboarding information updated.",new{companyId=Company,employeeId=e.Id,operation=i.Operation,dependantsReviewed=i.DependantsReviewed});
        return true;
    },ct);
    private DateTimeOffset Now => DateTimeOffset.UtcNow;
    private void Stamp<T>(T entity, bool create) where T : class
    {
        var entry = db.Entry(entity);
        if (create) { entry.Property("CreatedAt").CurrentValue = Now; entry.Property("CreatedBy").CurrentValue = lifecycle.Actor; }
        if (entry.Metadata.FindProperty("UpdatedAt") != null) { entry.Property("UpdatedAt").CurrentValue = Now; entry.Property("UpdatedBy").CurrentValue = lifecycle.Actor; }
    }
    public void Version<T>(T entity, string? encoded) where T : class
    {
        byte[] version;
        try { version = Convert.FromBase64String(encoded ?? ""); }
        catch (FormatException) { throw new EmployeeRuleException("Refresh this record before saving."); }
        var current = db.Entry(entity).Property<byte[]>("RowVersion");
        if (version.Length != 8 || !version.SequenceEqual(current.CurrentValue!)) throw new EmployeeRuleException("This record changed. Refresh and try again.");
        current.OriginalValue = version;
    }
    private async Task<JobApplication> ApplicationAsync(long id, CancellationToken ct) =>
        await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == id && a.AppliedCompanyId == Company && a.DeletedAt == null, ct)
        ?? throw new EmployeeRuleException("Application is unavailable in this company.");
    private async Task<Position> PositionAsync(long id, CancellationToken ct) =>
        await db.Positions.SingleOrDefaultAsync(p => p.Id == id && p.CompanyId == Company && p.IsActive && p.DeletedAt == null, ct)
        ?? throw new EmployeeRuleException("Select an active position in this company.");
    private async Task OptionalReference(long? id, string type, CancellationToken ct) { if (id.HasValue) await lifecycle.ValidateReferenceAsync(id,type,ct); }

    public Task<long> SaveAsync(string section, RecruitmentInput input, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        long id = section switch {
            "job-vacancies" => await VacancyAsync(input, ct),
            "candidates-applicants" => await ApplicantAsync(input, ct),
            "interviews" => await InterviewAsync(input, ct),
            "job-offers" => await OfferAsync(input, ct),
            _ => throw new EmployeeRuleException("This section is read only.")
        };
        audit.Record("Recruitment", input.Id.HasValue ? AuditAction.Update : AuditAction.Create, id,
            "Recruitment record saved.", new { section, companyId = Company });
        return id;
    }, ct);

    private async Task<long> VacancyAsync(RecruitmentInput i, CancellationToken ct)
    {
        var p = await PositionAsync(i.PositionId, ct);
        if (string.IsNullOrWhiteSpace(i.Title) || i.Openings < 1 || i.Openings > 100000 || i.OpeningDate.Year < 1900 || i.ClosingDate < i.OpeningDate)
            throw new EmployeeRuleException("Enter a title, positive openings and valid vacancy dates.");
        if (i.HiringManagerId.HasValue && !await db.Employees.AnyAsync(e => e.Id == i.HiringManagerId && e.CompanyId == Company && e.IsActive && e.DeletedAt == null, ct))
            throw new EmployeeRuleException("Choose an active hiring manager in this company.");
        if (i.Status is not ("DRAFT" or "OPEN" or "CLOSED" or "CANCELLED")) throw new EmployeeRuleException("Select a valid vacancy status.");
        var v = i.Id.HasValue ? await db.Set<JobVacancy>().SingleOrDefaultAsync(v => v.Id == i.Id && v.CompanyId == Company && v.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Vacancy is unavailable.") : new JobVacancy { CompanyId = Company, VacancyCode = await lifecycle.NumberAsync("VACANCY_CODE","VAC",ct,p.PositionCode) };
        if (i.Id.HasValue) Version(v,i.RowVersion); else db.Add(v);
        if (i.Id.HasValue && v.PositionId != p.Id && await db.Set<JobApplication>().AnyAsync(a => a.VacancyId == v.Id && a.DeletedAt == null, ct))
            throw new EmployeeRuleException("This vacancy has applications. Create a new vacancy to hire for another position.");
        v.PositionId=p.Id; v.Title=i.Title.Trim(); v.Description=i.Description; v.Openings=i.Openings; v.OpeningDate=i.OpeningDate; v.ClosingDate=i.ClosingDate;
        v.HiringManagerId=i.HiringManagerId; v.RecruiterUserId=lifecycle.Actor; v.StatusId=await lifecycle.ReferenceAsync("VACANCY_STATUS",i.Status,ct); v.IsActive=i.Status is "DRAFT" or "OPEN";
        Stamp(v,!i.Id.HasValue); await db.SaveChangesAsync(ct); return v.Id;
    }

    private async Task<long> ApplicantAsync(RecruitmentInput i, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(i.FullName) || string.IsNullOrWhiteSpace(i.PersonalEmail) || !i.DataConsent || string.IsNullOrWhiteSpace(i.PrivacyNoticeVersion))
            throw new EmployeeRuleException("Full name, email, PDPA consent and the privacy notice version are required.");
        if (i.DateOfBirth >= EmployeeLifecycleService.Today || i.ExpectedSalary < 0 || i.NoticePeriodDays < 0)
            throw new EmployeeRuleException("Review date of birth, salary and notice period.");
        if (string.Join(", ", new[]{i.Address,i.AddressCity,i.AddressPostcode,i.AddressState,i.AddressCountry}.Where(x=>!string.IsNullOrWhiteSpace(x))).Length > 500)
            throw new EmployeeRuleException("The complete address must be 500 characters or fewer.");
        if (i.Status is not ("NEW" or "SCREENING" or "INTERVIEW" or "OFFER" or "REJECTED" or "WITHDRAWN")) throw new EmployeeRuleException("Select a valid application status.");
        var vacancy = await db.Set<JobVacancy>().SingleOrDefaultAsync(v => v.Id == i.VacancyId && v.CompanyId == Company && v.DeletedAt == null,ct)
            ?? throw new EmployeeRuleException("Select a vacancy in this company.");
        if (!i.Id.HasValue && (!vacancy.IsActive || vacancy.ClosingDate < EmployeeLifecycleService.Today)) throw new EmployeeRuleException("This vacancy is closed.");
        var a = i.Id.HasValue ? await ApplicationAsync(i.Id.Value,ct) : new JobApplication { AppliedCompanyId=Company,ApplicationNo=await lifecycle.NumberAsync("APPLICATION_NO","APP",ct),ApplicationDate=Now };
        if (a.ConvertedEmployeeId.HasValue) throw new EmployeeRuleException("This application has been converted. Maintain its employee profile instead.");
        if (i.Id.HasValue) { Version(a,i.RowVersion); if (a.VacancyId!=vacancy.Id) throw new EmployeeRuleException("An existing application's vacancy cannot be changed."); } else db.Add(a);
        await OptionalReference(i.SourceId,"APPLICATION_SOURCE",ct);
        a.VacancyId=vacancy.Id;a.AppliedPositionId=vacancy.PositionId;a.StatusId=await lifecycle.ReferenceAsync("APPLICATION_STATUS",i.Status,ct);
        a.SourceId=i.SourceId;a.ExpectedSalary=i.ExpectedSalary;a.NoticePeriodDays=i.NoticePeriodDays;Stamp(a,!i.Id.HasValue);await db.SaveChangesAsync(ct);
        var p=await db.Set<ApplicantPersonalDetail>().SingleOrDefaultAsync(p=>p.ApplicationId==a.Id,ct);
        if(p==null){p=new(){ApplicationId=a.Id};db.Add(p);Stamp(p,true);} else Stamp(p,false);
        foreach(var pair in new[]{(i.GenderId,"GENDER"),(i.RaceId,"RACE"),(i.ReligionId,"RELIGION"),(i.NationalityId,"NATIONALITY"),(i.MaritalStatusId,"MARITAL_STATUS"),(i.TaxResidencyId,"TAX_RESIDENCY")}) await OptionalReference(pair.Item1,pair.Item2,ct);
        p.FullName=i.FullName.Trim();p.DateOfBirth=i.DateOfBirth;p.GenderId=i.GenderId;p.RaceId=i.RaceId;p.ReligionId=i.ReligionId;p.NationalityId=i.NationalityId;p.MaritalStatusId=i.MaritalStatusId;
        p.PassportExpiryDate=i.PassportExpiryDate;p.WorkPassType=i.WorkPassType;p.WorkPassExpiryDate=i.WorkPassExpiryDate;
        p.Address=i.Address;p.AddressCity=i.AddressCity;p.AddressPostcode=i.AddressPostcode;p.AddressState=i.AddressState;p.AddressCountry=i.AddressCountry;p.PersonalEmail=i.PersonalEmail;p.MobileNo=i.MobileNo;
        if(!string.IsNullOrWhiteSpace(i.IdentityNumber)){p.EncryptedNricOrPassport=protector.Encrypt(i.IdentityNumber);p.NricOrPassportBlindIndex=protector.BlindIndex(i.IdentityNumber);}
        var statutory=await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s=>s.ApplicationId==a.Id,ct);
        if(statutory==null){statutory=new(){ApplicationId=a.Id};db.Add(statutory);Stamp(statutory,true);}else Stamp(statutory,false);
        if(!string.IsNullOrWhiteSpace(i.EpfNo))statutory.EncryptedEpfNo=protector.Encrypt(i.EpfNo);
        if(!string.IsNullOrWhiteSpace(i.SocsoNo))statutory.EncryptedSocsoNo=protector.Encrypt(i.SocsoNo);
        if(!string.IsNullOrWhiteSpace(i.EisNo))statutory.EncryptedEisNo=protector.Encrypt(i.EisNo);
        if(!string.IsNullOrWhiteSpace(i.IncomeTaxNo))statutory.EncryptedIncomeTaxNo=protector.Encrypt(i.IncomeTaxNo);
        statutory.TaxResidencyId=i.TaxResidencyId;
        var consent=await db.Set<ApplicantDeclaration>().SingleOrDefaultAsync(d=>d.ApplicationId==a.Id,ct);
        if(consent==null){consent=new(){ApplicationId=a.Id};db.Add(consent);Stamp(consent,true);}else Stamp(consent,false);
        consent.DataConsent=i.DataConsent;consent.PrivacyNoticeVersion=i.PrivacyNoticeVersion;consent.SubmittedAt=Now;
        await SaveBackgroundAsync(a.Id,i,ct);
        return a.Id;
    }

    private async Task SaveBackgroundAsync(long id, RecruitmentInput i, CancellationToken ct)
    {
        if(i.Education.Count>30||i.Employment.Count>30||i.References.Count>30)throw new EmployeeRuleException("Use at most 30 entries in each background section.");
        foreach(var row in i.Education.Where(x=>!string.IsNullOrWhiteSpace(x.Institution)))
        {
            await lifecycle.ValidateReferenceAsync(row.EducationLevelId,"EDUCATION_LEVEL",ct);
            if(row.StartYear is <1900 || row.EndYear<row.StartYear || row.EndYear>EmployeeLifecycleService.Today.Year+10)throw new EmployeeRuleException("Review education years.");
            var e=row.Id.HasValue?await db.Set<ApplicantEducation>().SingleOrDefaultAsync(x=>x.Id==row.Id&&x.ApplicationId==id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException("Education entry is unavailable."):new ApplicantEducation{ApplicationId=id};
            if(!row.Id.HasValue)db.Add(e);Stamp(e,!row.Id.HasValue);e.EducationLevelId=row.EducationLevelId;e.Institution=row.Institution!.Trim();e.FieldOfStudy=row.FieldOfStudy;e.GradeOrCgpa=row.GradeOrCgpa;e.StartYear=row.StartYear;e.EndYear=row.EndYear;
        }
        foreach(var row in i.Employment.Where(x=>!string.IsNullOrWhiteSpace(x.CompanyName)))
        {
            if(string.IsNullOrWhiteSpace(row.Position)||row.EndDate<row.StartDate||row.LastSalary<0)throw new EmployeeRuleException("Review employment position, dates and salary.");
            var e=row.Id.HasValue?await db.Set<ApplicantEmploymentHistory>().SingleOrDefaultAsync(x=>x.Id==row.Id&&x.ApplicationId==id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException("Employment entry is unavailable."):new ApplicantEmploymentHistory{ApplicationId=id};
            if(!row.Id.HasValue)db.Add(e);Stamp(e,!row.Id.HasValue);e.CompanyName=row.CompanyName!.Trim();e.Position=row.Position!;e.StartDate=row.StartDate;e.EndDate=row.EndDate;e.LastSalary=row.LastSalary;e.ReasonForLeaving=row.ReasonForLeaving;
        }
        foreach(var row in i.References.Where(x=>!string.IsNullOrWhiteSpace(x.RefereeName)))
        {
            if(!row.ConsentObtained)throw new EmployeeRuleException("Confirm the referee's consent before storing their contact details.");
            var e=row.Id.HasValue?await db.Set<ApplicantReference>().SingleOrDefaultAsync(x=>x.Id==row.Id&&x.ApplicationId==id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException("Reference is unavailable."):new ApplicantReference{ApplicationId=id};
            if(!row.Id.HasValue)db.Add(e);Stamp(e,!row.Id.HasValue);e.RefereeName=row.RefereeName!.Trim();e.Relationship=row.Relationship;e.ContactNo=row.ContactNo;e.Email=row.Email;e.CompanyName=row.CompanyName;e.ConsentObtained=row.ConsentObtained;
        }
    }

    private async Task<long> InterviewAsync(RecruitmentInput i, CancellationToken ct)
    {
        var a=await ApplicationAsync(i.ApplicationId,ct);
        if(a.ConvertedEmployeeId.HasValue)throw new EmployeeRuleException("The application has already been converted.");
        if(i.RoundNo<1||i.ScheduledEnd<=i.ScheduledStart)throw new EmployeeRuleException("Enter a positive round and an end time after the start.");
        if(i.Status is not ("SCHEDULED" or "COMPLETED" or "CANCELLED" or "RESCHEDULED"))throw new EmployeeRuleException("Select a valid interview status.");
        await OptionalReference(i.InterviewTypeId,"INTERVIEW_TYPE",ct);await OptionalReference(i.OutcomeId,"INTERVIEW_OUTCOME",ct);
        var e=i.Id.HasValue?await db.Set<ApplicationInterview>().SingleOrDefaultAsync(x=>x.Id==i.Id&&x.ApplicationId==a.Id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException("Interview is unavailable."):new ApplicationInterview{ApplicationId=a.Id};
        if(i.Id.HasValue)Version(e,i.RowVersion);else db.Add(e);
        e.RoundNo=i.RoundNo;e.ScheduledStart=i.ScheduledStart;e.ScheduledEnd=i.ScheduledEnd;e.InterviewTypeId=i.InterviewTypeId;e.StatusId=await lifecycle.ReferenceAsync("INTERVIEW_STATUS",i.Status,ct);e.OutcomeId=i.OutcomeId;e.Location=i.Location;e.MeetingUrl=i.MeetingUrl;Stamp(e,!i.Id.HasValue);
        Stamp(a,false);await db.SaveChangesAsync(ct);return e.Id;
    }

    private async Task<long> OfferAsync(RecruitmentInput i, CancellationToken ct)
    {
        var a=await ApplicationAsync(i.ApplicationId,ct);var p=await PositionAsync(i.PositionId,ct);
        if(a.ConvertedEmployeeId.HasValue)throw new EmployeeRuleException("The application has already been converted.");
        if(i.BasicSalary<0||i.BasicSalary>999999999999m||i.OfferDate.Year<1900||i.ExpiryDate<i.OfferDate||!i.ProposedStartDate.HasValue||i.ProposedStartDate<i.OfferDate)
            throw new EmployeeRuleException("Enter valid offer dates, a start date and a non-negative salary.");
        if(i.Status is not ("DRAFT" or "SENT" or "ACCEPTED" or "REJECTED" or "EXPIRED"))throw new EmployeeRuleException("Select a valid offer status.");
        var o=i.Id.HasValue?await db.Set<JobOffer>().SingleOrDefaultAsync(x=>x.Id==i.Id&&x.ApplicationId==a.Id&&x.DeletedAt==null,ct)??throw new EmployeeRuleException("Offer is unavailable."):new JobOffer{ApplicationId=a.Id,OfferNo=await lifecycle.NumberAsync("OFFER_NO","OFF",ct)};
        if(i.Id.HasValue)Version(o,i.RowVersion);else db.Add(o);
        if(o.AcceptedAt.HasValue)throw new EmployeeRuleException("Accepted offers are fixed. Convert this offer or record a new hiring process.");
        if(i.Status=="ACCEPTED"&&(i.ExpiryDate<EmployeeLifecycleService.Today||await db.Set<JobOffer>().AnyAsync(x=>x.ApplicationId==a.Id&&x.Id!=o.Id&&x.AcceptedAt!=null&&x.DeletedAt==null,ct)))
            throw new EmployeeRuleException("An expired offer or an application with an accepted offer cannot be accepted again.");
        o.PositionId=p.Id;o.OfferDate=i.OfferDate;o.ProposedStartDate=i.ProposedStartDate;o.BasicSalary=i.BasicSalary;o.ExpiryDate=i.ExpiryDate;
        o.StatusId=await lifecycle.ReferenceAsync("OFFER_STATUS",i.Status,ct);o.AcceptedAt=i.Status=="ACCEPTED"?Now:null;o.RejectedAt=i.Status=="REJECTED"?Now:null;
        Stamp(o,!i.Id.HasValue);Stamp(a,false);a.StatusId=await lifecycle.ReferenceAsync("APPLICATION_STATUS","OFFER",ct);await db.SaveChangesAsync(ct);return o.Id;
    }

    public Task<(long EmployeeId,string? Warning)> ConvertAsync(RecruitmentInput i,CancellationToken ct)=>lifecycle.TransactionAsync(async()=>
    {
        var o=await db.Set<JobOffer>().SingleOrDefaultAsync(o=>o.Id==i.Id&&o.DeletedAt==null,ct)??throw new EmployeeRuleException("Offer is unavailable.");
        var a=await ApplicationAsync(o.ApplicationId,ct);Version(o,i.RowVersion);
        if(a.ConvertedEmployeeId.HasValue)throw new EmployeeRuleException("This application is already converted.");
        var accepted=await lifecycle.ReferenceAsync("OFFER_STATUS","ACCEPTED",ct);
        if(o.StatusId!=accepted||o.AcceptedAt==null||o.ProposedStartDate==null)throw new EmployeeRuleException("Only an accepted offer with a start date can be converted.");
        var p=await lifecycle.ValidateAssignmentAsync(null,new(i.BranchId,o.PositionId,i.SuperiorId),true,ct);
        await lifecycle.ValidateReferenceAsync(i.EmploymentTypeId,"EMPLOYMENT_TYPE",ct);
        if(i.ProbationMonths is <0 or >24)throw new EmployeeRuleException("Probation must be between 0 and 24 months.");
        var personal=await db.Set<ApplicantPersonalDetail>().SingleOrDefaultAsync(p=>p.ApplicationId==a.Id&&p.DeletedAt==null,ct)??throw new EmployeeRuleException("Complete the applicant's personal information first.");
        if(!await db.Set<ApplicantDeclaration>().AnyAsync(d=>d.ApplicationId==a.Id&&d.DataConsent&&d.DeletedAt==null,ct))throw new EmployeeRuleException("Record the applicant's PDPA consent first.");
        var duplicate=personal.NricOrPassportBlindIndex!=null&&await db.EmployeePersonalProfiles.AnyAsync(p=>p.NricOrPassportBlindIndex==personal.NricOrPassportBlindIndex&&p.DeletedAt==null,ct);
        if(duplicate&&!i.AcknowledgeDuplicate)throw new EmployeeRuleException("This identity matches an existing employee, possibly a rehire. Confirm the duplicate-identity warning to continue.");
        var runtime=await parameters.GetRuntimeValuesAsync(ct);
        var e=new Employee{CompanyId=Company,EmployeeNo=await lifecycle.EmployeeNumberAsync(ct),FullName=personal.FullName,BranchId=i.BranchId,DepartmentId=p.DepartmentId,PositionId=p.Id,JobGradeId=p.JobGradeId,
            SuperiorId=i.SuperiorId,EmploymentTypeId=i.EmploymentTypeId,DateOfJoining=o.ProposedStartDate.Value,ProbationEndDate=o.ProposedStartDate.Value.AddMonths(i.ProbationMonths),
            StatusId=await lifecycle.ReferenceAsync("EMPLOYMENT_STATUS",i.ProbationMonths==0?"CONFIRMED":"PROBATION",ct),ConfirmationDate=i.ProbationMonths==0?o.ProposedStartDate:null,IsActive=true,CreatedAt=Now,CreatedBy=lifecycle.Actor};
        var warning=await lifecycle.HeadcountWarningAsync(p.Id,null,ct);
        db.Add(e);await db.SaveChangesAsync(ct);lifecycle.OpenAssignment(e,e.DateOfJoining,null,"Accepted offer conversion");
        db.Add(new EmployeeSalaryHistory{EmployeeId=e.Id,EffectiveFrom=e.DateOfJoining,BasicSalary=o.BasicSalary,SalaryTypeId=await lifecycle.ReferenceAsync("SALARY_TYPE","MONTHLY",ct),CurrencyCode=runtime.DefaultCurrency,CreatedAt=Now,CreatedBy=lifecycle.Actor});
        db.EmployeePersonalProfiles.Add(new EmployeePersonalProfile{EmployeeId=e.Id,EncryptedNricOrPassport=personal.EncryptedNricOrPassport,NricOrPassportBlindIndex=personal.NricOrPassportBlindIndex,
            PassportExpiryDate=personal.PassportExpiryDate,WorkPassType=personal.WorkPassType,WorkPassExpiryDate=personal.WorkPassExpiryDate,DateOfBirth=personal.DateOfBirth,GenderId=personal.GenderId,RaceId=personal.RaceId,ReligionId=personal.ReligionId,NationalityId=personal.NationalityId,MaritalStatusId=personal.MaritalStatusId,CreatedAt=Now,CreatedBy=lifecycle.Actor});
        db.EmployeeContactDetails.Add(new EmployeeContactDetail{EmployeeId=e.Id,PersonalEmail=personal.PersonalEmail,MobileNumber=personal.MobileNo,
            CurrentAddress=string.Join(", ",new[]{personal.Address,personal.AddressCity,personal.AddressPostcode,personal.AddressState,personal.AddressCountry}.Where(x=>!string.IsNullOrWhiteSpace(x))),CreatedAt=Now,CreatedBy=lifecycle.Actor});
        var st=await db.Set<ApplicantStatutoryInfo>().SingleOrDefaultAsync(s=>s.ApplicationId==a.Id&&s.DeletedAt==null,ct);
        if(st!=null)db.EmployeeStatutoryProfiles.Add(new EmployeeStatutoryProfile{EmployeeId=e.Id,EncryptedEpfNumber=st.EncryptedEpfNo,EncryptedSocsoNumber=st.EncryptedSocsoNo,EncryptedEisNumber=st.EncryptedEisNo,EncryptedIncomeTaxNumber=st.EncryptedIncomeTaxNo,TaxResidencyId=st.TaxResidencyId,CreatedAt=Now,CreatedBy=lifecycle.Actor});
        foreach(var row in await db.Set<ApplicantEducation>().Where(x=>x.ApplicationId==a.Id&&x.DeletedAt==null).ToListAsync(ct))
            db.Add(new EmployeeEducation{EmployeeId=e.Id,SourceApplicantEducationId=row.Id,EducationLevelId=row.EducationLevelId,Institution=row.Institution,FieldOfStudy=row.FieldOfStudy,GradeOrCgpa=row.GradeOrCgpa,StartYear=row.StartYear,EndYear=row.EndYear,CreatedAt=Now,CreatedBy=lifecycle.Actor});
        foreach(var row in await db.Set<ApplicantEmploymentHistory>().Where(x=>x.ApplicationId==a.Id&&x.DeletedAt==null).ToListAsync(ct))
            db.Add(new EmployeeEmploymentHistory{EmployeeId=e.Id,SourceApplicantEmploymentHistoryId=row.Id,CompanyName=row.CompanyName,Position=row.Position,StartDate=row.StartDate,EndDate=row.EndDate,LastSalary=row.LastSalary,ReasonForLeaving=row.ReasonForLeaving,CreatedAt=Now,CreatedBy=lifecycle.Actor});
        var onboarding=await db.Set<OnboardingCase>().Where(x=>x.ApplicationId==a.Id&&x.DeletedAt==null).ToListAsync(ct);
        if(onboarding.Count>1)throw new EmployeeRuleException("Multiple onboarding cases exist. Reconcile them before conversion.");
        var ob=onboarding.SingleOrDefault();
        if(ob==null){ob=new OnboardingCase{ApplicationId=a.Id,OnboardingNo=await lifecycle.NumberAsync("ONBOARDING_NO","ONB",ct),AssignedHrUserId=lifecycle.Actor!.Value,StatusId=await lifecycle.ReferenceAsync("ONBOARDING_STATUS","IN_PROGRESS",ct)};db.Add(ob);Stamp(ob,true);}else Stamp(ob,false);
        if(ob.EmployeeId.HasValue)throw new EmployeeRuleException("Onboarding is already linked to an employee.");
        ob.EmployeeId=e.Id;ob.StartDate=e.DateOfJoining;
        a.ConvertedEmployeeId=e.Id;a.ConvertedAt=Now;a.StatusId=await lifecycle.ReferenceAsync("APPLICATION_STATUS","HIRED",ct);Stamp(a,false);Stamp(o,false);
        audit.Record("JobApplication",AuditAction.Update,a.Id,"Accepted offer converted to employee and onboarding linked.",new{employeeId=e.Id,offerId=o.Id,companyId=Company,duplicateIdentityAcknowledged=duplicate});
        return(e.Id,warning);
    },ct);
}
