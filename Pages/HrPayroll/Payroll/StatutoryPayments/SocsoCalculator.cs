using HQHRMS.Models;

namespace HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

public class SocsoCalculator
{
    public StatutoryResult Calculate(
        decimal monthlyWage,
        PayrollSetup settings)
    {
        if (monthlyWage <= 0)
            return new StatutoryResult();

        // -----------------------------------------------------
        // Apply SOCSO wage ceiling from PayrollSetup
        // -----------------------------------------------------

        decimal contributionWage =
            Math.Min(
                monthlyWage,
                settings.SocsoWageCeiling);


        // -----------------------------------------------------
        // Read contribution rates from PayrollSetup
        // -----------------------------------------------------

        decimal employeeContribution =
            Math.Round(
                contributionWage *
                settings.SocsoEmployeeRate,
                2,
                MidpointRounding.AwayFromZero);


        decimal employerContribution =
            Math.Round(
                contributionWage *
                settings.SocsoEmployerRate,
                2,
                MidpointRounding.AwayFromZero);


        return new StatutoryResult
        {
            Employee =
                employeeContribution,

            Employer =
                employerContribution
        };
    }
}