namespace Accommodation.Api.Reports;

public enum ReportFormat { Pdf, Xlsx, Csv }

public enum ReportAlign { Left, Right, Center }

/// <summary>A column of a tabular section. Width is relative (PDF only).</summary>
public sealed record ReportColumn(string Header, ReportAlign Align = ReportAlign.Left, double Width = 1, string? Format = null);

public sealed class ReportSection
{
    public required string Title { get; init; }
    public required IReadOnlyList<ReportColumn> Columns { get; init; }
    public List<object?[]> Rows { get; } = [];
    /// <summary>Optional totals row rendered bold under the data.</summary>
    public object?[]? Footer { get; set; }
}

/// <summary>
/// The fixed words a renderer prints on its own (footer, summary sheet, empty section). English by default; a
/// builder that renders in the user's language supplies its own.
/// </summary>
public sealed record ReportLabels(string Generated, string By, string Page, string Of, string NoRows, string Summary)
{
    public static readonly ReportLabels English = new("Generated", "by", "Page", "of", "No rows.", "Summary");
}

/// <summary>
/// Renderer-neutral report: a title block, a few key facts and one or more tables. Every report builder
/// produces this; the PDF/XLSX/CSV renderers never know which report they are rendering.
/// </summary>
public sealed class ReportDocument
{
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    public required string FileStem { get; init; }
    public DateTimeOffset GeneratedAt { get; init; }
    public string GeneratedBy { get; init; } = "";
    /// <summary>Printed in the page header above the title when set (the company the report is issued by).</summary>
    public string? Company { get; init; }
    /// <summary>Arabic layout: columns run right to left and paragraphs are right-aligned.</summary>
    public bool RightToLeft { get; init; }
    public ReportLabels Labels { get; init; } = ReportLabels.English;
    public List<KeyValuePair<string, string>> Facts { get; } = [];
    public List<ReportSection> Sections { get; } = [];
    /// <summary>Hint for the PDF renderer: wide tables go landscape.</summary>
    public bool Landscape => Sections.Any(s => s.Columns.Count > 7);
}

public sealed record ReportParameter(string Name, string Type, bool Required, string Description);

/// <summary>What GET api/reports advertises to clients.</summary>
public sealed record ReportDefinitionDto(
    string Name,
    string Title,
    string Description,
    IReadOnlyList<ReportParameter> Parameters,
    IReadOnlyList<string> Formats,
    IReadOnlyList<string> RequiredPermissions);
