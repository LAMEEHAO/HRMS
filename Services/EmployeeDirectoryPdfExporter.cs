using System.Globalization;
using System.Text;

namespace HrmsLogin.Services;

public sealed record EmployeeDirectoryPdfRow(
    string EmployeeNumber,
    string FullName,
    string WorkEmail,
    string Department,
    string Branch,
    string Position,
    string JobGrade,
    string EmploymentType,
    string JoinDate,
    string Status,
    bool IsActive);

public sealed record EmployeeDirectoryPdfRequest(
    string CompanyCode,
    string CompanyName,
    string SystemName,
    string ScopeLabel,
    string FilterLabel,
    string GeneratedAt,
    IReadOnlyList<EmployeeDirectoryPdfRow> Rows);

/// <summary>
/// Produces a compact, dependency-free PDF report. Using the PDF standard fonts
/// keeps export startup fast and makes the report portable across deployments.
/// </summary>
public static class EmployeeDirectoryPdfExporter
{
    private const double PageWidth = 842;
    private const double PageHeight = 595;
    private const double Margin = 28;
    private const double HeaderBottom = 150;
    private const double FooterTop = 557;
    private const double TableHeaderHeight = 27;
    private const double RowHeight = 31;
    private static readonly double[] ColumnWidths = [62, 177, 151, 151, 109, 70, 66];
    private static readonly string[] Headers =
        ["EMPLOYEE ID", "EMPLOYEE", "DEPARTMENT / SITE", "POSITION / GRADE", "EMPLOYMENT TYPE", "JOIN DATE", "STATUS"];

    public static byte[] Build(EmployeeDirectoryPdfRequest request)
    {
        var rowsPerPage = Math.Max(1, (int)Math.Floor((FooterTop - HeaderBottom - TableHeaderHeight) / RowHeight));
        var pageCount = Math.Max(1, (int)Math.Ceiling(request.Rows.Count / (double)rowsPerPage));
        var streams = new List<byte[]>(pageCount);
        for (var index = 0; index < pageCount; index++)
        {
            var rows = request.Rows.Skip(index * rowsPerPage).Take(rowsPerPage).ToList();
            streams.Add(Encoding.Latin1.GetBytes(BuildPage(request, rows, index + 1, pageCount)));
        }

        return WriteDocument(request, streams);
    }

    private static string BuildPage(
        EmployeeDirectoryPdfRequest request,
        IReadOnlyList<EmployeeDirectoryPdfRow> rows,
        int pageNumber,
        int pageCount)
    {
        var pdf = new StringBuilder(12000);
        Text(pdf, "EMPLOYEE DIRECTORY", 8, true, Blue, Margin, 35);
        Text(pdf, request.CompanyName, 19, true, Ink, Margin, 58);
        Text(pdf, request.ScopeLabel, 9, false, Muted, Margin, 78);
        Text(pdf, $"Generated {request.GeneratedAt}", 8, false, Muted, PageWidth - Margin, 36, TextAlign.Right);
        Text(pdf, $"{request.Rows.Count} employee{(request.Rows.Count == 1 ? string.Empty : "s")}", 10, true, Ink,
            PageWidth - Margin, 54, TextAlign.Right);

        FillRectangle(pdf, FilterBackground, Margin, 96, PageWidth - (2 * Margin), 24);
        Text(pdf, Fit(request.FilterLabel, 8, PageWidth - (2 * Margin) - 20), 8, false, Body, Margin + 10, 112);

        var x = Margin;
        for (var column = 0; column < Headers.Length; column++)
        {
            FillRectangle(pdf, TableHeader, x, HeaderBottom, ColumnWidths[column], TableHeaderHeight);
            Text(pdf, Headers[column], 7, true, HeaderText, x + 6, HeaderBottom + 18);
            x += ColumnWidths[column];
        }
        Line(pdf, TableBorder, Margin, HeaderBottom + TableHeaderHeight, PageWidth - Margin, HeaderBottom + TableHeaderHeight, 0.7);

        if (rows.Count == 0)
        {
            Text(pdf, "No employees match the selected filters.", 9, false, Muted,
                PageWidth / 2, HeaderBottom + 58, TextAlign.Center);
        }
        else
        {
            for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                var row = rows[rowIndex];
                var top = HeaderBottom + TableHeaderHeight + (rowIndex * RowHeight);
                if (rowIndex % 2 == 1)
                    FillRectangle(pdf, AlternatingRow, Margin, top, PageWidth - (2 * Margin), RowHeight);
                Line(pdf, TableBorder, Margin, top + RowHeight, PageWidth - Margin, top + RowHeight, 0.5);

                x = Margin;
                Cell(pdf, row.EmployeeNumber, null, x, top, ColumnWidths[0]); x += ColumnWidths[0];
                Cell(pdf, row.FullName, row.WorkEmail, x, top, ColumnWidths[1]); x += ColumnWidths[1];
                Cell(pdf, row.Department, row.Branch, x, top, ColumnWidths[2]); x += ColumnWidths[2];
                Cell(pdf, row.Position, row.JobGrade, x, top, ColumnWidths[3]); x += ColumnWidths[3];
                Cell(pdf, row.EmploymentType, null, x, top, ColumnWidths[4]); x += ColumnWidths[4];
                Cell(pdf, row.JoinDate, null, x, top, ColumnWidths[5]); x += ColumnWidths[5];
                Cell(pdf, row.Status, null, x, top, ColumnWidths[6], row.IsActive ? Active : Inactive);
            }
        }

