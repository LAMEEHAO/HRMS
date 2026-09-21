using HQHRMS.Models;

namespace HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

public class EisCalculator
{
    public StatutoryResult Calculate(
        decimal monthlyWage,
        PayrollSetup settings)
    {
        if (monthlyWage <= 0)
            return new StatutoryResult();

        // -----------------------------------------------------
        // Apply EIS wage ceiling from PayrollSetup
        // -----------------------------------------------------

        decimal contributionWage =
            Math.Min(
                monthlyWage,
                settings.EisWageCeiling);


        // -----------------------------------------------------
        // Calculate employee EIS contribution
        // -----------------------------------------------------

        decimal employeeContribution =
            Math.Round(
                contributionWage *
                settings.EisEmployeeRate,
                2,
                MidpointRounding.AwayFromZero);


        // -----------------------------------------------------
        // Calculate employer EIS contribution
        // -----------------------------------------------------

        decimal employerContribution =
            Math.Round(
                contributionWage *
                settings.EisEmployerRate,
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