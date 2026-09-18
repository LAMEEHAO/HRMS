using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using QuestPDF.Helpers;

namespace HQHRMS.Pages.Learning.Catalog.Certificates;

// Full certificate view + PDF download. Restricted to the learner who
// earned it — not a public "verify this certificate" page (that's a
// separate, not-yet-committed feature).
public class ViewModel : PageModel
{
    private readonly HrmsDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public ViewModel(HrmsDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public CertificateViewData Data { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var data = await LoadAsync(id);
        if (data is null) return RedirectToPage("./Index");

        Data = data;
        return Page();
    }

    public async Task<IActionResult> OnGetDownloadAsync(int id)
    {
        var data = await LoadAsync(id);
        if (data is null) return RedirectToPage("./Index");

        var pdfBytes = BuildCertificatePdf(data);
        return File(pdfBytes, "application/pdf", $"{data.CertificateCode}.pdf");
    }

    private async Task<CertificateViewData?> LoadAsync(int id)
    {
        var userId = _userManager.GetUserId(User)!;

        var cert = await _db.Certificates
            .Include(c => c.Enrollment!)
                .ThenInclude(e => e.Course!)
            .Include(c => c.Enrollment!)
                .ThenInclude(e => e.User!)
            .FirstOrDefaultAsync(c => c.CertificateID == id);

        if (cert is null || cert.Enrollment is null) return null;
        if (cert.Enrollment.UserId != userId) return null; // not this learner's certificate

        return new CertificateViewData
        {
            CertificateID = cert.CertificateID,
            LearnerName = cert.Enrollment.User?.FullName ?? "Employee",
            CourseTitle = cert.Enrollment.Course!.Title,
            CertificateCode = cert.CertificateCode,
            IssueDate = cert.IssueDate,
            ExpiryDate = cert.ExpiryDate,
            Status = IndexModel.ComputeStatus(cert.ExpiryDate),
        };
    }

    // Builds the downloadable PDF using the same data shown on screen.
    private static byte[] BuildCertificatePdf(CertificateViewData data)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontFamily("Georgia"));

                page.Content()
                    .Border(2).BorderColor("#c7d2fe")
                    .Padding(40)
                    .Column(col =>
                    {
                        col.Spacing(8);

                        col.Item().AlignCenter().Text("CERTIFICATE OF COMPLETION")
                            .FontSize(14).Bold().FontColor("#64748b");

                        col.Item().AlignCenter().Text("HQ HRMS Learning Management System")
                            .FontSize(10).FontColor("#94a3b8");

                        col.Item().PaddingTop(24).AlignCenter()
                            .Text("This certifies that").FontSize(12).FontColor("#64748b");

                        col.Item().AlignCenter()
                            .Text(data.LearnerName).FontSize(28).Bold().FontColor("#0f172a");

                        col.Item().AlignCenter()
                            .Text("has successfully completed").FontSize(12).FontColor("#64748b");

                        col.Item().PaddingTop(6).AlignCenter()
                            .Text(data.CourseTitle).FontSize(18).Bold().FontColor("#4f46e5");

                        col.Item().PaddingTop(36).Row(row =>
                        {
                            row.RelativeItem().Column(c =>
                            {
                                c.Item().Text("Issue Date").FontSize(9).FontColor("#94a3b8");
                                c.Item().Text(data.IssueDate.ToString("dd MMM yyyy")).FontSize(11).Bold();
                            });

                            row.RelativeItem().AlignCenter().Column(c =>
                            {
                                c.Item().AlignCenter().Text("_____________________").FontSize(11);
                                c.Item().AlignCenter().Text("Authorized Signature").FontSize(9).FontColor("#94a3b8");
                            });

                            row.RelativeItem().AlignRight().Column(c =>
                            {
                                c.Item().AlignRight().Text("Certificate ID").FontSize(9).FontColor("#94a3b8");
                                c.Item().AlignRight().Text(data.CertificateCode).FontSize(11).Bold();
                                if (data.ExpiryDate is DateTime exp)
                                {
                                    c.Item().AlignRight().PaddingTop(4)
                                        .Text($"Expires {exp:dd MMM yyyy}").FontSize(9).FontColor("#94a3b8");
                                }
                            });
                        });
                    });
            });
        }).GeneratePdf();
    }
}

public class CertificateViewData
{
    public int CertificateID { get; set; }
    public string LearnerName { get; set; } = string.Empty;
    public string CourseTitle { get; set; } = string.Empty;
    public string CertificateCode { get; set; } = string.Empty;
    public DateTime IssueDate { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public string? Status { get; set; }
}