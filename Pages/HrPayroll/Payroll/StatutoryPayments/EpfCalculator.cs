using HQHRMS.Models;

namespace HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

public class EpfCalculator
{
    public StatutoryResult Calculate(
        decimal monthlyWage,
        bool isMalaysianOrPr,
        bool ageUnder60,
        PayrollSetup settings)
    {
        if (monthlyWage <= 0)
            return new StatutoryResult();

        // -----------------------------------------------------
        // Read EPF settings from PayrollSetup
        // -----------------------------------------------------

        decimal employeeRate =
            settings.EpfEmployeeRate;

        decimal employerRate;

        // -----------------------------------------------------
        // Malaysian / PR and below age 60
        // -----------------------------------------------------

        if (isMalaysianOrPr && ageUnder60)
        {
            employerRate =
                monthlyWage <= settings.EpfEmployerRateThreshold
                    ? settings.EpfEmployerRateBelowThreshold
                    : settings.EpfEmployerRateAboveThreshold;
        }
        else
        {
            // Current fallback for employees outside the
            // Malaysian/PR under-60 category.
            employerRate =
                settings.EpfEmployerRateAboveThreshold;
        }

        // -----------------------------------------------------
        // EPF calculation
        //
        // For wages at or below the configured percentage
        // threshold, this simplified implementation uses
        // the configured rates.
        //
        // Above the threshold, percentage calculation is used.
        // -----------------------------------------------------

        decimal employeeContribution =
            Math.Ceiling(
                monthlyWage * employeeRate);

        decimal employerContribution =
            Math.Ceiling(
                monthlyWage * employerRate);

        return new StatutoryResult
        {
            Employee =
                employeeContribution,

            Employer =
                employerContribution
        };
    }
}