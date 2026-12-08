namespace HrmsLogin.Pages.Payroll.StatutoryPayments;

public sealed record PcbBracketRow(
    decimal Lower,
    decimal Upper,
    decimal Rate,
    decimal BaseTaxCategory1And3,
    decimal BaseTaxCategory2
);

public sealed class PcbInput
{
    public int Month { get; init; } // 1..12 (n = 12 - Month)
    public bool IsResident { get; init; } = true;
    public int Category { get; init; } = 1; // 1, 2 or 3
    public int QualifyingChildren { get; init; } // C
    public bool IsDisabled { get; init; }
    public bool IsSpouseDisabled { get; init; }

    public decimal GrossNormal { get; init; } // Y1 (taxable normal remuneration)
    public decimal EpfNormal { get; init; } // K1
    public decimal GrossAdditional { get; init; } // Yt
    public decimal EpfAdditional { get; init; } // Kt

    public decimal AccGross { get; init; } // sum of Y before this month
    public decimal AccEpf { get; init; } // sum of K before this month
    public decimal AccReliefs { get; init; } // sum of LP
    public decimal AccMtd { get; init; } // X
    public decimal AccZakat { get; init; } // Z
    public decimal ReliefsCurrent { get; init; } // LP1
    public decimal ZakatCurrent { get; init; }

    public decimal IndividualRelief { get; init; } = 9000m; // D
    public decimal SpouseRelief { get; init; } = 4000m; // S
    public decimal DisabledIndividualRelief { get; init; } = 7000m;
    public decimal DisabledSpouseRelief { get; init; } = 6000m;
    public decimal ChildRelief { get; init; } = 2000m;
    public decimal EpfLimit { get; init; } = 4000m;
    public decimal MinimumAmount { get; init; } = PcbCalculator.MinimumMtd;
    public decimal RoundingUnit { get; init; } = 0.05m;

    public IReadOnlyList<PcbBracketRow> Brackets { get; init; } = Array.Empty<PcbBracketRow>();
}

public sealed class PcbResult
{
    public int RemainingMonths { get; set; }
    public decimal CompulsoryReliefs { get; set; }
    public decimal K1Used { get; set; }
    public decimal KtUsed { get; set; }
    public decimal ChargeableIncome { get; set; }
    public decimal BandLower { get; set; }
    public decimal Rate { get; set; }
    public decimal BaseTax { get; set; }
    public decimal AnnualTax { get; set; }
    public decimal NormalMtd { get; set; }
    public decimal NetNormalMtd { get; set; }
    public decimal AdditionalMtd { get; set; }
    public decimal TotalMtd { get; set; }
}

/// <summary>
/// LHDN "Specification for Monthly Tax Deduction (MTD) Computerized Calculation" 2026,
/// resident employee (normal and additional remuneration) and non-resident employee.
/// </summary>
public class PcbCalculator
{
    public const decimal MinimumMtd = 10m;
    public const decimal NonResidentRate = 0.30m;

    // "Calculations are limited to two decimal points and omit the subsequent figures."
    public static decimal Trunc2(decimal v) => Math.Truncate(v * 100m) / 100m;

    // 1-4 cents round up to 5, 6-9 cents round up to 10.
    public static decimal RoundUp5(decimal v)
    {
        var cents = (long)(Trunc2(v) * 100m);
        var rest = cents % 5;
        if (rest != 0)
            cents += 5 - rest;
        return cents / 100m;
    }

