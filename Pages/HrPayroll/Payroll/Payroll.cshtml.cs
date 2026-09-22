using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.ComponentModel.DataAnnotations;
using System.Text;

namespace HQHRMS.Pages.HrPayroll.Payroll
{
    [Authorize(Roles = "hr_manager, superadmin")]
    public class PayrollRunModel : PageModel
    {
        public PayrollBatch CurrentBatch { get; set; }
        public List<PayrollRecord> Records { get; set; } = new();
        public List<string> ValidationErrors { get; set; } = new();

        [BindProperty]
        public EditRecordForm EditForm { get; set; }

        // Defined lifecycle stages in order
        public static readonly List<string> Stages = new()
        {
            "Calculated",
            "Validated",
            "Approved",
            "Bank File Generated",
            "Bank File Sent",
            "Paid"
        };

        public void OnGet()
        {
            LoadCurrentBatch();
            RunValidationCheck();
        }

        #region Step 1: Calculate
        public IActionResult OnPostCalculateBatch()
        {
            var period = DateTime.Now.ToString("yyyy-MM");

            if (MockDb.Batches.Any(b => b.Period == period && b.Status != "Paid"))
            {
                TempData["Toast"] = "An active payroll batch for this period already exists.";
                return RedirectToPage();
            }

            var newBatch = new PayrollBatch
            {
                Id = MockDb.Batches.Count + 1,
                Period = period,
                Status = "Calculated"
            };
            MockDb.Batches.Add(newBatch);

            foreach (var emp in MockDb.Employees)
            {
                MockDb.Records.Add(new PayrollRecord
                {
                    Id = MockDb.Records.Count + 1,
                    BatchId = newBatch.Id,
                    EmployeeId = emp.Id,
                    EmployeeName = emp.Name,
                    BankAccountNumber = emp.BankAccount,
                    BaseSalary = emp.BaseSalary,
                    Allowances = 0,
                    Deductions = emp.BaseSalary * 0.11m // 11% Statutory Deduction
                });
            }

            TempData["Toast"] = "Payroll batch calculated successfully.";
            return RedirectToPage();
        }
        #endregion

        #region Step 2: Validate
        public IActionResult OnPostValidateBatch(int batchId)
        {
            var batch = MockDb.Batches.FirstOrDefault(b => b.Id == batchId);
            if (batch == null) return RedirectToPage();

            LoadCurrentBatch();
            RunValidationCheck();

            if (ValidationErrors.Any())
            {
                TempData["Toast"] = "Cannot validate: Please fix payroll anomalies before proceeding.";
                return Page();
            }

            batch.Status = "Validated";
            TempData["Toast"] = "Payroll batch successfully validated and verified.";
            return RedirectToPage();
        }
        #endregion

        #region Step 3: Approve
        public IActionResult OnPostApproveBatch(int batchId)
        {
            var batch = MockDb.Batches.FirstOrDefault(b => b.Id == batchId);
            if (batch != null && batch.Status == "Validated")
            {
                batch.Status = "Approved";
                TempData["Toast"] = "Payroll run approved and locked for processing.";
            }
            return RedirectToPage();
        }
        #endregion
        #region Step 4: Generate & Download Bank File

        // 4a. POST Handler: Changes status, reloads the page, and triggers the download
        public IActionResult OnPostGenerateBankFile(int batchId)
        {
            var batch = MockDb.Batches.FirstOrDefault(b => b.Id == batchId);
            if (batch != null && batch.Status == "Approved")
            {
                batch.Status = "Bank File Generated";
                TempData["Toast"] = "Bank file generated successfully.";

                // Redirect back to page with a query flag to trigger auto-download
                return RedirectToPage(new { downloadBatchId = batchId });
            }
            return RedirectToPage();
        }

        // 4b. GET Handler: Dedicated purely to serving the file stream without breaking page rendering
        public IActionResult OnGetDownloadBankFile(int batchId)
        {
            var batch = MockDb.Batches.FirstOrDefault(b => b.Id == batchId);
            if (batch == null) return NotFound();

            var records = MockDb.Records.Where(r => r.BatchId == batchId).ToList();

            var sb = new StringBuilder();
            sb.AppendLine($"HEADER|HQHRMS|{batch.Period}|{DateTime.Now:yyyyMMddHHmmss}");
            foreach (var r in records)
            {
                sb.AppendLine($"PAYMENT|{r.EmployeeId}|{r.EmployeeName}|{r.BankAccountNumber}|{r.NetPay:F2}");
            }
            sb.AppendLine($"FOOTER|COUNT={records.Count}|TOTAL={records.Sum(r => r.NetPay):F2}");

            byte[] fileBytes = Encoding.UTF8.GetBytes(sb.ToString());
            string fileName = $"PAYROLL_BANK_FILE_{batch.Period}.txt";

            return File(fileBytes, "text/plain", fileName);
        }

