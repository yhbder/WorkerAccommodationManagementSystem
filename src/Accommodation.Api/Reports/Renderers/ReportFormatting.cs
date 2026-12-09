using System.Globalization;

namespace Accommodation.Api.Reports.Renderers;

internal static class ReportFormatting
{
    /// <summary>Text form of a cell, honouring the column's format string for dates and numbers.</summary>
    public static string Text(object? value, ReportColumn column) => value switch
    {
        null => "",
        string s => s,
        DateTimeOffset d => d.ToString(column.Format ?? "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DateTime d => d.ToString(column.Format ?? "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString(column.Format ?? "yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal m => m.ToString(column.Format ?? "#,##0.##", CultureInfo.InvariantCulture),
        double m => m.ToString(column.Format ?? "#,##0.##", CultureInfo.InvariantCulture),
        int i => i.ToString(column.Format ?? "#,##0", CultureInfo.InvariantCulture),
        long i => i.ToString(column.Format ?? "#,##0", CultureInfo.InvariantCulture),
        Enum e => Label(e),
        bool b => b ? "Yes" : "No",
        _ => value.ToString() ?? ""
    };

    /// <summary>Enum members read as their name split into words: "Under maintenance", "In progress", ... (managed lists print their Setup names instead).</summary>
    public static string Label(Enum e) => SplitPascal(e.ToString());

    public static string SplitPascal(string s)
    {
        if (s.Length < 2) return s;
        var sb = new System.Text.StringBuilder(s.Length + 4);
        sb.Append(s[0]);
        for (var i = 1; i < s.Length; i++)
        {
            if (char.IsUpper(s[i]) && !char.IsUpper(s[i - 1])) sb.Append(' ').Append(char.ToLowerInvariant(s[i]));
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    public static string FileName(ReportDocument doc, string extension) =>
        $"{doc.FileStem}-{doc.GeneratedAt:yyyyMMdd-HHmm}{extension}";
}
