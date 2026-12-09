using ClosedXML.Excel;

namespace Accommodation.Api.Reports.Renderers;

/// <summary>One worksheet per section plus a Summary sheet; typed cells so Excel can sort and sum. A right-to-left document gets right-to-left sheets.</summary>
public sealed class XlsxRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Xlsx;
    public string ContentType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public string Extension => ".xlsx";

    public byte[] Render(ReportDocument doc)
    {
        using var wb = new XLWorkbook();

        var used = new HashSet<string>();
        var summary = wb.AddWorksheet(SheetName(doc.Labels.Summary, used));
        summary.RightToLeft = doc.RightToLeft;
        var row = 1;
        if (doc.Company is not null)
        {
            summary.Cell(row, 1).Value = doc.Company;
            summary.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(11).Font.SetFontColor(XLColor.FromHtml("#1F4E79"));
            row++;
        }
        summary.Cell(row, 1).Value = doc.Title;
        summary.Cell(row, 1).Style.Font.SetBold().Font.SetFontSize(14);
        row++;
        if (doc.Subtitle is not null) summary.Cell(row++, 1).Value = doc.Subtitle;
        summary.Cell(row, 1).Value = doc.Labels.Generated;
        summary.Cell(row, 2).Value = doc.GeneratedAt.UtcDateTime;
        summary.Cell(row, 2).Style.DateFormat.Format = "yyyy-mm-dd hh:mm";
        summary.Cell(row, 3).Value = doc.GeneratedBy;
        row += 2;
        foreach (var f in doc.Facts)
        {
            summary.Cell(row, 1).Value = f.Key;
            summary.Cell(row, 1).Style.Font.SetBold();
            summary.Cell(row, 2).Value = f.Value;
            row++;
        }
        summary.Columns().AdjustToContents();

        foreach (var s in doc.Sections)
        {
            var ws = wb.AddWorksheet(SheetName(s.Title, used));
            ws.RightToLeft = doc.RightToLeft;
            for (var c = 0; c < s.Columns.Count; c++)
            {
                var cell = ws.Cell(1, c + 1);
                cell.Value = s.Columns[c].Header;
                cell.Style.Font.SetBold();
                cell.Style.Fill.SetBackgroundColor(XLColor.FromHtml("#E9ECEF"));
            }
            var r = 2;
            foreach (var data in s.Rows) WriteRow(ws, r++, data, s, bold: false);
            if (s.Footer is not null) WriteRow(ws, r, s.Footer, s, bold: true);

            ws.SheetView.FreezeRows(1);
            ws.RangeUsed()?.SetAutoFilter();
            ws.Columns().AdjustToContents(1, Math.Min(s.Rows.Count + 1, 200));
            foreach (var col in ws.ColumnsUsed()) if (col.Width > 60) col.Width = 60;
        }

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void WriteRow(IXLWorksheet ws, int r, object?[] data, ReportSection s, bool bold)
    {
        for (var c = 0; c < s.Columns.Count; c++)
        {
            var cell = ws.Cell(r, c + 1);
            var value = c < data.Length ? data[c] : null;
            var col = s.Columns[c];
            switch (value)
            {
                case null: break;
                case DateTimeOffset d: cell.Value = d.UtcDateTime; cell.Style.DateFormat.Format = ToExcelFormat(col.Format ?? "yyyy-MM-dd HH:mm"); break;
                case DateTime d: cell.Value = d; cell.Style.DateFormat.Format = ToExcelFormat(col.Format ?? "yyyy-MM-dd HH:mm"); break;
                case DateOnly d: cell.Value = d.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "yyyy-mm-dd"; break;
                case decimal m: cell.Value = m; cell.Style.NumberFormat.Format = col.Format ?? "#,##0.##"; break;
                case double m: cell.Value = m; cell.Style.NumberFormat.Format = col.Format ?? "#,##0.##"; break;
                case int i: cell.Value = i; break;
                case long i: cell.Value = i; break;
                default: cell.Value = ReportFormatting.Text(value, col); break;
            }
            if (bold) cell.Style.Font.SetBold();
            cell.Style.Alignment.Horizontal = col.Align switch
            {
                ReportAlign.Right => XLAlignmentHorizontalValues.Right,
                ReportAlign.Center => XLAlignmentHorizontalValues.Center,
                _ => XLAlignmentHorizontalValues.Left
            };
        }
    }

    /// <summary>.NET "HH:mm" → Excel "hh:mm" (Excel's hh is 24-hour unless AM/PM is present).</summary>
    private static string ToExcelFormat(string dotnet) => dotnet.Replace("HH", "hh").Replace("MM", "mm").Replace("M", "m").ToLowerInvariant();

    private static string SheetName(string title, HashSet<string> used)
    {
        var name = new string(title.Where(ch => !@"[]:*?/\".Contains(ch)).ToArray());
        if (name.Length == 0) name = "Sheet";
        if (name.Length > 31) name = name[..31];
        var candidate = name;
        for (var i = 2; !used.Add(candidate); i++) candidate = $"{name[..Math.Min(name.Length, 28)]} {i}";
        return candidate;
    }
}
