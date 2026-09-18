namespace HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

public class EpfCalculator
{
    public StatutoryResult Calculate(
        decimal monthlyWage,
        bool isMalaysianOrPr,
        bool ageUnder60 = true)
    {
        if (monthlyWage <= 0)
            return new StatutoryResult();

        /*
         * EPF contribution rules:
         *
         * Wages <= RM20,000:
         * Use the applicable KWSP Third Schedule contribution table.
         *
         * Wages > RM20,000:
         * Percentage calculation is used.
         */

        if (monthlyWage > 20_000m)
        {
            return CalculateAboveTwentyThousand(
                monthlyWage,
                isMalaysianOrPr,
                ageUnder60);
        }

        return CalculateUsingThirdSchedule(
            monthlyWage,
            isMalaysianOrPr,
            ageUnder60);
    }

    private StatutoryResult CalculateAboveTwentyThousand(
        decimal monthlyWage,
        bool isMalaysianOrPr,
        bool ageUnder60)
    {
        decimal employeeRate;
        decimal employerRate;

        if (isMalaysianOrPr && ageUnder60)
        {
            employeeRate = 0.11m;

            employerRate = monthlyWage <= 5_000m
                ? 0.13m
                : 0.12m;
        }
        else
        {
            employeeRate = 0.11m;
            employerRate = 0.12m;
        }

        return new StatutoryResult
        {
            Employee = Math.Ceiling(monthlyWage * employeeRate),
            Employer = Math.Ceiling(monthlyWage * employerRate)
        };
    }

    private StatutoryResult CalculateUsingThirdSchedule(
        decimal monthlyWage,
        bool isMalaysianOrPr,
        bool ageUnder60)
    {
        /*
         * TEMPORARY DEVELOPMENT IMPLEMENTATION
         *
         * This must eventually be populated with the official
         * KWSP Third Schedule table applicable to the payroll date.
         *
         * Do not allow HR users to edit these values.
         */

        decimal employeeRate = 0.11m;
        decimal employerRate;

        if (isMalaysianOrPr && ageUnder60)
        {
            employerRate = monthlyWage <= 5_000m
                ? 0.13m
                : 0.12m;
        }
        else
        {
            employerRate = 0.12m;
        }

        return new StatutoryResult
        {
            Employee = Math.Ceiling(monthlyWage * employeeRate),
            Employer = Math.Ceiling(monthlyWage * employerRate)
        };
    }
}