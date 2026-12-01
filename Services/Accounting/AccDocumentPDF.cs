using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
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
                    page.DefaultTextStyle(x => x.FontSize(9).FontFamily(PdfFonts.Families));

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
                                                .Text(Loc.T(info.Label).ToUpperInvariant())
                                                .Bold()
                                                .FontSize(16);
                                            c.Item().AlignRight().Text(doc.DocNo).Bold();
                                            if (doc.Status == "Draft")
                                                c.Item()
                                                    .AlignRight()
                                                    .Text(Loc.T("DRAFT"))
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
                                                .Text(Loc.T(info.ContactLabel).ToUpperInvariant())
                                                .FontSize(7)
                                                .FontColor(Colors.Grey.Darken1);
                                            c.Item().Text(contact?.Name ?? "").Bold();
                                            if (!string.IsNullOrWhiteSpace(contact?.Address))
                                                c.Item().Text(contact!.Address!);
                                            if (!string.IsNullOrWhiteSpace(contact?.ContactPerson))
                                                c.Item().Text(Loc.T("Attn: {0}", contact!.ContactPerson));
                                            var reach = string.Join(
                                                " · ",
                                                new[] { contact?.Phone, contact?.Email }.Where(s =>
                                                    !string.IsNullOrWhiteSpace(s)
                                                )
                                            );
                                            if (reach.Length > 0)
                                                c.Item().Text(reach);
                                            if (!string.IsNullOrWhiteSpace(contact?.TaxNo))
                                                c.Item().Text(Loc.T("Tax no: {0}", contact!.TaxNo));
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
                                            Meta(Loc.T(info.DateLabel), D(doc.IssueDate));
                                            Meta(
                                                Loc.T(info.DueLabel),
                                                doc.DueDate.HasValue ? D(doc.DueDate.Value) : null
                                            );
                                            Meta(Loc.T(info.ReferenceLabel), doc.ReferenceNo);
                                            Meta(Loc.T("Currency"), doc.Currency);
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
                                        h.Cell().Element(Head).Text(Loc.T("Description")).Bold();
                                        h.Cell().Element(Head).AlignRight().Text(Loc.T("Qty")).Bold();
                                        h.Cell().Element(Head).Text(Loc.T("Unit")).Bold();
                                        if (prices)
                                        {
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text(Loc.T("Unit price"))
                                                .Bold();
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text(Loc.T("Disc %"))
                                                .Bold();
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text(Loc.T("Tax %"))
                                                .Bold();
                                            h.Cell()
                                                .Element(Head)
                                                .AlignRight()
                                                .Text(Loc.T("Amount"))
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
                                                Total(Loc.T("Subtotal"), doc.Subtotal);
                                                Total(Loc.T("Discount"), doc.DiscountTotal);
                                                Total(Loc.T("Tax"), doc.TaxTotal);
                                                Total(Loc.T("Total"), doc.Total, true);
                                            });
                                    });
                            }

                            if (!string.IsNullOrWhiteSpace(doc.Notes))
                            {
                                col.Item().PaddingTop(14).Text(Loc.T("Notes")).Bold();
                                col.Item().Text(doc.Notes);
                            }
                            if (!string.IsNullOrWhiteSpace(doc.Terms))
                            {
                                col.Item().PaddingTop(10).Text(Loc.T("Terms and conditions")).Bold();
                                col.Item().Text(doc.Terms);
                            }
                        });

                    page.Footer()
                        .AlignCenter()
                        .Text(t =>
                        {
                            t.DefaultTextStyle(x => x.FontSize(8).FontColor(Colors.Grey.Darken1));
                            t.Span(doc.DocNo + " · " + Loc.T("Page") + " ");
                            t.CurrentPageNumber();
                            t.Span(" " + Loc.T("of") + " ");
                            t.TotalPages();
                        });
                })
            )
            .GeneratePdf();
    }
}
