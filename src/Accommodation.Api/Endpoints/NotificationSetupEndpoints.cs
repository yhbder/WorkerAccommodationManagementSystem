using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Setup › Notifications (NotificationSetup.View / Edit): the event catalogue with its configuration and templates, a
/// preview, and reset to the shipped defaults. Plus My notifications (any signed-in user): language and the per-event
/// switches for the events the administrator left optional.
/// </summary>
public static class NotificationSetupEndpoints
{
    private static readonly string View = Features.Permission(Features.NotificationSetup, PermissionAction.View);
    private static readonly string Edit = Features.Permission(Features.NotificationSetup, PermissionAction.Edit);

    public static IEndpointRouteBuilder MapNotificationSetup(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/setup/notifications").WithTags("Notification setup");
        g.MapGet("", ListAsync).RequireAuthorization(View).WithSummary("Every event of the catalogue with its configuration (defaults where nothing is stored).");
        g.MapPut("{key}", SaveAsync).RequireAuthorization(Edit);
        g.MapPost("{key}/reset", ResetAsync).RequireAuthorization(Edit).WithSummary("Back to the shipped defaults (channels, recipients, lead time, templates).");
        g.MapPost("{key}/preview", PreviewAsync).RequireAuthorization(View).WithSummary("Renders the given templates with sample values in both languages.");

        var me = app.MapGroup("api/me/notification-preferences").WithTags("Me").RequireAuthorization();
        me.MapGet("", MyPreferencesAsync);
        me.MapPut("", SaveMyPreferencesAsync);
        return app;
    }

    private static async Task<IResult> ListAsync(AppDbContext db, CancellationToken ct)
    {
        var stored = await db.NotificationEventSettings.AsNoTracking().ToDictionaryAsync(s => s.EventKey, StringComparer.OrdinalIgnoreCase, ct);
        var list = NotificationCatalog.All.Select(d => ToDto(d, stored.GetValueOrDefault(d.Key) ?? NotificationService.Defaults(d))).ToList();
        return Results.Ok(list);
    }

