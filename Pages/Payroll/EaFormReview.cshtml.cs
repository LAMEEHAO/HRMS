using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Payroll
{
    /// <summary>
    /// Check one employee's EA form: see what is missing or looks wrong, correct any box by hand
    /// (with a reason, audited), then confirm it. Confirmed forms are locked until reopened.
    /// </summary>
    [Authorize]
    public class EaFormReviewModel : PageModel
    {
        private readonly EaStatementService _service;
        private readonly ICurrentCompanyContext _companyContext;
        private readonly INavigationPermissionService? _navigation;

        public EaFormReviewModel(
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
        public long Id { get; set; }

        /// <summary>The boxes as typed by the approver (key -> text).</summary>
        [BindProperty]
        public Dictionary<string, string?> Values { get; set; } = new();

        [BindProperty]
        public string? Reason { get; set; }

        [BindProperty]
        public bool AcknowledgeWarnings { get; set; }

        [TempData]
        public string? StatusMessage { get; set; }

        [TempData]
        public string? ErrorMessage { get; set; }

        [BindProperty(SupportsGet = true, Name = "tab")]
        public string? Tab { get; set; }
        public string ActiveTab =>
            string.Equals(Tab, "history", StringComparison.OrdinalIgnoreCase) ? "history" : "form";

        public EaStatement Statement { get; private set; } = null!;
        public IReadOnlyList<EaIssue> Issues { get; private set; } = Array.Empty<EaIssue>();
        public Dictionary<string, string> Current { get; private set; } = new();
        public Dictionary<string, string> Auto { get; private set; } = new();
        public HashSet<string> Edited { get; private set; } = new();
        public List<EaStatementAudit> Audits { get; private set; } = new();
        public List<string> PostErrors { get; private set; } = new();
        public long? PrevId { get; private set; }
        public long? NextId { get; private set; }
        public long? NextReviewId { get; private set; }

        public bool IsDraft => Statement.Status == EaStatementStatus.Draft;
        public bool CanEditNow => IsDraft && Rights.CanEdit;
        public bool HasErrors => Issues.Any(i => i.Severity == EaIssue.Error);
        public int WarningCount => Issues.Count(i => i.Severity == EaIssue.Warning);

        public IEnumerable<EaIssue> IssuesFor(string key) =>
            Issues.Where(i => i.FieldKey == key && i.Severity != EaIssue.Info);

        public string DisplayValue(EaFieldDef def, string value) =>
            def.Sensitive && !Rights.CanViewSensitive ? EaStatementService.Mask(value) : value;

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

            await next();
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await LoadAsync())
                return NotFound();
            return Page();
        }

        /// <summary>Save the typed values without confirming.</summary>
        public async Task<IActionResult> OnPostSaveAsync()
        {
            if (!Rights.CanEdit)
                return Forbid();
            var result = await SaveValuesAsync();
            if (!result.Ok)
                return await RedisplayAsync(result);
            StatusMessage = result.Message;
            return RedirectToPage(new { Id });
        }

        /// <summary>Save any pending edits first, then confirm. The approver can fix and confirm in one step.</summary>
        public async Task<IActionResult> OnPostConfirmAsync()
        {
            if (!Rights.CanApprove)
                return Forbid();
            if (Rights.CanEdit)
            {
                var saved = await SaveValuesAsync();
                if (!saved.Ok)
                    return await RedisplayAsync(saved);
            }

            var result = await _service.ConfirmAsync(
                CompanyId,
                Id,
                UserName,
                AcknowledgeWarnings,
                HttpContext.RequestAborted
            );
            if (!result.Ok)
                return await RedisplayAsync(result);
            StatusMessage = result.Message;
            return RedirectToPage(new { Id });
        }

        public async Task<IActionResult> OnPostRevertAsync(string revertKey)
        {
            if (!Rights.CanEdit)
                return Forbid();
            var result = await _service.RevertFieldAsync(
                CompanyId,
                Id,
                revertKey,
                UserName,
                Rights.CanViewSensitive,
                HttpContext.RequestAborted
            );
            if (result.Ok)
                StatusMessage = result.Message;
            else
                ErrorMessage = result.Message;
            return RedirectToPage(new { Id });
        }

        public async Task<IActionResult> OnPostReopenAsync()
        {
            if (!Rights.CanApprove)
                return Forbid();
            var result = await _service.ReopenAsync(
                CompanyId,
                Id,
                Reason,
                UserName,
                HttpContext.RequestAborted
            );
            if (result.Ok)
                StatusMessage = result.Message;
            else
                ErrorMessage = result.Message;
            return RedirectToPage(new { Id });
        }

        public async Task<IActionResult> OnPostIssueAsync()
        {
            if (!Rights.CanApprove)
                return Forbid();
            var result = await _service.IssueAsync(
                CompanyId,
                Id,
                UserName,
                HttpContext.RequestAborted
            );
            if (result.Ok)
                StatusMessage = result.Message;
            else
                ErrorMessage = result.Message;
            return RedirectToPage(new { Id });
        }

        public async Task<IActionResult> OnPostReviseAsync()
        {
            if (!Rights.CanApprove)
                return Forbid();
            var (result, newId) = await _service.ReviseAsync(
                CompanyId,
                Id,
                Reason,
                UserName,
                HttpContext.RequestAborted
            );
            if (!result.Ok || newId is null)
            {
                ErrorMessage = result.Message;
                return RedirectToPage(new { Id });
            }

            StatusMessage = result.Message;
            return RedirectToPage(new { Id = newId.Value });
        }

        /// <summary>PDF of the form. Drafts are watermarked. Needs export (or edit) permission.</summary>
        public async Task<IActionResult> OnGetPdfAsync()
        {
            if (
                !Rights.CanViewSensitive
                || !(Rights.CanExport || Rights.CanEdit || Rights.CanApprove)
            )
                return Forbid();
            var s = await _service.GetAsync(CompanyId, Id, HttpContext.RequestAborted);
            if (s is null)
                return NotFound();
            var bytes = _service.RenderPdf(s);
            var name =
                $"EA-{s.TaxYear}-{SafeFileName(s.StaffNo ?? s.EmployeeId.ToString())}{(s.Status == EaStatementStatus.Draft ? "-DRAFT" : "")}.pdf";
            return File(bytes, "application/pdf", name);
        }

        // ------------------------------------------------------------------

        private long CompanyId => _companyContext.CompanyId ?? 0;
        private string UserName => User.Identity?.Name ?? "unknown";

        private static string SafeFileName(string value) =>
            new string(value.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());

        private Task<EaActionResult> SaveValuesAsync() =>
            _service.UpdateAsync(
                CompanyId,
                Id,
                Values,
                Reason,
                UserName,
                Rights.CanViewSensitive && Rights.CanEdit,
                HttpContext.RequestAborted
            );

        private async Task<IActionResult> RedisplayAsync(EaActionResult result)
        {
            if (!await LoadAsync())
                return NotFound();
            ErrorMessage = result.Message;
            PostErrors = result.Errors?.ToList() ?? new List<string>();
            // Keep what the approver typed so nothing is lost on a validation error.
            foreach (var (key, value) in Values)
                if (
                    EaFieldCatalog.ByKey.ContainsKey(key)
                    && !(EaFieldCatalog.ByKey[key].Sensitive && !Rights.CanViewSensitive)
                )
                    Current[key] = value ?? "";
            return Page();
        }

        private async Task<bool> LoadAsync()
        {
            var s = await _service.GetAsync(CompanyId, Id, HttpContext.RequestAborted);
            if (s is null)
                return false;
            Statement = s;
            Issues = _service.Validate(s);
            Current = _service.Values(s);
            Auto = _service.ReadSnapshot(s);
            Edited = EaStatementService.EditedSet(s);
            Audits = await _service.AuditAsync(s.Id, HttpContext.RequestAborted);

            // Neighbours in the same year, for working through the list.
            var all = await _service.ListAsync(s.CompanyId, s.TaxYear, HttpContext.RequestAborted);
            var index = all.FindIndex(x => x.Id == s.Id);
            if (index > 0)
                PrevId = all[index - 1].Id;
            if (index >= 0 && index < all.Count - 1)
                NextId = all[index + 1].Id;
            NextReviewId = all.Skip(Math.Max(index, 0) + 1)
                .Concat(all.Take(Math.Max(index, 0)))
                .Where(x => x.Status == EaStatementStatus.Draft && x.Id != s.Id)
                .Select(x => (long?)x.Id)
                .FirstOrDefault();
            return true;
        }
    }
}
