namespace HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

public class SocsoCalculator
{
    public StatutoryResult Calculate(decimal monthlyWage)
    {
        if (monthlyWage <= 0)
            return new StatutoryResult();

        decimal contributionWage =
            Math.Min(monthlyWage, 6000m);

        return new StatutoryResult
        {
            Employee = Math.Round(
                contributionWage * 0.005m, 2),

            Employer = Math.Round(
                contributionWage * 0.0175m, 2)
        };
    }
}