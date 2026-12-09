using System.Text;

namespace Accommodation.Api.Reports.Renderers;

/// <summary>UTF-8 CSV with BOM (opens correctly in Excel). Sections follow each other separated by a blank line.</summary>
public sealed class CsvRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Csv;
    public string ContentType => "text/csv; charset=utf-8";
    public string Extension => ".csv";

    public byte[] Render(ReportDocument doc)
    {
        var sb = new StringBuilder();
        if (doc.Company is not null) sb.AppendLine(Escape(doc.Company));
        sb.AppendLine(Escape(doc.Title) + (doc.Subtitle is null ? "" : "," + Escape(doc.Subtitle)));
        sb.AppendLine($"{Escape(doc.Labels.Generated)},{doc.GeneratedAt:yyyy-MM-dd HH:mm} UTC,{Escape(doc.GeneratedBy)}");
        foreach (var f in doc.Facts) sb.AppendLine($"{Escape(f.Key)},{Escape(f.Value)}");

        foreach (var s in doc.Sections)
        {
            sb.AppendLine();
            sb.AppendLine(Escape(s.Title));
            sb.AppendLine(string.Join(',', s.Columns.Select(c => Escape(c.Header))));
            foreach (var row in s.Rows) sb.AppendLine(Line(row, s));
            if (s.Footer is not null) sb.AppendLine(Line(s.Footer, s));
        }
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Line(object?[] row, ReportSection s) =>
        string.Join(',', s.Columns.Select((c, i) => Escape(ReportFormatting.Text(i < row.Length ? row[i] : null, c))));

    private static string Escape(string v) =>
        v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
}
