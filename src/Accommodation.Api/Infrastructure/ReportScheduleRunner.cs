using System.Text.Json;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Reports;
using Accommodation.Api.Reports.Renderers;
using Accommodation.Contracts.Notifications;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Primitives;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Renders a saved report schedule with its creator's permissions and building scope and e-mails the file.
/// The dispatcher calls <see cref="RunDueAsync"/>; "run now" calls <see cref="RunAsync"/> for one schedule.
/// </summary>
public sealed class ReportScheduleRunner(AppDbContext db, ReportCatalog catalog, BuildingScope scope, EmailOutbox outbox, TimeProvider clock, ILogger<ReportScheduleRunner> log)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<int> RunDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        var due = await db.ReportSchedules.Where(s => s.IsActive && s.NextRunAt != null && s.NextRunAt <= now).OrderBy(s => s.NextRunAt).Take(20).ToListAsync(ct);
        var sent = 0;
        foreach (var s in due)
            if (await RunAsync(s, now, ct)) sent++;
        return sent;
    }

    /// <summary>Runs one schedule (tracked), records the outcome and moves NextRunAt on. Returns true when the e-mail went out.</summary>
    public async Task<bool> RunAsync(ReportSchedule s, DateTimeOffset now, CancellationToken ct)
    {
        s.LastRunAt = now;
        s.NextRunAt = s.IsActive ? NextRun(s, now) : null;
        try
        {
            var creator = await db.Users
                .Include(u => u.Roles).ThenInclude(r => r.Role).ThenInclude(r => r.Permissions).ThenInclude(p => p.Permission)
                .Include(u => u.Buildings).ThenInclude(b => b.Building)
                .AsSplitQuery().FirstOrDefaultAsync(u => u.Id == s.CreatedByUserId, ct);
            if (creator is null || !creator.IsActive) throw new InvalidOperationException("The user who created the schedule is no longer active.");
            var principal = ClaimsPrincipalFactory.For(TokenService.BuildAccess(creator));
            scope.ActAs(principal);

            var builder = catalog.FindBuilder(s.ReportName) ?? throw new InvalidOperationException($"Unknown report '{s.ReportName}'.");
            if (!principal.Can("Reports.Export")) throw new InvalidOperationException("The schedule's creator may no longer export reports.");
            foreach (var permission in builder.RequiredPermissions)
                if (!principal.Can(permission)) throw new InvalidOperationException($"The schedule's creator no longer holds {permission}.");

            var renderer = catalog.Renderer(s.Format);
            var parameters = Parameters(s.ParametersJson);
            var query = new QueryCollection(parameters.ToDictionary(p => p.Key, p => new StringValues(p.Value)));
            var document = await builder.BuildAsync(new ReportRequest { Name = s.ReportName, Query = query, User = principal, Now = now }, ct);
            var bytes = renderer.Render(document);
            var fileName = ReportFormatting.FileName(document, renderer.Extension);

            var filters = parameters.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"{p.Key} = {p.Value}").ToList();
            var body = $"{document.Title}{(document.Subtitle is null ? "" : $" — {document.Subtitle}")}\r\n" +
                       $"Generated {now:yyyy-MM-dd HH:mm} UTC for the schedule \"{s.Title}\" ({s.Frequency}).\r\n" +
                       (filters.Count == 0 ? "No filters.\r\n" : $"Filters: {string.Join(", ", filters)}.\r\n") +
                       $"\r\nThe report is attached as {fileName}.\r\n\r\n— CPC Accommodation";
            var sent = await outbox.EnqueueAndSendNowAsync(new EmailMessage(Recipients(s.Recipients), $"[CPC Accommodation] {document.Title}: {s.Title}", body,
                [new EmailAttachment(fileName, renderer.ContentType, bytes)]), EmailOutboxMessage.KindReport, null, ct);

            s.LastRunSucceeded = true;
            s.LastResult = sent ? $"Sent {fileName} ({bytes.Length / 1024} KB) to {s.Recipients}" : $"Queued {fileName} ({bytes.Length / 1024} KB) for {s.Recipients}; delivery is retried from the e-mail log";
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Scheduled report {Schedule} failed", s.Title);
            s.LastRunSucceeded = false;
            s.LastResult = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
            await db.SaveChangesAsync(ct);
            return false;
        }
        finally
        {
            scope.ActAs(null);
        }
    }

    public static Dictionary<string, string> Parameters(string json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(json, Json) ?? [];

    public static List<string> Recipients(string list) =>
        list.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The first occurrence strictly after <paramref name="after"/>, evaluated in the server's local time zone.</summary>
    public static DateTimeOffset NextRun(ReportSchedule s, DateTimeOffset after)
    {
        var tz = TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(after, tz);
        var day = DateOnly.FromDateTime(local.DateTime);
        for (var i = 0; i < 62; i++)
        {
            var candidate = day.AddDays(i);
            var matches = s.Frequency switch
            {
                ScheduleFrequency.Daily => true,
                ScheduleFrequency.Weekly => candidate.DayOfWeek == (s.DayOfWeek ?? DayOfWeek.Sunday),
                _ => candidate.Day == Math.Min(s.DayOfMonth ?? 1, DateTime.DaysInMonth(candidate.Year, candidate.Month))
            };
            if (!matches) continue;
            var unspecified = candidate.ToDateTime(s.TimeOfDay, DateTimeKind.Unspecified);
            var at = new DateTimeOffset(unspecified, tz.GetUtcOffset(unspecified));
            if (at > after) return at;
        }
        return after.AddDays(1);
    }
}

/// <summary>Builds the principal a token would carry, for work done on a user's behalf outside a request.</summary>
public static class ClaimsPrincipalFactory
{
    public static System.Security.Claims.ClaimsPrincipal For(UserAccess access)
    {
        var claims = new List<System.Security.Claims.Claim>
        {
            new(Accommodation.Contracts.AppClaimTypes.Subject, access.User.Id.ToString()),
            new(Accommodation.Contracts.AppClaimTypes.Name, access.User.FullName),
            new("email", access.User.Email),
            new("employee", access.User.EmployeeNumber),
            new(Accommodation.Contracts.AppClaimTypes.Sensitive, access.CanViewSensitive ? "true" : "false")
        };
        claims.AddRange(access.Roles.Select(r => new System.Security.Claims.Claim(Accommodation.Contracts.AppClaimTypes.Role, r)));
        claims.AddRange(access.Permissions.Select(p => new System.Security.Claims.Claim(Accommodation.Contracts.AppClaimTypes.Permission, p)));
        claims.AddRange(access.Buildings.Select(b => new System.Security.Claims.Claim(Accommodation.Contracts.AppClaimTypes.Building, b)));
        return new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(claims, "scheduled",
            Accommodation.Contracts.AppClaimTypes.Name, Accommodation.Contracts.AppClaimTypes.Role));
    }
}
