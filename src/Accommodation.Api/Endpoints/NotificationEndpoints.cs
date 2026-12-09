using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>The signed-in user's own notifications and preferences. No feature permission: every account has an inbox.</summary>
public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotifications(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/notifications").WithTags("Notifications").RequireAuthorization();
        g.MapGet("", ListAsync).WithSummary("Paged inbox, unread first then newest; unreadOnly=true hides read ones.");
        g.MapGet("unread-count", UnreadCountAsync);
        g.MapPost("{id:guid}/read", MarkReadAsync);
        g.MapPost("read-all", MarkAllReadAsync);

        var me = app.MapGroup("api/me/preferences").WithTags("Me").RequireAuthorization();
        me.MapGet("", GetPreferencesAsync);
        me.MapPut("", UpdatePreferencesAsync);
        return app;
    }

    private static async Task<IResult> ListAsync(bool? unreadOnly, int? skip, int? take, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var me = http.User.UserId();
        var q = db.Notifications.AsNoTracking().Where(n => n.UserId == me);
        if (unreadOnly == true) q = q.Where(n => n.ReadAt == null);
        var pageTake = Math.Clamp(take is null or <= 0 ? 25 : take.Value, 1, 200);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(n => n.ReadAt == null ? 0 : 1).ThenByDescending(n => n.CreatedAt).Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        return Results.Ok(new PagedResult<NotificationDto>(items.Select(ToDto).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> UnreadCountAsync(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var me = http.User.UserId();
        return Results.Ok(new UnreadCountDto(await db.Notifications.CountAsync(n => n.UserId == me && n.ReadAt == null, ct)));
    }

    private static async Task<IResult> MarkReadAsync(Guid id, HttpContext http, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var me = http.User.UserId();
        var n = await db.Notifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me, ct);
        if (n is null) return Results.Problem(title: "Notification not found", statusCode: 404);
        n.ReadAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(n));
    }

    private static async Task<IResult> MarkAllReadAsync(HttpContext http, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var me = http.User.UserId();
        var now = clock.GetUtcNow();
        await db.Notifications.Where(n => n.UserId == me && n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        return Results.Ok(new UnreadCountDto(0));
    }

    private static async Task<IResult> GetPreferencesAsync(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var me = http.User.UserId();
        var prefs = await db.Users.AsNoTracking().Where(u => u.Id == me).Select(u => new MyPreferencesDto(u.EmailNotifications)).FirstOrDefaultAsync(ct);
        return prefs is null ? Results.Problem(title: "User not found", statusCode: 404) : Results.Ok(prefs);
    }

    private static async Task<IResult> UpdatePreferencesAsync(UpdateMyPreferencesRequest request, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var me = http.User.UserId();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == me, ct);
        if (user is null) return Results.Problem(title: "User not found", statusCode: 404);
        user.EmailNotifications = request.EmailNotifications;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new MyPreferencesDto(user.EmailNotifications));
    }

    public static NotificationDto ToDto(Notification n) => new(n.Id, n.Type, n.Title, n.Body, n.Link, n.CreatedAt, n.ReadAt, n.EmailStatus, n.Code, Infrastructure.ServerText.Unpack(n.Args));
}
