using System.Globalization;
using System.Security.Claims;
using Accommodation.Api.Auth;

namespace Accommodation.Api.Reports;

/// <summary>Parsed, validated request for one report run.</summary>
public sealed class ReportRequest
{
    public required string Name { get; init; }
    public required IQueryCollection Query { get; init; }
    public required ClaimsPrincipal User { get; init; }
    public required DateTimeOffset Now { get; init; }

    public string? Text(string key) => Query.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;

    public bool? Bool(string key)
    {
        var t = Text(key);
        if (t is null) return null;
        return bool.TryParse(t, out var b) ? b : throw ApiProblemException.Validation(key, "Expected true or false.");
    }

    public Guid? Guid(string key)
    {
        var t = Text(key);
        if (t is null) return null;
        return System.Guid.TryParse(t, out var g) ? g : throw ApiProblemException.Validation(key, "Expected a GUID.");
    }

    public DateOnly? Date(string key)
    {
        var t = Text(key);
        if (t is null) return null;
        return DateOnly.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : throw ApiProblemException.Validation(key, "Expected a date (yyyy-MM-dd).");
    }

    public TEnum? Enum<TEnum>(string key) where TEnum : struct, System.Enum
    {
        var t = Text(key);
        if (t is null) return null;
        return System.Enum.TryParse<TEnum>(t, true, out var e) ? e
            : throw ApiProblemException.Validation(key, $"Expected one of: {string.Join(", ", System.Enum.GetNames<TEnum>())}.");
    }
}

public interface IReportBuilder
{
    string Name { get; }
    string Title { get; }
    string Description { get; }
    IReadOnlyList<ReportParameter> Parameters { get; }
    /// <summary>Permissions beyond Reports.View/Export that the caller must hold.</summary>
    IReadOnlyList<string> RequiredPermissions => [];
    Task<ReportDocument> BuildAsync(ReportRequest request, CancellationToken ct);
}

public interface IReportRenderer
{
    ReportFormat Format { get; }
    string ContentType { get; }
    string Extension { get; }
    byte[] Render(ReportDocument document);
}

/// <summary>Resolves report names and formats; the endpoint only talks to this.</summary>
public sealed class ReportCatalog(IEnumerable<IReportBuilder> builders, IEnumerable<IReportRenderer> renderers)
{
    private readonly Dictionary<string, IReportBuilder> _builders = builders.ToDictionary(b => b.Name, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ReportFormat, IReportRenderer> _renderers = renderers.ToDictionary(r => r.Format);

    public IReadOnlyList<ReportDefinitionDto> Definitions => _builders.Values.OrderBy(b => b.Name)
        .Select(b => new ReportDefinitionDto(b.Name, b.Title, b.Description, b.Parameters,
            _renderers.Keys.Select(f => f.ToString().ToLowerInvariant()).ToList(), b.RequiredPermissions))
        .ToList();

    public IReportBuilder? FindBuilder(string name) => _builders.GetValueOrDefault(name);

    public IReportRenderer Renderer(string? format)
    {
        if (string.IsNullOrWhiteSpace(format)) return _renderers[ReportFormat.Pdf];
        if (System.Enum.TryParse<ReportFormat>(format, true, out var f) && _renderers.TryGetValue(f, out var r)) return r;
        throw ApiProblemException.Validation("format", $"Expected one of: {string.Join(", ", _renderers.Keys.Select(k => k.ToString().ToLowerInvariant()))}.");
    }
}
