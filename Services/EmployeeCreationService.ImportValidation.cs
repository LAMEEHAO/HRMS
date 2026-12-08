using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class EmployeeCreationService
{
    // Read-only validation shares the same rules as the actual employee creation.
    internal async Task ValidateForImportAsync(EmployeeCreationInput input, CancellationToken ct)
    {
        foreach (var part in new object[] { input.Employment, input.Personal, input.Contact, input.Statutory, input.Bank })
        {
            var errors = new List<ValidationResult>();
            if (!Validator.TryValidateObject(part, new ValidationContext(part), errors, true))
                throw new EmployeeRuleException(string.Join(" ", errors.Select(e => e.ErrorMessage)));
        }
        var today = await lifecycle.TodayAsync(ct);
        var plan = ValidateStatic(input, new(Source: "EMPLOYEE_EXCEL_IMPORT"), today);
        await ValidateEmploymentAsync(input, today, ct);
        await lifecycle.ReferenceAsync("SALARY_TYPE", "MONTHLY", ct);
        await lifecycle.EmployeeNumberPrefixAsync(ct);
        var icBlindIndex = plan.Identity != null ? protector.BlindIndex(plan.Identity) : null;
        var passportBlindIndex = plan.Passport != null ? protector.BlindIndex(plan.Passport) : null;
        if (await db.EmployeePersonalProfiles.AsNoTracking().AnyAsync(p => p.DeletedAt == null && (
            (icBlindIndex != null && (p.NricOrPassportBlindIndex == icBlindIndex || p.PassportNoBlindIndex == icBlindIndex))
            || (passportBlindIndex != null && (p.PassportNoBlindIndex == passportBlindIndex || p.NricOrPassportBlindIndex == passportBlindIndex))
        ), ct))
            throw new EmployeeRuleException(Loc.T("Identity matches an existing employee. Review it individually; imports cannot acknowledge duplicate identities."));
        if (input.Statutory.TaxResidencyId.HasValue)
            await lifecycle.ValidateReferenceAsync(input.Statutory.TaxResidencyId, "TAX_RESIDENCY", ct);
        if (plan.BankDigits != null) await lifecycle.ValidateReferenceAsync(input.Bank.BankId, "BANK", ct);
        var login = ValidateLogin(input.LoginAccount);
        if (login != null)
        {
            await userGroups.RequireGrantableAsync(login.UserGroupId, ct);
            await EnsureLoginEmailFreeAsync(login.Email, ct);
        }
    }

    private async Task<(ReferenceValue Status, Position Position, DateOnly Joined, DateOnly? ProbationEnd, DateOnly? Confirmation)>
        ValidateEmploymentAsync(EmployeeCreationInput input, DateOnly today, CancellationToken ct, bool allowReplaceCompanyLeader = false)
    {
        var employment = input.Employment;
        var personal = input.Personal;
        var status = await lifecycle.ValidateReferenceAsync(employment.StatusId, "EMPLOYMENT_STATUS", ct);
        if (status.ValueCode is not ("PROBATION" or "CONFIRMED"))
            throw new EmployeeRuleException(Loc.T("Choose Probation or Confirmed for a new employee."));
        await lifecycle.ValidateReferenceAsync(employment.EmploymentTypeId, "EMPLOYMENT_TYPE", ct);
        var joined = employment.DateOfJoining!.Value;
        DateOnly? probationEnd = null, confirmation = null;
        if (status.ValueCode == "PROBATION")
        {
            if (!employment.ProbationEndDate.HasValue || employment.ProbationEndDate < joined)
                throw new EmployeeRuleException(Loc.T("Enter a probation end date on or after the hire date."));
            probationEnd = employment.ProbationEndDate;
        }
        else
        {
            if (!employment.ConfirmationDate.HasValue)
                throw new EmployeeRuleException(Loc.T("Enter the confirmation date for confirmed employment."));
            var maxConfirmationDate = joined > today ? joined : today;
            if (employment.ConfirmationDate < joined || employment.ConfirmationDate > maxConfirmationDate)
                throw new EmployeeRuleException(Loc.T("Confirmation date must be between hire date and today."));
            confirmation = employment.ConfirmationDate;
        }

        var position = await lifecycle.ValidateAssignmentAsync(null, new(employment.BranchId, employment.PositionId, employment.SuperiorId), true, ct, allowReplaceCompanyLeader);
        foreach (var (id, type) in new[] { (personal.GenderId, "GENDER"), (personal.RaceId, "RACE"), (personal.ReligionId, "RELIGION"),
                     (personal.NationalityId, "NATIONALITY"), (personal.MaritalStatusId, "MARITAL_STATUS") })
            if (id.HasValue) await lifecycle.ValidateReferenceAsync(id, type, ct);
        return (status, position, joined, probationEnd, confirmation);
    }
}
