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

        // Employee rate: the age-60+ rate when 60 and above, otherwise the standard rate.
        // A per-employee override wins over both.
        decimal employeeRate = ageUnder60
            ? settings.EpfEmployeeRate
            : settings.EpfEmployeeRateAge60Plus;
        if (employee?.EmployeeRateOverride is decimal employeeOverride)
            employeeRate = employeeOverride;

        decimal employerRate;
        if (!ageUnder60)
        {
            // 60 and above: its own employer rate (no wage threshold).
            employerRate = settings.EpfEmployerRateAge60Plus;
        }
        else if (isMalaysianOrPr)
        {
            employerRate =
                monthlyWage <= settings.EpfEmployerRateThreshold
                    ? settings.EpfEmployerRateBelowThreshold
                    : settings.EpfEmployerRateAboveThreshold;
        }
        else
        {
            // Foreign and under 60: unchanged fallback.
            employerRate = settings.EpfEmployerRateAboveThreshold;
        }

        if (employee?.EmployerRateOverride is decimal employerOverride)
            employerRate = employerOverride;

        return new StatutoryResult
        {
            Employee = Math.Ceiling(monthlyWage * employeeRate),
            Employer = Math.Ceiling(monthlyWage * employerRate),
        };
    }
}
