namespace Accommodation.Contracts.Reports;

/// <summary>What GET api/reports returns: one entry per report the API can render.</summary>
public sealed record ReportDefinitionDto(
    string Name,
    string Title,
    string Description,
    IReadOnlyList<ReportParameterDto> Parameters,
    IReadOnlyList<string> Formats,
    IReadOnlyList<string> RequiredPermissions);

/// <summary>Type is one of: string, bool, date, guid, or an enum name such as MaintenanceStatus.</summary>
public sealed record ReportParameterDto(string Name, string Type, bool Required, string Description);

public static class ReportFormats
{
    public const string Pdf = "pdf";
    public const string Xlsx = "xlsx";
    public const string Csv = "csv";
}