    public PcbResult Calculate(PcbInput i)
    {
        var roundingUnit = i.RoundingUnit > 0m ? i.RoundingUnit : 0.05m;
        decimal Deduction(decimal amount) => amount < i.MinimumAmount
            ? 0m
            : Math.Ceiling(amount / roundingUnit) * roundingUnit;

        var n = Math.Clamp(12 - i.Month, 0, 11);
        var result = new PcbResult { RemainingMonths = n };

        if (!i.IsResident)
        {
            var mtd = Trunc2((i.GrossNormal + i.GrossAdditional) * NonResidentRate);
            result.NormalMtd =
                result.NetNormalMtd =
                result.TotalMtd =
                    Deduction(mtd);
            result.Rate = NonResidentRate;
            return result;
        }

        if (i.Brackets.Count == 0)
            throw new InvalidOperationException("No PCB tax brackets were supplied.");

        // EPF relief: K + K1 + K2 + Kt may not exceed the yearly limit.
        var cap = Math.Max(0m, i.EpfLimit);
        var k = Math.Min(Math.Max(0m, i.AccEpf), cap);
        var k1 = Math.Min(Math.Max(0m, i.EpfNormal), Math.Max(0m, cap - k));
        var kt = Math.Min(Math.Max(0m, i.EpfAdditional), Math.Max(0m, cap - k - k1));
        result.K1Used = k1;
        result.KtUsed = kt;

        // D, S, DU, SU, QC
        var category = i.Category is 2 or 3 ? i.Category : 1;
        var compulsory =
            i.IndividualRelief
            + (category == 2 ? i.SpouseRelief : 0m)
            + (i.IsDisabled ? i.DisabledIndividualRelief : 0m)
            + (category == 2 && i.IsSpouseDisabled ? i.DisabledSpouseRelief : 0m)
            + (category == 1 ? 0 : Math.Max(0, i.QualifyingChildren)) * i.ChildRelief;
        result.CompulsoryReliefs = compulsory;

        // P = [sum(Y-K) + (Y1-K1) + (Y2-K2)n + (Yt-Kt)] - [D+S+DU+SU+QC + (sum LP + LP1)]
        decimal Chargeable(decimal ktUsed, decimal ytUsed)
        {
            var k2 = n > 0 ? Math.Min(Trunc2(Math.Max(0m, cap - (k + k1 + ktUsed)) / n), k1) : 0m;

            var gross =
                (i.AccGross - k)
                + (i.GrossNormal - k1)
                + (i.GrossNormal - k2) * n // Y2 = Y1
                + (ytUsed - ktUsed);

            return Trunc2(gross - (compulsory + i.AccReliefs + i.ReliefsCurrent));
        }

        // (P - M) R + B for the band P falls in (Table 1). Not above RM5,000 = no tax.
        decimal TaxOf(decimal p, out PcbBracketRow? band)
        {
            band = null;
            if (p <= 0m)
                return 0m;
            band = i.Brackets.FirstOrDefault(b => p > b.Lower && p <= b.Upper);
            if (band == null)
                return 0m;
            var b0 = category == 2 ? band.BaseTaxCategory2 : band.BaseTaxCategory1And3;
            return Math.Max(0m, (p - band.Lower) * band.Rate + b0); // B is negative in the first bands
        }

        // Step C: normal remuneration only.
        var pNormal = Chargeable(0m, 0m);
        var taxNormal = TaxOf(pNormal, out var bandNormal);
        var stepC = Trunc2(Math.Max(0m, taxNormal - (i.AccZakat + i.AccMtd)) / (n + 1));

        result.NormalMtd = Deduction(stepC);
        result.NetNormalMtd = result.NormalMtd - i.ZakatCurrent; // may be negative; it offsets additional MTD

        result.ChargeableIncome = pNormal;
        result.AnnualTax = taxNormal;
        SetBand(result, bandNormal, category);

        // Additional remuneration, steps 2 to 5.
        if (i.GrossAdditional > 0m || i.EpfAdditional > 0m)
        {
            var p2 = Chargeable(kt, i.GrossAdditional);
            var tax2 = TaxOf(p2, out var band2);

            var totalMtdForYear = i.AccMtd + result.NormalMtd * (n + 1); // step 1[E]
            var additional = Trunc2(tax2 - (totalMtdForYear + i.AccZakat)); // step 4

            result.AdditionalMtd = Deduction(additional);
            result.ChargeableIncome = p2;
            result.AnnualTax = tax2;
            SetBand(result, band2, category);
        }

        result.TotalMtd = Math.Max(0m, result.NetNormalMtd + result.AdditionalMtd); // step 5
        return result;
    }

    private static void SetBand(PcbResult r, PcbBracketRow? band, int category)
    {
        r.BandLower = band?.Lower ?? 0m;
        r.Rate = band?.Rate ?? 0m;
        r.BaseTax =
            band == null ? 0m
            : category == 2 ? band.BaseTaxCategory2
            : band.BaseTaxCategory1And3;
    }
}