        #endregion

        #region Step 5: Mark Bank File Sent
        public IActionResult OnPostMarkBankFileSent(int batchId)
        {
            var batch = MockDb.Batches.FirstOrDefault(b => b.Id == batchId);
            if (batch != null && batch.Status == "Bank File Generated")
            {
                batch.Status = "Bank File Sent";
                TempData["Toast"] = "Bank file marked as uploaded to corporate banking portal.";
            }
            return RedirectToPage();
        }
        #endregion

        #region Step 6: Mark Paid & Release Payslips
        public IActionResult OnPostMarkPaid(int batchId)
        {
            var batch = MockDb.Batches.FirstOrDefault(b => b.Id == batchId);
            if (batch != null && batch.Status == "Bank File Sent")
            {
                batch.Status = "Paid";
                batch.PaidDate = DateTime.Now;
                TempData["Toast"] = "Payroll finalized! Funds marked as Paid and payslips published.";
            }
            return RedirectToPage();
        }
        #endregion

        #region Record Adjustments
        public IActionResult OnPostPrepareEdit(int recordId)
        {
            LoadCurrentBatch();
            var record = Records.FirstOrDefault(r => r.Id == recordId);
            if (record != null && (CurrentBatch?.Status == "Calculated" || CurrentBatch?.Status == "Validated"))
            {
                EditForm = new EditRecordForm
                {
                    RecordId = record.Id,
                    EmployeeName = record.EmployeeName,
                    Allowances = record.Allowances,
                    Deductions = record.Deductions
                };
            }
            return Page();
        }

        public IActionResult OnPostUpdateRecord()
        {
            var record = MockDb.Records.FirstOrDefault(r => r.Id == EditForm.RecordId);
            if (record != null)
            {
                var batch = MockDb.Batches.FirstOrDefault(b => b.Id == record.BatchId);
                if (batch != null && (batch.Status == "Calculated" || batch.Status == "Validated"))
                {
                    record.Allowances = EditForm.Allowances;
                    record.Deductions = EditForm.Deductions;

                    // Reset to Calculated if modified after validation
                    if (batch.Status == "Validated") batch.Status = "Calculated";

                    TempData["Toast"] = $"Updated figures for {record.EmployeeName}.";
                }
            }
            return RedirectToPage();
        }
        #endregion

        private void LoadCurrentBatch()
        {
            CurrentBatch = MockDb.Batches.OrderByDescending(b => b.Id).FirstOrDefault();
            if (CurrentBatch != null)
            {
                Records = MockDb.Records.Where(r => r.BatchId == CurrentBatch.Id).ToList();
            }
        }

        private void RunValidationCheck()
        {
            ValidationErrors.Clear();
            if (CurrentBatch == null) return;

            foreach (var r in Records)
            {
                if (r.NetPay <= 0)
                {
                    ValidationErrors.Add($"[Error] {r.EmployeeName} has zero or negative net pay (RM {r.NetPay:N2}).");
                }
                if (string.IsNullOrWhiteSpace(r.BankAccountNumber))
                {
                    ValidationErrors.Add($"[Warning] {r.EmployeeName} is missing bank account details.");
                }
            }
        }
    }

    // --- Models ---
    public class EditRecordForm
    {
        public int RecordId { get; set; }
        public string EmployeeName { get; set; }
        public decimal Allowances { get; set; }
        public decimal Deductions { get; set; }
    }

    public class PayrollBatch
    {
        public int Id { get; set; }
        public string Period { get; set; }
        public string Status { get; set; } // "Calculated", "Validated", "Approved", "Bank File Generated", "Bank File Sent", "Paid"
        public DateTime? PaidDate { get; set; }
    }

    public class PayrollRecord
    {
        public int Id { get; set; }
        public int BatchId { get; set; }
        public int EmployeeId { get; set; }
        public string EmployeeName { get; set; }
        public string BankAccountNumber { get; set; }
        public decimal BaseSalary { get; set; }
        public decimal Allowances { get; set; }
        public decimal Deductions { get; set; }
        public decimal NetPay => BaseSalary + Allowances - Deductions;
    }

    // --- Static Mock DB ---
    public static class MockDb
    {
        public static List<PayrollBatch> Batches = new();
        public static List<PayrollRecord> Records = new();
        public static List<dynamic> Employees = new List<dynamic>
        {
            new { Id = 1, Name = "Aiman Yusof", BankAccount = "MY1234567890", BaseSalary = 18000.00m },
            new { Id = 2, Name = "Nur Aina", BankAccount = "MY9876543210", BaseSalary = 9500.00m },
            new { Id = 4, Name = "Kumar Selvam", BankAccount = "a", BaseSalary = 2800.00m }
        };
    }
}