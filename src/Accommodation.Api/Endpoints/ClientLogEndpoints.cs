using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Crash reports from the field app. The device writes a crash file when it dies and posts it here on its next
/// start (any signed-in user). The report is written to the server log at Error level, so it lands next to the
/// API's own errors, and kept in a bounded table (rows older than <see cref="ClientLog.RetentionDays"/> days are
/// purged by the notification dispatcher's pass) that administrators can list.
/// </summary>
public static class ClientLogEndpoints
{
    /// <summary>Administrators only: the Administrator role carries the "*" permission claim.</summary>
    public const string AdminPolicy = "ClientLogs.Admin";

    public static IEndpointRouteBuilder MapClientLogs(this IEndpointRouteBuilder app)
    {
        app.MapPost("api/client-logs", PostAsync).WithTags("Client logs").RequireAuthorization()
            .WithSummary("Records a crash report from the field app (exception text capped at 4000 characters). Any signed-in user.");
        app.MapGet("api/admin/client-logs", ListAsync).WithTags("Client logs").RequireAuthorization(AdminPolicy)
            .WithSummary("Newest crash reports from the field app, with the user who posted each. Administrators only; take 1-200.");
        return app;
    }

    private static async Task<IResult> PostAsync(ClientLogRequest request, AppDbContext db, HttpContext http, TimeProvider clock,
        ILogger<ClientLog> log, CancellationToken ct)
    {
        var exception = request.Exception?.Trim() ?? "";
        if (exception.Length == 0) throw ApiProblemException.Validation(nameof(request.Exception), "The exception text is required.");
        if (string.IsNullOrWhiteSpace(request.AppVersion)) throw ApiProblemException.Validation(nameof(request.AppVersion), "The app version is required.");
        if (string.IsNullOrWhiteSpace(request.Platform)) throw ApiProblemException.Validation(nameof(request.Platform), "The platform is required.");

        var now = clock.GetUtcNow();
        var userId = http.User.UserId();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.EmployeeNumber, u.FullName }).FirstOrDefaultAsync(ct);
        var occurredAt = request.OccurredAt == default || request.OccurredAt > now.AddMinutes(5) ? now : request.OccurredAt;

        var row = new ClientLog
        {
            ReceivedAt = now,
            OccurredAt = occurredAt,
            UserId = userId == Guid.Empty ? null : userId,
            UserName = Cap(user?.FullName ?? http.User.DisplayName(), 200),
            AppVersion = Cap(request.AppVersion, 40)!,
            BuildNumber = Cap(request.BuildNumber, 40),
            Platform = Cap(request.Platform, 30)!,
            DeviceModel = Cap(request.DeviceModel, 120),
            OsVersion = Cap(request.OsVersion, 60),
            LastScreen = Cap(request.LastScreen, 200),
            Exception = Cap(exception, ClientLogRequest.MaxExceptionLength)!
        };
        db.ClientLogs.Add(row);
        await db.SaveChangesAsync(ct);

        log.LogError("Field app crash reported by {EmployeeNumber} ({UserName}): app {AppVersion} ({BuildNumber}) on {Platform} {OsVersion}, {DeviceModel}, screen {LastScreen}, at {OccurredAt:u}. {Exception}",
            user?.EmployeeNumber ?? "unknown", row.UserName, row.AppVersion, row.BuildNumber, row.Platform, row.OsVersion, row.DeviceModel, row.LastScreen ?? "-", row.OccurredAt, row.Exception);

        return Results.Accepted(value: new { row.Id });
    }

    private static async Task<IResult> ListAsync(int? take, AppDbContext db, CancellationToken ct)
    {
        var count = Math.Clamp(take ?? 50, 1, 200);
        var items = await db.ClientLogs.AsNoTracking()
            .OrderByDescending(l => l.ReceivedAt).ThenByDescending(l => l.Id)
            .Take(count)
            .Select(l => new ClientLogDto(l.Id, l.ReceivedAt, l.OccurredAt, l.UserId, l.UserName,
                db.Users.Where(u => u.Id == l.UserId).Select(u => u.EmployeeNumber).FirstOrDefault(),
                l.AppVersion, l.BuildNumber, l.Platform, l.DeviceModel, l.OsVersion, l.LastScreen, l.Exception))
            .ToListAsync(ct);
        return Results.Ok(items);
    }

    /// <summary>Deletes reports older than the retention window. Called from the dispatcher's pass; returns how many went.</summary>
    public static Task<int> PurgeAsync(AppDbContext db, DateTimeOffset now, CancellationToken ct) =>
        db.ClientLogs.Where(l => l.ReceivedAt < now.AddDays(-ClientLog.RetentionDays)).ExecuteDeleteAsync(ct);

    private static string? Cap(string? value, int max)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) ? null : v.Length > max ? v[..max] : v;
    }
}
