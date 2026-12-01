using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Payroll
{
    /// <summary>
    /// EA forms for a tax year: generate from payroll, see which forms need attention,
    /// confirm the clean ones in bulk, and issue confirmed forms to employees.
    /// Individual forms are checked and corrected on the review page.
    /// </summary>
    [Authorize]
    public class EaFormsModel : PageModel
    {
        private readonly EaStatementService _service;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly INavigationPermissionService? _navigation;

        public EaFormsModel(
            EaStatementService service,
            ICurrentCompanyContext companyContext,
            INavigationPermissionService? navigation = null
        )
        {
            _service = service;
            _companyContext = companyContext;
            _navigation = navigation;
        }

        public EaRights Rights { get; private set; } = EaRights.None;

        [BindProperty(SupportsGet = true)]
        public int Year { get; set; }

        /// <summary>"", review, ready, Confirmed, Issued.</summary>
        [BindProperty(SupportsGet = true)]
        public string? Filter { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Search { get; set; }

        [BindProperty]
        public EaEmployerSettings Employer { get; set; } = new();

        [TempData]
        public string? StatusMessage { get; set; }

        [TempData]
        public string? ErrorMessage { get; set; }

        public List<EaRow> Rows { get; private set; } = new();
        public int Total { get; private set; }
        public int NeedReview { get; private set; }
        public int Ready { get; private set; }
        public int Confirmed { get; private set; }
        public int Issued { get; private set; }
        public DateOnly DueDate => new DateOnly(Year + 1, 3, 1).AddDays(-1);
        public bool EmployerIncomplete => string.IsNullOrWhiteSpace(Employer.EmployerTin);

        public sealed class EaRow
        {
            public EaStatement Statement { get; init; } = null!;
            public int Errors { get; init; }
            public int Warnings { get; init; }
            public int Edited { get; init; }
            public decimal TotalIncome => Statement.TotalIncome;
        }

        public override async Task OnPageHandlerExecutionAsync(
            Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext context,
            Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutionDelegate next
        )
        {
            Rights = await EaAccess.ResolveAsync(_navigation, User, HttpContext.RequestAborted);
            if (!Rights.CanView)
            {
                context.Result = Forbid();
                return;
            }

            if (Year < 2000 || Year > 2100)
                Year = DateTime.Today.Month <= 3 ? DateTime.Today.Year - 1 : DateTime.Today.Year;
            await next();
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (_companyContext.CompanyId is null)
                return Page();
            await LoadAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostGenerateAsync()
        {
            if (!Rights.CanEdit)
                return Forbid();
            if (_companyContext.CompanyId is not { } companyId)
                return RedirectToPage(new { Year });

            var result = await _service.GenerateAsync(companyId, Year, UserName, HttpContext.RequestAborted);
            if (result.Employees == 0)
            {
                ErrorMessage =
                    $"No approved payroll was paid in {Year}, so there is nothing to generate."
                    + (result.SkippedRunsWithoutPayDate > 0
                        ? $" {result.SkippedRunsWithoutPayDate} approved run(s) have no pay date and were skipped."
                        : "");
            }
            else
            {
                StatusMessage =
                    $"{Year} EA forms generated from payroll: {result.Created} new, {result.Refreshed} refreshed, {result.Locked} already confirmed or issued."
                    + (result.LockedChanged > 0
                        ? $" Payroll has changed for {result.LockedChanged} confirmed form(s); open them to review."
                        : "")
                    + (result.SkippedRunsWithoutPayDate > 0
                        ? $" {result.SkippedRunsWithoutPayDate} approved run(s) have no pay date and were skipped."
                        : "");
            }

            return RedirectToPage(new { Year });
        }

        public async Task<IActionResult> OnPostConfirmCleanAsync()
        {
            if (!Rights.CanApprove)
                return Forbid();
            if (_companyContext.CompanyId is not { } companyId)
                return RedirectToPage(new { Year });

            var (confirmed, review) = await _service.ConfirmCleanAsync(companyId, Year, UserName, HttpContext.RequestAborted);
            StatusMessage = $"{confirmed} form(s) with no errors or warnings were confirmed. {review} form(s) still need review.";
            return RedirectToPage(new { Year });
        }

        public async Task<IActionResult> OnPostIssueAllAsync()
        {
            if (!Rights.CanApprove)
                return Forbid();
            if (_companyContext.CompanyId is not { } companyId)
                return RedirectToPage(new { Year });

            var (issued, skipped) = await _service.IssueAllConfirmedAsync(companyId, Year, UserName, HttpContext.RequestAborted);
            StatusMessage =
                $"{issued} confirmed form(s) were issued to employees."
                + (skipped > 0 ? $" {skipped} were skipped because payroll changed after confirmation." : "");
            return RedirectToPage(new { Year });
        }

        public async Task<IActionResult> OnPostSaveEmployerAsync()
        {
            if (!Rights.CanEdit)
                return Forbid();
            if (_companyContext.CompanyId is not { } companyId)
                return RedirectToPage(new { Year });

            await _service.SaveEmployerSettingsAsync(companyId, Employer, UserName, HttpContext.RequestAborted);
            StatusMessage =
                "Employer details saved. They apply to forms generated or refreshed from now on; open a draft and edit the employer boxes to change one that already exists.";
            return RedirectToPage(new { Year });
        }

        private string UserName => User.Identity?.Name ?? "unknown";

        private async Task LoadAsync()
        {
            var companyId = _companyContext.CompanyId!.Value;
            Employer = await _service.GetEmployerSettingsAsync(companyId, HttpContext.RequestAborted);

            var statements = await _service.ListAsync(companyId, Year, HttpContext.RequestAborted);
            var all = statements
                .Select(s =>
                {
                    var issues = _service.Validate(s);
                    return new EaRow
                    {
                        Statement = s,
                        Errors = issues.Count(i => i.Severity == EaIssue.Error),
                        Warnings = issues.Count(i => i.Severity == EaIssue.Warning),
                        Edited = EaStatementService.EditedSet(s).Count,
                    };
                })
                .ToList();

            Total = all.Count;
            Confirmed = all.Count(r => r.Statement.Status == EaStatementStatus.Confirmed);
            Issued = all.Count(r => r.Statement.Status == EaStatementStatus.Issued);
            var drafts = all.Where(r => r.Statement.Status == EaStatementStatus.Draft).ToList();
            NeedReview = drafts.Count(r => r.Errors > 0 || r.Warnings > 0);
            Ready = drafts.Count - NeedReview;

            IEnumerable<EaRow> filtered = all;
            filtered = Filter switch
            {
                "review" => filtered.Where(r => r.Statement.Status == EaStatementStatus.Draft && (r.Errors > 0 || r.Warnings > 0)),
                "ready" => filtered.Where(r => r.Statement.Status == EaStatementStatus.Draft && r.Errors == 0 && r.Warnings == 0),
                "Confirmed" => filtered.Where(r => r.Statement.Status == EaStatementStatus.Confirmed),
                "Issued" => filtered.Where(r => r.Statement.Status == EaStatementStatus.Issued),
                _ => filtered,
            };
            if (!string.IsNullOrWhiteSpace(Search))
            {
                var term = Search.Trim();
                filtered = filtered.Where(r =>
                    r.Statement.EmployeeName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (r.Statement.StaffNo ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)
                );
            }

            // Forms that need attention first, then alphabetical.
            Rows = filtered
                .OrderByDescending(r => r.Statement.Status == EaStatementStatus.Draft && r.Errors > 0)
                .ThenByDescending(r => r.Statement.Status == EaStatementStatus.Draft && r.Warnings > 0)
                .ThenBy(r => r.Statement.EmployeeName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
