using HrmsLogin.Models;

namespace HrmsLogin.Pages.Payroll.StatutoryPayments;

public class EpfCalculator
{
    public StatutoryResult Calculate(
        decimal monthlyWage,
        bool isMalaysianOrPr,
        bool ageUnder60,
        PayrollSetup settings,
        EmployeeEpfSetting? employee = null
    )
    {
        // Exempt employees (per-employee setting) contribute nothing.
        if (monthlyWage <= 0 || employee?.IsExempt == true)
            return new StatutoryResult();

        // Per-employee override wins over the company rate.
        decimal employeeRate = employee?.EmployeeRateOverride ?? settings.EpfEmployeeRate;

        decimal employerRate;

        if (isMalaysianOrPr && ageUnder60)
        {
            employerRate =
                monthlyWage <= settings.EpfEmployerRateThreshold
                    ? settings.EpfEmployerRateBelowThreshold
                    : settings.EpfEmployerRateAboveThreshold;
        }
        else
        {
            // Fallback for employees outside the Malaysian/PR under-60 category.
            employerRate = settings.EpfEmployerRateAboveThreshold;
        }

        if (employee?.EmployerRateOverride is decimal employerOverride)
            employerRate = employerOverride;

        decimal employeeContribution = Math.Ceiling(monthlyWage * employeeRate);
        decimal employerContribution = Math.Ceiling(monthlyWage * employerRate);

        return new StatutoryResult
        {
            Employee = employeeContribution,
            Employer = employerContribution,
        };
    }
}
