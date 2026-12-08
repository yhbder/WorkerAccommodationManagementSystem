using Accommodation.Api.Auth;
using Accommodation.Api.Infrastructure;
using Accommodation.Api.Infrastructure.Import;
using Accommodation.Contracts.Import;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Excel migration: blank templates to download and the import itself, per dataset. Each dataset carries the Edit
/// permission of the feature it loads (Settings.Edit for the building structure), checked here because the dataset
/// is a route value; rows for buildings outside the caller's scope are rejected row by row.
/// </summary>
public static class ImportEndpoints
{
    public static IEndpointRouteBuilder MapImport(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/import").WithTags("Import").RequireAuthorization();
        g.MapGet("datasets", DatasetsAsync).WithSummary("The migration datasets the caller may import, in cutover order.");
        g.MapGet("{dataset}/template", TemplateAsync).WithSummary("Blank Excel template for the dataset, with a 'How to fill' sheet.");
        g.MapPost("{dataset}", ImportAsync).WithIdempotency()
            .WithSummary("Import a filled template (base64 .xlsx). dryRun = true checks every row and reconciles counts without writing; false commits when every row is valid.");
        return app;
    }

    private static IResult DatasetsAsync(HttpContext http) =>
        Results.Ok(ImportTemplates.All.Where(d => http.User.Can(d.Permission)).Select(d => d.ToDto()).ToList());

    private static IResult TemplateAsync(string dataset, HttpContext http)
    {
        var def = Resolve(dataset, http);
        return Results.File(ImportTemplates.Render(def), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ImportTemplates.FileName(def));
    }

    private static async Task<IResult> ImportAsync(string dataset, ImportRequest request, HttpContext http, ImportService imports, CancellationToken ct)
    {
        var def = Resolve(dataset, http);
        byte[] bytes;
        try { bytes = Convert.FromBase64String(request.Base64Content ?? ""); }
        catch (FormatException) { throw ApiProblemException.Validation(nameof(request.Base64Content), "Content is not valid base64."); }
        if (request.FileName is { Length: > 0 } name && !name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw ApiProblemException.Validation(nameof(request.FileName), "Only .xlsx workbooks are accepted.");
        return Results.Ok(await imports.ImportAsync(def, bytes, request.DryRun, ct));
    }

    private static ImportDefinition Resolve(string dataset, HttpContext http)
    {
        if (!Enum.TryParse<ImportDataset>(dataset, ignoreCase: true, out var d) || !Enum.IsDefined(d))
            throw ApiProblemException.NotFound("Unknown dataset");
        var def = ImportTemplates.For(d);
        if (!http.User.Can(def.Permission)) throw ApiProblemException.Forbidden("Permission required", $"Importing {def.Title.ToLowerInvariant()} needs {def.Permission}.");
        return def;
    }
}
