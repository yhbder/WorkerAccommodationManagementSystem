using Accommodation.Api.Auth;
using Accommodation.Api.Reports;
using Accommodation.Api.Reports.Renderers;

namespace Accommodation.Api.Endpoints;

public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReports(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/reports").WithTags("Reports");

        g.MapGet("", (ReportCatalog catalog) => Results.Ok(catalog.Definitions))
            .RequireAuthorization("Reports.View")
            .WithSummary("Available reports with their parameters and formats.");

        g.MapGet("{name}", RunAsync)
            .RequireAuthorization("Reports.Export")
            .WithSummary("Run a report. Query: the report's parameters plus format=pdf|xlsx|csv (default pdf). Returns the file.")
            .Produces(200, contentType: "application/pdf")
            .Produces(200, contentType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
            .Produces(200, contentType: "text/csv");
        return app;
    }

    private static async Task<IResult> RunAsync(string name, string? format, HttpContext http, ReportCatalog catalog, TimeProvider clock, CancellationToken ct)
    {
        var builder = catalog.FindBuilder(name);
        if (builder is null) return Results.Problem(title: "Unknown report", detail: $"No report named '{name}'. GET api/reports lists them.", statusCode: 404);

        foreach (var permission in builder.RequiredPermissions)
            if (!http.User.Can(permission))
                throw ApiProblemException.Forbidden("Missing permission", $"This report requires {permission}.");

        var renderer = catalog.Renderer(format);
        var request = new ReportRequest { Name = name, Query = http.Request.Query, User = http.User, Now = clock.GetUtcNow() };
        var document = await builder.BuildAsync(request, ct);
        var bytes = renderer.Render(document);
        return Results.File(bytes, renderer.ContentType, ReportFormatting.FileName(document, renderer.Extension));
    }
}
