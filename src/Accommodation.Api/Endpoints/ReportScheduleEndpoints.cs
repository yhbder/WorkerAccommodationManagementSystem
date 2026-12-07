using System.Text.Json;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Api.Reports;
using Accommodation.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Saved report runs that are e-mailed on a schedule. Anyone who may export reports sees and manages every
/// schedule (it is an office-wide list); a schedule always renders with its creator's scope and permissions.
/// </summary>
public static class ReportScheduleEndpoints
{
    private const string Export = "Reports.Export";

    public static IEndpointRouteBuilder MapReportSchedules(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/reports/schedules").WithTags("Reports").RequireAuthorization(Export);
        g.MapGet("", ListAsync);
        g.MapGet("{id:guid}", GetAsync);
        g.MapPost("", CreateAsync).WithIdempotency();
        g.MapPut("{id:guid}", UpdateAsync);
        g.MapDelete("{id:guid}", DeleteAsync);
        g.MapPost("{id:guid}/run", RunNowAsync).WithSummary("Renders and e-mails the report immediately; the schedule's next run is unchanged.");
        return app;
    }

    private static async Task<IResult> ListAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok((await db.ReportSchedules.AsNoTracking().OrderBy(s => s.Title).ToListAsync(ct)).Select(ToDto).ToList());

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        var s = await db.ReportSchedules.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        return s is null ? Results.Problem(title: "Schedule not found", statusCode: 404) : Results.Ok(ToDto(s));
    }

    private static async Task<IResult> CreateAsync(SaveReportScheduleRequest request, HttpContext http, AppDbContext db, ReportCatalog catalog, TimeProvider clock, CancellationToken ct)
    {
        var s = new ReportSchedule { Id = Guid.NewGuid(), CreatedByUserId = http.User.UserId(), CreatedByName = http.User.DisplayName(), CreatedAt = clock.GetUtcNow() };
        Apply(s, request, http, catalog, clock);
        db.ReportSchedules.Add(s);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/reports/schedules/{s.Id}", ToDto(s));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveReportScheduleRequest request, HttpContext http, AppDbContext db, ReportCatalog catalog, TimeProvider clock, CancellationToken ct)
    {
        var s = await db.ReportSchedules.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return Results.Problem(title: "Schedule not found", statusCode: 404);
        Apply(s, request, http, catalog, clock);
        // The editor becomes the user the report runs as, so the scope it renders with is always a current one.
        s.CreatedByUserId = http.User.UserId();
        s.CreatedByName = http.User.DisplayName();
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(s));
    }

    private static async Task<IResult> DeleteAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        var s = await db.ReportSchedules.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return Results.Problem(title: "Schedule not found", statusCode: 404);
        db.ReportSchedules.Remove(s);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RunNowAsync(Guid id, AppDbContext db, ReportScheduleRunner runner, TimeProvider clock, CancellationToken ct)
    {
        var s = await db.ReportSchedules.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return Results.Problem(title: "Schedule not found", statusCode: 404);
        var keepNext = s.NextRunAt;
        var ok = await runner.RunAsync(s, clock.GetUtcNow(), ct);
        s.NextRunAt = keepNext;
        await db.SaveChangesAsync(ct);
        return ok ? Results.Ok(ToDto(s)) : Results.Problem(title: "Report run failed", detail: s.LastResult, statusCode: 502);
    }

    private static void Apply(ReportSchedule s, SaveReportScheduleRequest r, HttpContext http, ReportCatalog catalog, TimeProvider clock)
    {
        var builder = catalog.FindBuilder(r.ReportName ?? "") ?? throw ApiProblemException.Validation(nameof(r.ReportName), "Unknown report.");
        foreach (var permission in builder.RequiredPermissions)
            if (!http.User.Can(permission)) throw ApiProblemException.Forbidden("Missing permission", $"This report requires {permission}.");
        var title = r.Title?.Trim() ?? "";
        if (title.Length is 0 or > 200) throw ApiProblemException.Validation(nameof(r.Title), "A title is required (at most 200 characters).");
        var renderer = catalog.Renderer(r.Format);
        var recipients = ReportScheduleRunner.Recipients(string.Join(';', r.Recipients ?? []));
        if (recipients.Count == 0) throw ApiProblemException.Validation(nameof(r.Recipients), "At least one recipient is required.");
        if (recipients.Any(x => !x.Contains('@') || x.Contains(' '))) throw ApiProblemException.Validation(nameof(r.Recipients), "Enter valid e-mail addresses.");
        if (string.Join(';', recipients).Length > 2000) throw ApiProblemException.Validation(nameof(r.Recipients), "Too many recipients.");
        if (r.Frequency == ScheduleFrequency.Monthly && r.DayOfMonth is not (>= 1 and <= 31))
            throw ApiProblemException.Validation(nameof(r.DayOfMonth), "Pick a day of the month between 1 and 31.");
        if (r.Frequency == ScheduleFrequency.Weekly && r.DayOfWeek is null)
            throw ApiProblemException.Validation(nameof(r.DayOfWeek), "Pick a day of the week.");
        var parameters = (r.Parameters ?? new Dictionary<string, string>())
            .Where(p => builder.Parameters.Any(d => d.Name == p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .ToDictionary(p => p.Key, p => p.Value.Trim());
        foreach (var required in builder.Parameters.Where(p => p.Required))
            if (!parameters.ContainsKey(required.Name)) throw ApiProblemException.Validation(required.Name, $"{required.Name} is required for this report.");

        s.ReportName = builder.Name;
        s.Title = title;
        s.ParametersJson = JsonSerializer.Serialize(parameters, ReportScheduleRunner.Json);
        s.Format = renderer.Extension.TrimStart('.').ToLowerInvariant();
        s.Recipients = string.Join(';', recipients);
        s.Frequency = r.Frequency;
        s.DayOfWeek = r.Frequency == ScheduleFrequency.Weekly ? r.DayOfWeek : null;
        s.DayOfMonth = r.Frequency == ScheduleFrequency.Monthly ? r.DayOfMonth : null;
        s.TimeOfDay = new TimeOnly(r.TimeOfDay.Hour, r.TimeOfDay.Minute);
        s.IsActive = r.IsActive;
        s.NextRunAt = s.IsActive ? ReportScheduleRunner.NextRun(s, clock.GetUtcNow()) : null;
    }

    public static ReportScheduleDto ToDto(ReportSchedule s) => new(s.Id, s.ReportName, s.Title, ReportScheduleRunner.Parameters(s.ParametersJson), s.Format,
        ReportScheduleRunner.Recipients(s.Recipients), s.Frequency, s.DayOfWeek, s.DayOfMonth, s.TimeOfDay, s.IsActive,
        s.NextRunAt, s.LastRunAt, s.LastResult, s.LastRunSucceeded, s.CreatedByName, s.CreatedAt);
}
