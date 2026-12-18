using HrmsLogin.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsLogin.Services;

public static class LeaveRecordPdf
{
    public static byte[] Render(
        string companyName,
        string period,
        string employeeFilter,
        IReadOnlyList<LeaveApplication> rows,
        decimal approvedDays
    )
    {
        // Harmless if you already set this at startup.
        QuestPDF.Settings.License = LicenseType.Community;

        static IContainer HeaderCell(IContainer c) => c.Background(Colors.Grey.Lighten3).Padding(4);

        static IContainer BodyCell(IContainer c) =>
            c.BorderBottom(0.5f)
                .BorderColor(Colors.Grey.Lighten1)
                .PaddingVertical(4)
                .PaddingHorizontal(3);

        return Document
            .Create(doc =>
                doc.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(30);
                    page.DefaultTextStyle(x => x.FontSize(9));

                    page.Header()
                        .Column(col =>
                        {
                            col.Item().Text("Leave Records").FontSize(16).SemiBold();
                            col.Item().Text(companyName);
                            col.Item().Text($"Period: {period}    Employee: {employeeFilter}");
                        });

                    page.Content()
                        .PaddingVertical(10)
                        .Column(col =>
                        {
                            if (rows.Count == 0)
                            {
                                col.Item().Text("No leave records for the selected filters.");
                                return;
                            }

                            col.Item()
                                .Table(table =>
                                {
                                    table.ColumnsDefinition(c =>
                                    {
                                        c.RelativeColumn(2.2f); // employee
                                        c.RelativeColumn(1.8f); // dates
                                        c.RelativeColumn(1.6f); // type
                                        c.ConstantColumn(40); // days
                                        c.RelativeColumn(3f); // reason
                                        c.RelativeColumn(1.2f); // status
                                        c.RelativeColumn(2.5f); // approver note
                                    });

                                    table.Header(h =>
                                    {
                                        h.Cell().Element(HeaderCell).Text("Employee").SemiBold();
                                        h.Cell().Element(HeaderCell).Text("Dates").SemiBold();
                                        h.Cell().Element(HeaderCell).Text("Type").SemiBold();
                                        h.Cell()
                                            .Element(HeaderCell)
                                            .AlignRight()
                                            .Text("Days")
                                            .SemiBold();
                                        h.Cell().Element(HeaderCell).Text("Reason").SemiBold();
                                        h.Cell().Element(HeaderCell).Text("Status").SemiBold();
                                        h.Cell()
                                            .Element(HeaderCell)
                                            .Text("Approver note")
                                            .SemiBold();
                                    });

                                    foreach (var r in rows)
                                    {
                                        var dates =
                                            r.FromDate.Date == r.ToDate.Date
                                                ? r.FromDate.ToString("dd MMM yyyy")
                                                : $"{r.FromDate:dd MMM yyyy} - {r.ToDate:dd MMM yyyy}";

                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .Column(c =>
                                            {
                                                c.Item().Text(r.EmployeeName ?? "").SemiBold();
                                                if (!string.IsNullOrWhiteSpace(r.EmployeePosition))
                                                    c.Item()
                                                        .Text(r.EmployeePosition)
                                                        .FontSize(8)
                                                        .FontColor(Colors.Grey.Darken1);
                                            });
                                        table.Cell().Element(BodyCell).Text(dates);
                                        table.Cell().Element(BodyCell).Text(r.LeaveType ?? "");
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .AlignRight()
                                            .Text(r.Days.ToString("0.##"));
                                        table.Cell().Element(BodyCell).Text(r.Reason ?? "");
                                        table.Cell().Element(BodyCell).Text(r.Status ?? "");
                                        table
                                            .Cell()
                                            .Element(BodyCell)
                                            .Text(
                                                string.IsNullOrWhiteSpace(r.ApproverComment)
                                                    ? "-"
                                                    : r.ApproverComment
                                            );
                                    }
                                });

                            col.Item()
                                .PaddingTop(8)
                                .AlignRight()
                                .Text(t =>
                                {
                                    t.Span($"{rows.Count} record(s)    ");
                                    t.Span($"Approved leave days: {approvedDays:0.##}").SemiBold();
                                });
                        });

                    page.Footer()
                        .Row(row =>
                        {
                            row.RelativeItem()
                                .Text($"Generated {DateTime.Now:dd MMM yyyy HH:mm}")
                                .FontSize(8)
                                .FontColor(Colors.Grey.Darken1);
                            row.RelativeItem()
                                .AlignRight()
                                .Text(t =>
                                {
                                    t.Span("Page ");
                                    t.CurrentPageNumber();
                                    t.Span(" of ");
                                    t.TotalPages();
                                });
                        });
                })
            )
            .GeneratePdf();
    }
}