        Line(pdf, TableBorder, Margin, FooterTop, PageWidth - Margin, FooterTop, 0.7);
        Text(pdf, $"{request.SystemName} - {request.CompanyCode}", 7, false, Muted, Margin, FooterTop + 12);
        Text(pdf, $"Page {pageNumber} of {pageCount}", 7, false, Muted,
            PageWidth - Margin, FooterTop + 12, TextAlign.Right);
        return pdf.ToString();
    }

    private static void Cell(
        StringBuilder pdf,
        string primary,
        string? secondary,
        double x,
        double top,
        double width,
        Rgb? color = null)
    {
        var available = width - 12;
        if (string.IsNullOrWhiteSpace(secondary))
        {
            Text(pdf, Fit(primary, 8, available), 8, true, color ?? Ink, x + 6, top + 20);
            return;
        }

        Text(pdf, Fit(primary, 8, available), 8, true, color ?? Ink, x + 6, top + 14);
        Text(pdf, Fit(secondary, 7, available), 7, false, Muted, x + 6, top + 25);
    }

    private static byte[] WriteDocument(EmployeeDirectoryPdfRequest request, IReadOnlyList<byte[]> streams)
    {
        var objectCount = 4 + (streams.Count * 2);
        var objects = new byte[objectCount + 1][];
        objects[1] = Bytes("<< /Type /Catalog /Pages 2 0 R >>");
        var pageReferences = string.Join(' ', Enumerable.Range(0, streams.Count).Select(index => $"{5 + (index * 2)} 0 R"));
        objects[2] = Bytes($"<< /Type /Pages /Kids [{pageReferences}] /Count {streams.Count} >>");
        objects[3] = Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        objects[4] = Bytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");

        for (var index = 0; index < streams.Count; index++)
        {
            var pageId = 5 + (index * 2);
            var contentId = pageId + 1;
            objects[pageId] = Bytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {Number(PageWidth)} {Number(PageHeight)}] "
                + $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentId} 0 R >>");
            objects[contentId] = Concat(Bytes($"<< /Length {streams[index].Length} >>\nstream\n"), streams[index], Bytes("\nendstream"));
        }

        using var output = new MemoryStream();
        Write(output, "%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
        var offsets = new long[objectCount + 1];
        for (var id = 1; id <= objectCount; id++)
        {
            offsets[id] = output.Position;
            Write(output, $"{id} 0 obj\n");
            output.Write(objects[id]);
            Write(output, "\nendobj\n");
        }

        var xref = output.Position;
        Write(output, $"xref\n0 {objectCount + 1}\n0000000000 65535 f \n");
        for (var id = 1; id <= objectCount; id++)
            Write(output, $"{offsets[id]:0000000000} 00000 n \n");
        Write(output, $"trailer\n<< /Size {objectCount + 1} /Root 1 0 R /Info << /Title ({Escape($"Employee Directory - {request.CompanyName}")}) "
            + $"/Creator ({Escape(request.SystemName)}) >> >>\nstartxref\n{xref}\n%%EOF");
        return output.ToArray();
    }

    private static void Text(StringBuilder pdf, string value, double size, bool bold, Rgb color,
        double x, double top, TextAlign align = TextAlign.Left)
    {
        var adjustedX = align switch
        {
            TextAlign.Right => x - ApproximateWidth(value, size),
            TextAlign.Center => x - (ApproximateWidth(value, size) / 2),
            _ => x
        };
        pdf.Append("BT /").Append(bold ? "F2" : "F1").Append(' ').Append(Number(size)).Append(" Tf ")
            .Append(color.Command).Append(' ').Append(Number(adjustedX)).Append(' ')
            .Append(Number(PageHeight - top)).Append(" Td (").Append(Escape(value)).Append(") Tj ET\n");
    }

    private static void FillRectangle(StringBuilder pdf, Rgb color, double x, double top, double width, double height) =>
        pdf.Append(color.Command).Append(' ').Append(Number(x)).Append(' ').Append(Number(PageHeight - top - height))
            .Append(' ').Append(Number(width)).Append(' ').Append(Number(height)).Append(" re f\n");

    private static void Line(StringBuilder pdf, Rgb color, double x1, double top1, double x2, double top2, double width) =>
        pdf.Append(color.StrokeCommand).Append(' ').Append(Number(width)).Append(" w ")
            .Append(Number(x1)).Append(' ').Append(Number(PageHeight - top1)).Append(" m ")
            .Append(Number(x2)).Append(' ').Append(Number(PageHeight - top2)).Append(" l S\n");

    private static string Fit(string value, double size, double width)
    {
        if (ApproximateWidth(value, size) <= width) return value;
        const string suffix = "...";
        var text = value;
        while (text.Length > 1 && ApproximateWidth(text + suffix, size) > width)
            text = text[..^1];
        return text.TrimEnd() + suffix;
    }

    private static double ApproximateWidth(string value, double size) => value.Sum(character =>
        character is 'i' or 'l' or 'I' or ' ' ? size * 0.28 : character is 'W' or 'M' ? size * 0.78 : size * 0.52);

    private static string Escape(string value)
    {
        var printable = new string(value.Select(character =>
            char.IsControl(character) ? ' ' : character).ToArray());
        var safe = Encoding.Latin1.GetString(Encoding.Latin1.GetBytes(printable));
        return safe.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static byte[] Bytes(string value) => Encoding.Latin1.GetBytes(value);
    private static byte[] Concat(params byte[][] chunks)
    {
        var result = new byte[chunks.Sum(chunk => chunk.Length)];
        var offset = 0;
        foreach (var chunk in chunks)
        {
            Buffer.BlockCopy(chunk, 0, result, offset, chunk.Length);
            offset += chunk.Length;
        }
        return result;
    }

    private static void Write(Stream stream, string value) => stream.Write(Bytes(value));

    private enum TextAlign { Left, Center, Right }
    private readonly record struct Rgb(double Red, double Green, double Blue)
    {
        public string Command => $"{Number(Red)} {Number(Green)} {Number(Blue)} rg";
        public string StrokeCommand => $"{Number(Red)} {Number(Green)} {Number(Blue)} RG";
    }

    private static readonly Rgb Ink = new(0.09, 0.13, 0.20);
    private static readonly Rgb Body = new(0.27, 0.31, 0.40);
    private static readonly Rgb Muted = new(0.40, 0.44, 0.52);
    private static readonly Rgb Blue = new(0.28, 0.35, 0.91);
    private static readonly Rgb FilterBackground = new(0.95, 0.95, 1.00);
    private static readonly Rgb TableHeader = new(0.91, 0.93, 0.97);
    private static readonly Rgb HeaderText = new(0.31, 0.35, 0.43);
    private static readonly Rgb AlternatingRow = new(0.97, 0.98, 0.99);
    private static readonly Rgb TableBorder = new(0.89, 0.90, 0.94);
    private static readonly Rgb Active = new(0.07, 0.54, 0.33);
    private static readonly Rgb Inactive = new(0.63, 0.27, 0.24);
}
