using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class PayslipSqlIntegrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Concurrent_generation_and_publication_keep_one_payslip()
    {
        await using var seed = fixture.NewContext();
        var employee = new Employee { CompanyId = 1, FullName = "Test employee", IsActive = true };
        var run = new PayrollRun { CompanyId = 1, PayPeriod = "2026-01", Status = "Bank File Sent" };
        seed.AddRange(employee, run);
        await seed.SaveChangesAsync();
        var user = new UserAccount
        {
            EmployeeId = employee.Id, Email = "payslip-lock-test@example.invalid", IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        seed.AddRange(user, new PayrollItem { EmployeeId = employee.Id, PayrollRunId = run.PayrollRunID, NetSalary = 2500m });
        await seed.SaveChangesAsync();

        await using var publisher = fixture.NewContext();
        await using var generator = fixture.NewContext();
        var publicationInsideLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePublication = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publish = PayslipWriteLock.RunAsync(publisher, run.PayrollRunID, async token =>
        {
            publisher.Payslips.Add(new Payslip { EmployeeID = employee.Id, PayrollRunID = run.PayrollRunID, NetPay = 2500m });
            await publisher.SaveChangesAsync(token);
            publicationInsideLock.SetResult();
            await releasePublication.Task.WaitAsync(token);
            return "published";
        }, default);
        await publicationInsideLock.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var page = PayslipTestPage.Create(generator, userId: user.Id);
        var generate = page.OnPostGeneratePayslipAsync(default);
        releasePublication.SetResult();

        Assert.Equal("published", await publish);
        Assert.IsType<RedirectToPageResult>(await generate);
        Assert.NotNull(page.TempData["Info"]);
        Assert.Equal(1, await seed.Payslips.CountAsync(slip =>
            slip.EmployeeID == employee.Id && slip.PayrollRunID == run.PayrollRunID));
    }

    [Fact]
    public async Task Employee_with_permission_can_view_and_download_only_their_available_payslip()
    {
        await using var db = fixture.NewContext();
        var employee = new Employee { CompanyId = 1, FullName = "Payslip owner", IsActive = true };
        var colleague = new Employee { CompanyId = 1, FullName = "Other employee", IsActive = true };
        var paid = new PayrollRun { CompanyId = 1, PayPeriod = "2026-02", Status = "Paid" };
        var draft = new PayrollRun { CompanyId = 1, PayPeriod = "2026-03", Status = "Draft" };
        var outsideCompany = new PayrollRun { CompanyId = 2, PayPeriod = "2026-02", Status = "Paid" };
        db.AddRange(employee, colleague, paid, draft, outsideCompany);
        await db.SaveChangesAsync();
        var user = new UserAccount
        {
            EmployeeId = employee.Id, Email = "payslip-view-test@example.invalid", IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
        };
        var own = new Payslip { EmployeeID = employee.Id, PayrollRunID = paid.PayrollRunID, NetPay = 2500m };
        var other = new Payslip { EmployeeID = colleague.Id, PayrollRunID = paid.PayrollRunID };
        var unpublished = new Payslip { EmployeeID = employee.Id, PayrollRunID = draft.PayrollRunID };
        var foreign = new Payslip { EmployeeID = employee.Id, PayrollRunID = outsideCompany.PayrollRunID };
        db.AddRange(user, own, other, unpublished, foreign);
        await db.SaveChangesAsync();

        var page = PayslipTestPage.Create(db, userId: user.Id);
        var details = Assert.IsType<JsonResult>(await page.OnGetDetailsAsync(own.PayslipID, default));
        Assert.Equal(2500m, Assert.IsType<HrmsLogin.Pages.Payroll.PayslipModel.PayslipDetails>(details.Value).NetPay);
        var pdf = Assert.IsType<FileContentResult>(await page.OnGetDownloadPdfAsync(own.PayslipID, default));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf.FileContents, 0, 4));

        foreach (var inaccessible in new[] { other, unpublished, foreign })
        {
            Assert.IsType<NotFoundResult>(await page.OnGetDetailsAsync(inaccessible.PayslipID, default));
            Assert.IsType<NotFoundResult>(await page.OnGetDownloadPdfAsync(inaccessible.PayslipID, default));
        }
    }
}
