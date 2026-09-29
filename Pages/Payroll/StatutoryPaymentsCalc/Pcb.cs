using HrmsLogin.Models;

namespace HrmsLogin.Pages.Payroll.StatutoryPayments;

public class PcbCalculator
{
    public decimal Calculate(decimal monthlyGross, decimal employeeEpf, PayrollSetup setup)
    {
        if (monthlyGross <= 0)
            return 0m;

        decimal annualGross = monthlyGross * 12m;

        decimal annualEpf = Math.Min(employeeEpf * 12m, setup.PcbEpfReliefLimit);

        decimal annualRelief = setup.PcbIndividualRelief;

        decimal taxableIncome = Math.Max(0m, annualGross - annualEpf - annualRelief);

        decimal annualTax = CalculateIncomeTax(taxableIncome, setup.PcbTaxBrackets);

        decimal monthlyPcb = annualTax / 12m;

        decimal roundingUnit = setup.PcbRoundingUnit;

        if (roundingUnit > 0)
        {
            monthlyPcb =
                Math.Round(monthlyPcb / roundingUnit, MidpointRounding.AwayFromZero) * roundingUnit;
        }

        if (monthlyPcb < setup.PcbMinimumAmount)
            return 0m;

        monthlyPcb *= setup.PcbMultiplier;

        return Math.Round(monthlyPcb, 2, MidpointRounding.AwayFromZero);
    }

    private decimal CalculateIncomeTax(decimal taxableIncome, ICollection<PcbTaxBracket> brackets)
    {
        if (taxableIncome <= 0 || brackets.Count == 0)
            return 0m;

        decimal tax = 0m;

        foreach (var bracket in brackets.Where(x => x.IsActive).OrderBy(x => x.BracketOrder))
        {
            if (taxableIncome <= bracket.LowerLimit)
                continue;

            decimal taxableInBracket =
                Math.Min(taxableIncome, bracket.UpperLimit) - bracket.LowerLimit;

            if (taxableInBracket <= 0)
                continue;

            tax += taxableInBracket * bracket.TaxRate;

            if (taxableIncome <= bracket.UpperLimit)
                break;
        }

        return Math.Max(0m, tax);
    }
}
