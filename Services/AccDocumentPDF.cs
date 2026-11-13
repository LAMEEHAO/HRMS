using HrmsLogin.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace HrmsLogin.Services;

public static class AccDocumentPdf
{
    public static byte[] Build(
        AccDocument doc,
        AccDocTypeInfo info,
        AccContact? contact,
        Company? company
    )
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var lines = doc.Lines.OrderBy(l => l.LineNumber).ToList();
        string D(DateTime d) => d.ToString("dd MMM yyyy");
        string M(decimal v) => $"{doc.Currency} {v:N2}";
        var prices = doc.DocType != AccDocTypes.Rfq;

        return Document
            .Create(container =>
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(36);
                    page.DefaultTextStyle(x => x.FontSize(9));

                    page.Header()
                        .Column(col =>
                        {
                            col.Item()
                                .Row(row =>
                                {
                                    row.RelativeItem()
                                        .Column(c =>
                                        {
                                            c.Item()
                                                .Text(company?.CompanyName ?? "")
                                                .Bold()
                                                .FontSize(14);
                                            if (!string.IsNullOrWhiteSpace(company?.Address))
                                                c.Item()
                                                    .Text(company!.Address!)
                                                    .FontSize(8)
                                                    .FontColor(Colors.Grey.Darken1);
                                            var reach = string.Join(
                                                " · ",
                                                new[] { company?.Phone, company?.Email }.Where(s =>
                                                    !string.IsNullOrWhiteSpace(s)
                                                )
                                            );
                                            if (reach.Length > 0)
                                                c.Item()
                                                    .Text(reach)
                                                    .FontSize(8)
                                                    .FontColor(Colors.Grey.Darken1);
                                        });
                                    row.ConstantItem(190)
                                        .Column(c =>
                                        {
                                            c.Item()
                                                .AlignRight()
                                                .Text(info.Label.ToUpperInvariant())
                                                .Bold()
                                                .FontSize(16);
                                            c.Item().AlignRight().Text(doc.DocNo).Bold();
                                            if (doc.Status == "Draft")
                                                c.Item()
                                                    .AlignRight()
                                                    .Text("DRAFT")
                                                    .Bold()
                                                    .FontColor(Colors.Red.Darken2);
                                        });
                                });
                            col.Item().PaddingVertical(8).LineHorizontal(0.5f);
                        });

                    page.Content()
                        .Column(col =>
                        {
                            col.Item()
                                .Row(row =>
                                {
                                    row.RelativeItem()
                                        .Column(c =>
                                        {
                                            c.Item()
                                                .Text(info.ContactLabel.ToUpperInvariant())
                                                .FontSize(7)
                                                .FontColor(Colors.Grey.Darken1);
                                            c.Item().Text(contact?.Name ?? "").Bold();
                                            if (!string.IsNullOrWhiteSpace(contact?.Address))
                                                c.Item().Text(contact!.Address!);
                                            if (!string.IsNullOrWhiteSpace(contact?.ContactPerson))
                                                c.Item().Text("Attn: " + contact!.ContactPerson);
                                            var reach = string.Join(
                                                " · ",
                                                new[] { contact?.Phone, contact?.Email }.Where(s =>
                                                    !string.IsNullOrWhiteSpace(s)
                                                )
                                            );
                                            if (reach.Length > 0)
                                                c.Item().Text(reach);
                                            if (!string.IsNullOrWhiteSpace(contact?.TaxNo))
                                                c.Item().Text("Tax no: " + contact!.TaxNo);
                                        });

                                    row.ConstantItem(220)
                                        .Column(c =>
                                        {
                                            void Meta(string label, string? value)
                                            {
                                                if (string.IsNullOrWhiteSpace(value))
                                                    return;
                                                c.Item()
                                                    .Row(r =>
                                                    {
                                                        r.RelativeItem()
                                                            .Text(label)
                                                            .FontColor(Colors.Grey.Darken1);
                                                        r.ConstantItem(110)
                                                            .AlignRight()
                                                            .Text(value);
                                                    });
                                            }
                                            Meta(info.DateLabel, D(doc.IssueDate));
                                            Meta(
                                                info.DueLabel,
                                                doc.DueDate.HasValue ? D(doc.DueDate.Value) : null
                                            );
                                            Meta(info.ReferenceLabel, doc.ReferenceNo);
                                            Meta("Currency", doc.Currency);
                                        });
                                });

                            col.Item()
                                .PaddingTop(14)
                                .Table(table =>
                                {
                                    table.ColumnsDefinition(c =>
                                    {
                                        c.ConstantColumn(22);
                                        c.RelativeColumn(4);
                                        c.ConstantColumn(40);
                                        c.ConstantColumn(36);

                                        if (prices)
                                        {
                                            c.ConstantColumn(62);
                                            c.ConstantColumn(36);
                                            c.ConstantColumn(36);
                                            c.ConstantColumn(70);
                                        }
                                    });

                                    IContainer Head(IContainer x) =>
                                        x.Background(Colors.Grey.Lighten3).Border(0.5f).Padding(4);
                                    IContainer Body(IContainer x) => x.Border(0.5f).Padding(4);

                                    table.Header(h =>
                                    {
                                        h.Cell().Element(Head).Text("#").Bold();
                                        h.Cell().Element(Head).Text("Description").Bold();
                                        h.Cell().Element(Head).AlignRight().Text("Qty").Bold();
                                        h.Cell().Element(Head).Text("Unit").Bold();
                                        if (prices)
                                        {
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text("Unit price")
                                                .Bold();
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text("Disc %")
                                                .Bold();
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text("Tax %")
                                                .Bold();
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text("Amount")
                                                .Bold();
                                        }
                                    });

                                    foreach (var l in lines)
                                    {
                                        table.Cell().Element(Body).Text(l.LineNumber.ToString());

                                        table.Cell().Element(Body).Text(l.Description);

                                        table
                                            .Cell()
                                            .Element(Body)
                                            .AlignRight()
                                            .Text(l.Quantity.ToString("0.####"));

                                        table.Cell().Element(Body).Text(l.Unit ?? "");

                                        if (prices)
                                        {
                                            table
                                                .Cell()
                                                .Element(Body)
                                                .AlignRight()
                                                .Text(l.UnitPrice.ToString("N2"));

                                            table
                                                .Cell()
                                                .Element(Body)
                                                .AlignRight()
                                                .Text(l.DiscountPercent.ToString("0.##"));

                                            table
                                                .Cell()
                                                .Element(Body)
                                                .AlignRight()
                                                .Text(l.TaxPercent.ToString("0.##"));

                                            table
                                                .Cell()
                                                .Element(Body)
                                                .AlignRight()
                                                .Text(l.LineTotal.ToString("N2"));
                                        }
                                    }
                                });
                            if (prices)
                            {
                                col.Item()
                                    .PaddingTop(8)
                                    .Row(row =>
                                    {
                                        row.RelativeItem();
                                        row.ConstantItem(220)
                                            .Column(c =>
                                            {
                                                void Total(
                                                    string label,
                                                    decimal v,
                                                    bool bold = false
                                                ) =>
                                                    c.Item()
                                                        .Row(r =>
                                                        {
                                                            var a = r.RelativeItem().Text(label);
                                                            var b = r.ConstantItem(120)
                                                                .AlignRight()
                                                                .Text(M(v));
                                                            if (bold)
                                                            {
                                                                a.Bold();
                                                                b.Bold();
                                                            }
                                                        });
                                                Total("Subtotal", doc.Subtotal);
                                                Total("Discount", doc.DiscountTotal);
                                                Total("Tax", doc.TaxTotal);
                                                Total("Total", doc.Total, true);
                                            });
                                    });
                            }

                            if (!string.IsNullOrWhiteSpace(doc.Notes))
                            {
                                col.Item().PaddingTop(14).Text("Notes").Bold();
                                col.Item().Text(doc.Notes);
                            }
                            if (!string.IsNullOrWhiteSpace(doc.Terms))
                            {
                                col.Item().PaddingTop(10).Text("Terms and conditions").Bold();
                                col.Item().Text(doc.Terms);
                            }
                        });

                    page.Footer()
                        .AlignCenter()
                        .Text(t =>
                        {
                            t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                            t.Span($"{doc.DocNo} · Page ");
                            t.CurrentPageNumber();
                            t.Span(" of ");
                            t.TotalPages();
                        });
                })
            )
            .GeneratePdf();
    }
}