    private static async Task<IResult> SaveAsync(string key, SaveNotificationEventRequest request, HttpContext http, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var def = NotificationCatalog.Find(key);
        if (def is null) return Results.Problem(title: "Unknown notification event", statusCode: 404);

        var subjectEn = Required(request.SubjectEn, nameof(request.SubjectEn), 300);
        var bodyEn = Required(request.BodyEn, nameof(request.BodyEn), 4000);
        var subjectAr = Optional(request.SubjectAr, nameof(request.SubjectAr), 300);
        var bodyAr = Optional(request.BodyAr, nameof(request.BodyAr), 4000);
        foreach (var (field, text) in new[] { (nameof(request.SubjectEn), subjectEn), (nameof(request.BodyEn), bodyEn), (nameof(request.SubjectAr), subjectAr), (nameof(request.BodyAr), bodyAr) })
        {
            var unknown = NotificationTemplates.Unknown(text, def.Placeholders);
            if (unknown.Count > 0) throw ApiProblemException.Validation(field, $"Unknown placeholder(s): {string.Join(", ", unknown.Select(u => "{" + u + "}"))}. Available: {string.Join(", ", def.Placeholders.Select(p => "{" + p + "}"))}.");
        }
        if (def.SupportsLeadDays && request.LeadDays is { } lead && lead is < 0 or > 365)
            throw ApiProblemException.Validation(nameof(request.LeadDays), "Lead time must be between 0 and 365 days.");

        var roles = (request.Roles ?? []).Select(r => r.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roles.Count > 0)
        {
            var known = await db.Roles.Where(r => roles.Contains(r.Name)).Select(r => r.Name).ToListAsync(ct);
            var missing = roles.Except(known, StringComparer.OrdinalIgnoreCase).ToList();
            if (missing.Count > 0) throw ApiProblemException.Validation(nameof(request.Roles), $"Unknown role(s): {string.Join(", ", missing)}.");
        }
        var userIds = (request.UserIds ?? []).Distinct().ToList();
        if (userIds.Count > 0)
        {
            var known = await db.Users.Where(u => userIds.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct);
            if (known.Count != userIds.Count) throw ApiProblemException.Validation(nameof(request.UserIds), "One or more users do not exist.");
        }

        var s = await db.NotificationEventSettings.FirstOrDefaultAsync(x => x.EventKey == def.Key, ct);
        if (s is null) { s = NotificationService.Defaults(def); db.NotificationEventSettings.Add(s); }
        s.Enabled = request.Enabled;
        s.InApp = request.InApp;
        s.Email = request.Email;
        s.RolesJson = NotificationService.Serialize(roles);
        s.UserIdsJson = NotificationService.Serialize(userIds);
        s.ToBuildingManagers = request.ToBuildingManagers && def.SupportsBuildingManagers;
        s.ToAssignedTechnician = request.ToAssignedTechnician && def.SupportsTechnician;
        s.ToRequester = request.ToRequester && def.SupportsRequester;
        s.LeadDays = def.SupportsLeadDays ? request.LeadDays ?? def.DefaultLeadDays : null;
        s.Optional = request.Optional;
        s.SubjectEn = subjectEn;
        s.SubjectAr = subjectAr;
        s.BodyEn = bodyEn;
        s.BodyAr = bodyAr;
        s.UpdatedAt = clock.GetUtcNow();
        s.UpdatedByName = http.User.DisplayName();
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(def, s));
    }

    private static async Task<IResult> ResetAsync(string key, HttpContext http, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var def = NotificationCatalog.Find(key);
        if (def is null) return Results.Problem(title: "Unknown notification event", statusCode: 404);
        var s = await db.NotificationEventSettings.FirstOrDefaultAsync(x => x.EventKey == def.Key, ct);
        var defaults = NotificationService.Defaults(def);
        if (s is null) { s = defaults; db.NotificationEventSettings.Add(s); }
        else
        {
            s.Enabled = defaults.Enabled; s.InApp = defaults.InApp; s.Email = defaults.Email; s.RolesJson = "[]"; s.UserIdsJson = "[]";
            s.ToBuildingManagers = defaults.ToBuildingManagers; s.ToAssignedTechnician = defaults.ToAssignedTechnician; s.ToRequester = defaults.ToRequester;
            s.LeadDays = defaults.LeadDays; s.Optional = defaults.Optional;
            s.SubjectEn = defaults.SubjectEn; s.SubjectAr = defaults.SubjectAr; s.BodyEn = defaults.BodyEn; s.BodyAr = defaults.BodyAr;
        }
        s.UpdatedAt = clock.GetUtcNow();
        s.UpdatedByName = http.User.DisplayName();
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(def, s));
    }

    private static IResult PreviewAsync(string key, NotificationPreviewRequest request)
    {
        var def = NotificationCatalog.Find(key);
        if (def is null) return Results.Problem(title: "Unknown notification event", statusCode: 404);
        var unknown = new[] { request.SubjectEn, request.SubjectAr, request.BodyEn, request.BodyAr }
            .SelectMany(t => NotificationTemplates.Unknown(t, def.Placeholders)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var samples = NotificationCatalog.Samples;
        return Results.Ok(new NotificationPreviewDto(
            NotificationTemplates.Render(request.SubjectEn, samples, false), NotificationTemplates.Render(request.BodyEn, samples, false),
            NotificationTemplates.Render(NotificationTemplates.Pick(request.SubjectEn, request.SubjectAr, true), samples, true),
            NotificationTemplates.Render(NotificationTemplates.Pick(request.BodyEn, request.BodyAr, true), samples, true),
            unknown));
    }

    // ---- My notifications ------------------------------------------------------------------------------

    private static async Task<IResult> MyPreferencesAsync(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var me = http.User.UserId();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == me).Select(u => new { u.EmailNotifications, u.PreferredLanguage, u.Email }).FirstOrDefaultAsync(ct);
        if (user is null) return Results.Problem(title: "User not found", statusCode: 404);
        return Results.Ok(new MyNotificationPreferencesDto(user.EmailNotifications, user.PreferredLanguage, user.Email, await MyEventsAsync(me, db, ct)));
    }

    private static async Task<IResult> SaveMyPreferencesAsync(UpdateMyNotificationPreferencesRequest request, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var me = http.User.UserId();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == me, ct);
        if (user is null) return Results.Problem(title: "User not found", statusCode: 404);
        var language = string.IsNullOrWhiteSpace(request.PreferredLanguage) ? null : request.PreferredLanguage.Trim().ToLowerInvariant();
        if (language is not (null or "en" or "ar")) throw ApiProblemException.Validation(nameof(request.PreferredLanguage), "Choose English (en) or Arabic (ar).");
        user.EmailNotifications = request.EmailNotifications;
        user.PreferredLanguage = language == "en" ? null : language;

        if (request.Events is { Count: > 0 })
        {
            var stored = await db.NotificationEventSettings.AsNoTracking().ToDictionaryAsync(s => s.EventKey, StringComparer.OrdinalIgnoreCase, ct);
            var existing = await db.UserNotificationPreferences.Where(p => p.UserId == me).ToDictionaryAsync(p => p.EventKey, StringComparer.OrdinalIgnoreCase, ct);
            foreach (var item in request.Events)
            {
                var def = NotificationCatalog.Find(item.EventKey);
                if (def is null) continue;
                var setting = stored.GetValueOrDefault(def.Key) ?? NotificationService.Defaults(def);
                if (!setting.Optional) continue;   // a mandatory event ignores the user's switches
                if (existing.TryGetValue(def.Key, out var pref)) { pref.InApp = item.InApp; pref.Email = item.Email; }
                else db.UserNotificationPreferences.Add(new UserNotificationPreference { UserId = me, EventKey = def.Key, InApp = item.InApp, Email = item.Email });
            }
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new MyNotificationPreferencesDto(user.EmailNotifications, user.PreferredLanguage, user.Email, await MyEventsAsync(me, db, ct)));
    }

    private static async Task<List<MyNotificationPreferenceDto>> MyEventsAsync(Guid me, AppDbContext db, CancellationToken ct)
    {
        var stored = await db.NotificationEventSettings.AsNoTracking().ToDictionaryAsync(s => s.EventKey, StringComparer.OrdinalIgnoreCase, ct);
        var prefs = await db.UserNotificationPreferences.AsNoTracking().Where(p => p.UserId == me).ToDictionaryAsync(p => p.EventKey, StringComparer.OrdinalIgnoreCase, ct);
        return NotificationCatalog.All.Select(d =>
        {
            var s = stored.GetValueOrDefault(d.Key) ?? NotificationService.Defaults(d);
            prefs.TryGetValue(d.Key, out var p);
            return new MyNotificationPreferenceDto(d.Key, d.Category, s.Optional, s.Enabled && s.InApp, s.Enabled && s.Email, p?.InApp ?? true, p?.Email ?? true);
        }).Where(x => x.InAppAvailable || x.EmailAvailable).ToList();
    }

    private static NotificationEventDto ToDto(NotificationEventDefinition d, NotificationEventSetting s) =>
        new(d.Key, d.Category, d.Type, d.Placeholders, d.ManagerPermission, d.SupportsLeadDays, d.SupportsBuildingManagers, d.SupportsTechnician, d.SupportsRequester,
            s.Enabled, s.InApp, s.Email, NotificationService.Roles(s), NotificationService.UserIds(s), s.ToBuildingManagers, s.ToAssignedTechnician, s.ToRequester,
            d.SupportsLeadDays ? s.LeadDays ?? d.DefaultLeadDays : null, s.Optional,
            s.SubjectEn, s.SubjectAr, s.BodyEn, s.BodyAr, d.SubjectEn, d.SubjectAr, d.BodyEn, d.BodyAr, s.UpdatedAt, s.UpdatedByName);

    private static string Required(string? value, string field, int max)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) throw ApiProblemException.Validation(field, "Required.");
        if (v.Length > max) throw ApiProblemException.Validation(field, $"At most {max} characters.");
        return v;
    }

    private static string? Optional(string? value, string field, int max)
    {
        var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (v is { Length: var n } && n > max) throw ApiProblemException.Validation(field, $"At most {max} characters.");
        return v;
    }
}
