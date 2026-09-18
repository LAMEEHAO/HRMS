namespace HQHRMS.Pages.HrPayroll.Payroll.StatutoryPayments;

public class PcbCalculator
{
    public decimal Calculate(
        decimal monthlyGross,
        decimal employeeEpf)
    {
        if (monthlyGross <= 0)
            return 0m;

        decimal annualGross =
            monthlyGross * 12m;

        decimal annualEpf =
            Math.Min(employeeEpf * 12m, 6000m);

        decimal annualRelief = 9000m;

        decimal taxableIncome =
            Math.Max(
                0m,
                annualGross
                - annualEpf
                - annualRelief);

        decimal annualTax =
            CalculateResidentIncomeTax(taxableIncome);

        decimal monthlyPcb =
            annualTax / 12m;

        monthlyPcb =
            Math.Round(
                monthlyPcb / 0.05m,
                MidpointRounding.AwayFromZero)
            * 0.05m;

        if (monthlyPcb < 10m)
            return 0m;

        return monthlyPcb;
    }

    private decimal CalculateResidentIncomeTax(
        decimal taxableIncome)
    {
        if (taxableIncome <= 5000m)
            return 0m;

        if (taxableIncome <= 20000m)
            return (taxableIncome - 5000m) * 0.01m;

        if (taxableIncome <= 35000m)
            return 150m +
                   (taxableIncome - 20000m) * 0.03m;

        if (taxableIncome <= 50000m)
            return 600m +
                   (taxableIncome - 35000m) * 0.06m;

        if (taxableIncome <= 70000m)
            return 1500m +
                   (taxableIncome - 50000m) * 0.11m;

        if (taxableIncome <= 100000m)
            return 3700m +
                   (taxableIncome - 70000m) * 0.19m;

        if (taxableIncome <= 400000m)
            return 9400m +
                   (taxableIncome - 100000m) * 0.25m;

        if (taxableIncome <= 600000m)
            return 84400m +
                   (taxableIncome - 400000m) * 0.26m;

        if (taxableIncome <= 2_000_000m)
            return 136400m +
                   (taxableIncome - 600000m) * 0.28m;

        return 528400m +
               (taxableIncome - 2_000_000m) * 0.30m;
    }
}