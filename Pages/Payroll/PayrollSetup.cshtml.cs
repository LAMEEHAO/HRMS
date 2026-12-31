using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public class PayrollSetupModel : PageModel
{
    private readonly HrmsDbContext _context;

    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService _navigation;
    public bool CanEdit { get; private set; }

    // Divisor bases the payroll calculation understands (see PayrollCalculationService).
    private static readonly string[] DivisorBases = ["CalendarDays", "WorkingDays", "Fixed"];
    private static readonly HashSet<string> Tabs =
    [
        "generalPayrollTab",
        "epfTab",
        "socsoTab",
        "pcbTab",
        "eisTab",
        "tabungHajiTab",
    ];
    public bool EpfScheduleStatusLoaded { get; private set; }
    public List<(string Part, DateTime EffectiveFrom)> VerifiedEpfSchedules { get; private set; } =
    [];

    public sealed record VerifiedContributionSchedule(string Scheme, DateTime EffectiveFrom);

    public bool ContributionScheduleStatusLoaded { get; private set; }
    public List<VerifiedContributionSchedule> VerifiedContributionSchedules { get; private set; } =
    [];

    public PayrollSetupModel(
        HrmsDbContext context,
        IHrmsAuditWriter audit,
        INavigationPermissionService navigation
    )
    {
        _context = context;
        _audit = audit;
        _navigation = navigation;
    }

    // =========================================================
    // INPUT MODEL
    // =========================================================

    [BindProperty]
    public InputModel Input { get; set; } = new();

    // =========================================================
    // ACTIVE TAB
    // =========================================================

    public string ActiveTab { get; set; } = "generalPayrollTab";

    // =========================================================
    // LOAD SETTINGS
    // =========================================================

    public async Task<IActionResult> OnGetAsync(string? tab)
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();
        var access = await _navigation.GetModuleAccessAsync(
            User,
            "payroll-setup",
            HttpContext.RequestAborted
        );
        if (access == null || User.GetCompanyId() is not long companyId || companyId <= 0)
            return Forbid();
        CanEdit = access.CanEdit;
        ActiveTab = tab != null && Tabs.Contains(tab) ? tab : "generalPayrollTab";

        var setup = await PayrollSettings.LoadAsync(
            _context,
            companyId,
            HttpContext.RequestAborted
        );

        Input = setup == null ? new InputModel() : ToInput(setup);

        VerifiedEpfSchedules = (
            await _context
                .EpfSchedules.AsNoTracking()
                .Where(s => s.IsVerified && s.EffectiveFrom <= DateTime.Today)
                .Select(s => new { s.PartCode, s.EffectiveFrom })
                .ToListAsync(HttpContext.RequestAborted)
        )
            .GroupBy(s => s.PartCode)
            .Select(g => (Part: g.Key, EffectiveFrom: g.Max(x => x.EffectiveFrom)))
            .OrderBy(x => x.Part)
            .ToList();
        EpfScheduleStatusLoaded = true;
        VerifiedContributionSchedules = (
            await _context
                .ContributionSchedules.AsNoTracking()
                .Where(s => s.IsVerified && s.EffectiveFrom <= DateTime.Today)
                .Select(s => new { s.Scheme, s.EffectiveFrom })
                .ToListAsync(HttpContext.RequestAborted)
        )
            .GroupBy(s => s.Scheme)
            .Select(g => new VerifiedContributionSchedule(g.Key, g.Max(x => x.EffectiveFrom)))
            .ToList();
        ContributionScheduleStatusLoaded = true;
        return Page();
    }

    private static InputModel ToInput(PayrollSetup setup) =>
        new()
        {
            // General
            OrdinaryRateBasis = setup.OrdinaryRateBasis,
            OrdinaryRateFixedDays = setup.OrdinaryRateFixedDays,
            WorkingHoursPerDay = setup.WorkingHoursPerDay,

            OtEpfApplicable = setup.OtEpfApplicable ?? true,
            OtPcbApplicable = setup.OtPcbApplicable ?? true,
            OtRateNormalDay = setup.OtRateNormalDay ?? PayrollCalculationService.DefaultOtNormal,
            OtRatePublicHoliday =
                setup.OtRatePublicHoliday ?? PayrollCalculationService.DefaultOtPublicHoliday,
            OtRateRestDay = setup.OtRateRestDay ?? PayrollCalculationService.DefaultOtRestDay,

            // "Statutory incomplete month" is calendar days in the calculation. It was a
            // separate dropdown entry for the same behaviour, so show it as Calendar Days.
            UnpaidLeaveBasis =
                setup.UnpaidLeaveBasis == "StatutoryIncompleteMonth"
                    ? "CalendarDays"
                    : setup.UnpaidLeaveBasis,
            UnpaidLeaveFixedDays = setup.UnpaidLeaveFixedDays,

            // EPF
            EpfEmployeeRate = setup.EpfEmployeeRate,
            EpfEmployerRateBelowThreshold = setup.EpfEmployerRateBelowThreshold,
            EpfEmployerRateAboveThreshold = setup.EpfEmployerRateAboveThreshold,
            EpfEmployerRateThreshold = setup.EpfEmployerRateThreshold,
            EpfEmployeeRateAge60Plus = setup.EpfEmployeeRateAge60Plus,
            EpfEmployerRateAge60Plus = setup.EpfEmployerRateAge60Plus,
            EpfCalculationMode = EpfCalculationModes.IsValid(setup.EpfCalculationMode)
                ? setup.EpfCalculationMode
                : EpfCalculationModes.Formula,
            // SOCSO
            SocsoEmployeeRate = setup.SocsoEmployeeRate,
            SocsoEmployerRate = setup.SocsoEmployerRate,
            SocsoWageCeiling = setup.SocsoWageCeiling,
            SocsoCalculationMode = EpfCalculationModes.IsValid(setup.SocsoCalculationMode)
                ? setup.SocsoCalculationMode
                : EpfCalculationModes.Formula,

            // EIS
            EisEmployeeRate = setup.EisEmployeeRate,
            EisEmployerRate = setup.EisEmployerRate,
            EisWageCeiling = setup.EisWageCeiling,
            EisCalculationMode = EpfCalculationModes.IsValid(setup.EisCalculationMode)
                ? setup.EisCalculationMode
                : EpfCalculationModes.Formula,

            // PCB
            PcbIndividualRelief = setup.PcbIndividualRelief,
            PcbEpfReliefLimit = setup.PcbEpfReliefLimit,
            PcbMinimumAmount = setup.PcbMinimumAmount,
            PcbRoundingUnit = setup.PcbRoundingUnit,
            PcbSpecificationVersion = setup.PcbSpecificationVersion,

            // Tabung Haji
            TabungHajiEnabled = setup.TabungHajiEnabled,
            TabungHajiMethod = TabungHajiMethods.IsValid(setup.TabungHajiMethod)
                ? setup.TabungHajiMethod
                : TabungHajiMethods.FixedAmount,
            TabungHajiFixedAmount = setup.TabungHajiFixedAmount,
            TabungHajiPercentage = setup.TabungHajiPercentage,
            TabungHajiMinimumAmount = setup.TabungHajiMinimumAmount,
            TabungHajiMaximumAmount = setup.TabungHajiMaximumAmount,
        };

    // =========================================================
    // SAVE SETTINGS
    // =========================================================
    //
    // section: general | epf | socso | pcb | eis | tabunghaji
    //
    // Only the selected section is updated, and only with fields that section's form posts.
    // =========================================================

    public async Task<IActionResult> OnPostSaveAsync(string section)
    {
        if (User.Identity?.IsAuthenticated != true)
            return Challenge();
        var access = await _navigation.GetModuleAccessAsync(
            User,
            "payroll-setup",
            HttpContext.RequestAborted
        );
        if (access?.CanEdit != true || User.GetCompanyId() is not long companyId || companyId <= 0)
            return Forbid();
        CanEdit = true;
        if (!ModelState.IsValid)
        {
            ActiveTab = GetTabFromSection(section);

            TempData["Error"] = Loc.T("Invalid data submitted. Please check the values.");

            return Page();
        }

        var setup = await _context.PayrollSetup.SingleOrDefaultAsync(x =>
            x.SettingsCompanyId == companyId
        );

        var oldValues =
            setup == null ? new Dictionary<string, object?>() : CapturePayrollSetupValues(setup);

        if (setup == null)
        {
            var defaults = await PayrollSettings.LoadAsync(
                _context,
                companyId,
                HttpContext.RequestAborted
            );
            setup =
                defaults == null
                    ? new PayrollSetup()
                    : (PayrollSetup)_context.Entry(defaults).CurrentValues.ToObject();
            setup.Id = 0;
            setup.CompanyId = null;
            setup.SettingsCompanyId = companyId;

            _context.PayrollSetup.Add(setup);
        }

        // =========================================================
        // GENERAL PAYROLL SETTINGS
        // =========================================================

        if (section == "general")
        {
            if (
                !DivisorBases.Contains(Input.OrdinaryRateBasis)
                || !DivisorBases.Contains(Input.UnpaidLeaveBasis)
            )
            {
                return InvalidGeneral(Loc.T("Select a valid divisor basis."));
            }

            if (
                Input.OrdinaryRateBasis == "Fixed"
                && Input.OrdinaryRateFixedDays is null or < 1 or > 31
            )
            {
                return InvalidGeneral(Loc.T("Enter the ordinary rate fixed days (1 to 31)."));
            }

            if (
                Input.UnpaidLeaveBasis == "Fixed"
                && Input.UnpaidLeaveFixedDays is null or < 1 or > 31
            )
            {
                return InvalidGeneral(Loc.T("Enter the unpaid leave fixed days (1 to 31)."));
            }
            foreach (
                var (name, v) in new[]
                {
                    ("Normal day", Input.OtRateNormalDay),
                    ("Rest day", Input.OtRateRestDay),
                    ("Public holiday", Input.OtRatePublicHoliday),
                }
            )
            {
                if (v is null or < 1m or > 5m)
                    return InvalidGeneral(
                        Loc.T("{0} overtime multiplier must be between 1 and 5.", name)
                    );
            }
            setup.OrdinaryRateBasis = Input.OrdinaryRateBasis;
            setup.OrdinaryRateFixedDays = Input.OrdinaryRateFixedDays;
            setup.WorkingHoursPerDay = Input.WorkingHoursPerDay;

            setup.OtEpfApplicable = Input.OtEpfApplicable;
            setup.OtPcbApplicable = Input.OtPcbApplicable;
            setup.OtRateNormalDay = Input.OtRateNormalDay;
            setup.OtRatePublicHoliday = Input.OtRatePublicHoliday;
            setup.OtRateRestDay = Input.OtRateRestDay;

            setup.UnpaidLeaveBasis = Input.UnpaidLeaveBasis;
            setup.UnpaidLeaveFixedDays = Input.UnpaidLeaveFixedDays;
        }
        else if (section == "epf")
        {
            if (!EpfCalculationModes.IsValid(Input.EpfCalculationMode))
            {
                ActiveTab = "epfTab";
                TempData["Error"] = Loc.T("Select a valid EPF calculation mode.");
                return Page();
            }
            setup.EpfCalculationMode = Input.EpfCalculationMode;

            if (
                Input.EpfEmployeeRateAge60Plus is < 0 or > 1
                || Input.EpfEmployerRateAge60Plus is < 0 or > 1
            )
            {
                ActiveTab = "epfTab";
                TempData["Error"] = Loc.T(
                    "EPF rates must be between 0 and 1 (for example 0.04 for 4%)."
                );
                return Page();
            }

            setup.EpfEmployeeRate = Input.EpfEmployeeRate;
            setup.EpfEmployerRateBelowThreshold = Input.EpfEmployerRateBelowThreshold;
            setup.EpfEmployerRateAboveThreshold = Input.EpfEmployerRateAboveThreshold;
            setup.EpfEmployerRateThreshold = Input.EpfEmployerRateThreshold;
            setup.EpfEmployeeRateAge60Plus = Input.EpfEmployeeRateAge60Plus;
            setup.EpfEmployerRateAge60Plus = Input.EpfEmployerRateAge60Plus;
        }
        else if (section == "socso")
        {
            if (!EpfCalculationModes.IsValid(Input.SocsoCalculationMode))
                return InvalidSection("socsoTab", Loc.T("Select a valid SOCSO calculation mode."));
            if (
                Input.SocsoCalculationMode == EpfCalculationModes.Schedule
                && !await HasVerifiedScheduleAsync(ContributionSchemes.Socso)
            )
                return InvalidSection(
                    "socsoTab",
                    Loc.T("Verify a SOCSO schedule before switching to Schedule mode.")
                );

            setup.SocsoCalculationMode = Input.SocsoCalculationMode;
            setup.SocsoEmployeeRate = Input.SocsoEmployeeRate;
            setup.SocsoEmployerRate = Input.SocsoEmployerRate;
            setup.SocsoWageCeiling = Input.SocsoWageCeiling;
        }
        else if (section == "eis")
        {
            if (!EpfCalculationModes.IsValid(Input.EisCalculationMode))
                return InvalidSection("eisTab", Loc.T("Select a valid EIS calculation mode."));
            if (
                Input.EisCalculationMode == EpfCalculationModes.Schedule
                && !await HasVerifiedScheduleAsync(ContributionSchemes.Eis)
            )
                return InvalidSection(
                    "eisTab",
                    Loc.T("Verify an EIS schedule before switching to Schedule mode.")
                );

            setup.EisCalculationMode = Input.EisCalculationMode;
            setup.EisEmployeeRate = Input.EisEmployeeRate;
            setup.EisEmployerRate = Input.EisEmployerRate;
            setup.EisWageCeiling = Input.EisWageCeiling;
        }
        else if (section == "pcb")
        {
            setup.PcbIndividualRelief = Input.PcbIndividualRelief;
            setup.PcbEpfReliefLimit = Input.PcbEpfReliefLimit;
            setup.PcbMinimumAmount = Input.PcbMinimumAmount;
            setup.PcbRoundingUnit = Input.PcbRoundingUnit;
            setup.PcbSpecificationVersion = Input.PcbSpecificationVersion;
        }
        else if (section == "tabunghaji")
        {
            if (!TabungHajiMethods.IsValid(Input.TabungHajiMethod))
                return InvalidTabungHaji(Loc.T("Select a valid Tabung Haji calculation method."));

            if (
                Input.TabungHajiFixedAmount < 0
                || Input.TabungHajiMinimumAmount < 0
                || Input.TabungHajiMaximumAmount < 0
            )
                return InvalidTabungHaji(Loc.T("Tabung Haji amounts cannot be negative."));

            if (Input.TabungHajiPercentage < 0 || Input.TabungHajiPercentage > 100)
                return InvalidTabungHaji(
                    Loc.T("Tabung Haji percentage must be between 0 and 100.")
                );

            if (
                Input.TabungHajiMaximumAmount > 0
                && Input.TabungHajiMinimumAmount > Input.TabungHajiMaximumAmount
            )
                return InvalidTabungHaji(
                    Loc.T("The minimum deduction cannot be more than the maximum.")
                );

            setup.TabungHajiEnabled = Input.TabungHajiEnabled;
            setup.TabungHajiMethod = Input.TabungHajiMethod;
            setup.TabungHajiFixedAmount = decimal.Round(Input.TabungHajiFixedAmount, 2);
            setup.TabungHajiPercentage = decimal.Round(Input.TabungHajiPercentage, 4);
            setup.TabungHajiMinimumAmount = decimal.Round(Input.TabungHajiMinimumAmount, 2);
            setup.TabungHajiMaximumAmount = decimal.Round(Input.TabungHajiMaximumAmount, 2);
        }
        else
        {
            TempData["Error"] = Loc.T("Invalid payroll setup section.");

            return RedirectToPage();
        }

        // =========================================================
        // AUDIT INFORMATION
        // =========================================================

        var newValues = CapturePayrollSetupValues(setup);

        var changes = BuildAuditChanges(oldValues, newValues);

        setup.LastUpdatedAt = DateTime.UtcNow;
        setup.LastUpdatedBy = User.Identity?.Name;

        // =========================================================
        // SAVE
        // =========================================================

        try
        {
            await _context.SaveChangesAsync();

            if (changes.Count > 0)
            {
                _audit.RecordChanges(
                    "PayrollSetup",
                    AuditAction.Update,
                    setup.Id,
                    $"Updated payroll setup ({section}).",
                    section,
                    changes
                );

                await _context.SaveChangesAsync();
            }

            TempData["Success"] = Loc.T("Payroll setup saved successfully.");

            return RedirectToPage(new { tab = GetTabFromSection(section) });
        }
        catch (Exception)
        {
            TempData["Error"] = Loc.T("Unable to save payroll setup.");

            ActiveTab = GetTabFromSection(section);

            return Page();
        }
    }

    private IActionResult InvalidTabungHaji(string message)
    {
        ActiveTab = "tabungHajiTab";
        TempData["Error"] = message;
        return Page();
    }

    private IActionResult InvalidSection(string tab, string message)
    {
        ActiveTab = tab;
        TempData["Error"] = message;
        return Page();
    }

    private Task<bool> HasVerifiedScheduleAsync(string scheme) =>
        _context.ContributionSchedules.AnyAsync(s =>
            s.Scheme == scheme && s.IsVerified && s.EffectiveFrom <= DateTime.Today
        );

    private IActionResult InvalidGeneral(string message)
    {
        ActiveTab = "generalPayrollTab";
        TempData["Error"] = message;
        return Page();
    }

    private static Dictionary<string, object?> CapturePayrollSetupValues(PayrollSetup setup)
    {
        return new Dictionary<string, object?>
        {
            [nameof(PayrollSetup.OrdinaryRateBasis)] = setup.OrdinaryRateBasis,
            [nameof(PayrollSetup.OrdinaryRateFixedDays)] = setup.OrdinaryRateFixedDays,
            [nameof(PayrollSetup.WorkingHoursPerDay)] = setup.WorkingHoursPerDay,

            [nameof(PayrollSetup.OtEpfApplicable)] = setup.OtEpfApplicable,
            [nameof(PayrollSetup.OtPcbApplicable)] = setup.OtPcbApplicable,
            [nameof(PayrollSetup.OtRateNormalDay)] = setup.OtRateNormalDay,
            [nameof(PayrollSetup.OtRatePublicHoliday)] = setup.OtRatePublicHoliday,
            [nameof(PayrollSetup.OtRateRestDay)] = setup.OtRateRestDay,

            [nameof(PayrollSetup.UnpaidLeaveBasis)] = setup.UnpaidLeaveBasis,
            [nameof(PayrollSetup.UnpaidLeaveFixedDays)] = setup.UnpaidLeaveFixedDays,

            [nameof(PayrollSetup.EpfEmployeeRate)] = setup.EpfEmployeeRate,
            [nameof(PayrollSetup.EpfEmployerRateBelowThreshold)] =
                setup.EpfEmployerRateBelowThreshold,
            [nameof(PayrollSetup.EpfEmployerRateAboveThreshold)] =
                setup.EpfEmployerRateAboveThreshold,
            [nameof(PayrollSetup.EpfEmployerRateThreshold)] = setup.EpfEmployerRateThreshold,
            [nameof(PayrollSetup.EpfEmployeeRateAge60Plus)] = setup.EpfEmployeeRateAge60Plus,
            [nameof(PayrollSetup.EpfEmployerRateAge60Plus)] = setup.EpfEmployerRateAge60Plus,

            [nameof(PayrollSetup.SocsoEmployeeRate)] = setup.SocsoEmployeeRate,
            [nameof(PayrollSetup.SocsoEmployerRate)] = setup.SocsoEmployerRate,
            [nameof(PayrollSetup.SocsoWageCeiling)] = setup.SocsoWageCeiling,
            [nameof(PayrollSetup.SocsoCalculationMode)] = setup.SocsoCalculationMode,

            [nameof(PayrollSetup.EisEmployeeRate)] = setup.EisEmployeeRate,
            [nameof(PayrollSetup.EisEmployerRate)] = setup.EisEmployerRate,
            [nameof(PayrollSetup.EisWageCeiling)] = setup.EisWageCeiling,
            [nameof(PayrollSetup.EisCalculationMode)] = setup.EisCalculationMode,

            [nameof(PayrollSetup.PcbIndividualRelief)] = setup.PcbIndividualRelief,
            [nameof(PayrollSetup.PcbEpfReliefLimit)] = setup.PcbEpfReliefLimit,
            [nameof(PayrollSetup.PcbMinimumAmount)] = setup.PcbMinimumAmount,
            [nameof(PayrollSetup.PcbRoundingUnit)] = setup.PcbRoundingUnit,
            [nameof(PayrollSetup.PcbSpecificationVersion)] = setup.PcbSpecificationVersion,

            [nameof(PayrollSetup.TabungHajiEnabled)] = setup.TabungHajiEnabled,
            [nameof(PayrollSetup.TabungHajiMethod)] = setup.TabungHajiMethod,
            [nameof(PayrollSetup.TabungHajiFixedAmount)] = setup.TabungHajiFixedAmount,
            [nameof(PayrollSetup.TabungHajiPercentage)] = setup.TabungHajiPercentage,
            [nameof(PayrollSetup.TabungHajiMinimumAmount)] = setup.TabungHajiMinimumAmount,
            [nameof(PayrollSetup.TabungHajiMaximumAmount)] = setup.TabungHajiMaximumAmount,
            [nameof(PayrollSetup.EpfEmployeeRateAge60Plus)] = setup.EpfEmployeeRateAge60Plus,
            [nameof(PayrollSetup.EpfEmployerRateAge60Plus)] = setup.EpfEmployerRateAge60Plus,
            [nameof(PayrollSetup.EpfCalculationMode)] = setup.EpfCalculationMode,
        };
    }

    private static List<AuditChange> BuildAuditChanges(
        IReadOnlyDictionary<string, object?> oldValues,
        IReadOnlyDictionary<string, object?> newValues
    )
    {
        var changes = new List<AuditChange>();

        foreach (var key in newValues.Keys)
        {
            oldValues.TryGetValue(key, out var oldValue);
            var newValue = newValues[key];

            if (ValuesEqual(oldValue, newValue))
                continue;

            changes.Add(
                new AuditChange
                {
                    Field = key,
                    OldValue = oldValue,
                    NewValue = newValue,
                }
            );
        }

        return changes;
    }

    private static bool ValuesEqual(object? oldValue, object? newValue)
    {
        if (oldValue == null && newValue == null)
            return true;

        if (oldValue == null || newValue == null)
            return false;

        return string.Equals(
            Convert.ToString(oldValue, System.Globalization.CultureInfo.InvariantCulture),
            Convert.ToString(newValue, System.Globalization.CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    private static string GetTabFromSection(string section)
    {
        return section switch
        {
            "epf" => "epfTab",
            "socso" => "socsoTab",
            "pcb" => "pcbTab",
            "eis" => "eisTab",
            "tabunghaji" => "tabungHajiTab",
            _ => "generalPayrollTab",
        };
    }

    // =========================================================
    // INPUT MODEL
    // =========================================================

    public class InputModel
    {
        // General
        public string OrdinaryRateBasis { get; set; } = "Fixed";

        public int? OrdinaryRateFixedDays { get; set; } = 26;

        [Range(typeof(decimal), "1", "24")]
        public decimal WorkingHoursPerDay { get; set; } = 8m;

        public bool OtEpfApplicable { get; set; } = true;

        public bool OtPcbApplicable { get; set; } = true;

        public decimal? OtRateNormalDay { get; set; } = PayrollCalculationService.DefaultOtNormal;

        public decimal? OtRatePublicHoliday { get; set; } =
            PayrollCalculationService.DefaultOtPublicHoliday;

        public decimal? OtRateRestDay { get; set; } = PayrollCalculationService.DefaultOtRestDay;

        public string UnpaidLeaveBasis { get; set; } = "CalendarDays";

        public int? UnpaidLeaveFixedDays { get; set; } = 26;

        // EPF
        [Range(typeof(decimal), "0", "1")]
        public decimal EpfEmployeeRate { get; set; } = 0.11m;

        [Range(typeof(decimal), "0", "1")]
        public decimal EpfEmployerRateBelowThreshold { get; set; } = 0.13m;

        [Range(typeof(decimal), "0", "1")]
        public decimal EpfEmployerRateAboveThreshold { get; set; } = 0.12m;

        [Range(typeof(decimal), "0", "1000000")]
        public decimal EpfEmployerRateThreshold { get; set; } = 5000m;
        public decimal EpfEmployeeRateAge60Plus { get; set; } = 0m;
        public decimal EpfEmployerRateAge60Plus { get; set; } = 0.04m;
        public string EpfCalculationMode { get; set; } = "Formula";

        // SOCSO
        [Range(typeof(decimal), "0", "1")]
        public decimal SocsoEmployeeRate { get; set; } = 0.005m;

        [Range(typeof(decimal), "0", "1")]
        public decimal SocsoEmployerRate { get; set; } = 0.0175m;

        [Range(typeof(decimal), "0", "1000000")]
        public decimal SocsoWageCeiling { get; set; } = 6000m;
        public string SocsoCalculationMode { get; set; } = "Formula";

        // EIS
        [Range(typeof(decimal), "0", "1")]
        public decimal EisEmployeeRate { get; set; } = 0.002m;

        [Range(typeof(decimal), "0", "1")]
        public decimal EisEmployerRate { get; set; } = 0.002m;

        [Range(typeof(decimal), "0", "1000000")]
        public decimal EisWageCeiling { get; set; } = 6000m;
        public string EisCalculationMode { get; set; } = "Formula";

        // PCB
        [Range(typeof(decimal), "0", "1000000")]
        public decimal PcbIndividualRelief { get; set; } = 9000m;

        [Range(typeof(decimal), "0", "1000000")]
        public decimal PcbEpfReliefLimit { get; set; } = 4000m;

        [Range(typeof(decimal), "0", "1000000")]
        public decimal PcbMinimumAmount { get; set; } = 10m;

        [Range(typeof(decimal), "0.01", "100")]
        public decimal PcbRoundingUnit { get; set; } = 0.05m;

        public string PcbSpecificationVersion { get; set; } = "2026";

        // Tabung Haji
        public bool TabungHajiEnabled { get; set; }

        public string TabungHajiMethod { get; set; } = TabungHajiMethods.FixedAmount;

        public decimal TabungHajiFixedAmount { get; set; }

        public decimal TabungHajiPercentage { get; set; }

        public decimal TabungHajiMinimumAmount { get; set; }

        public decimal TabungHajiMaximumAmount { get; set; }
    }
}
