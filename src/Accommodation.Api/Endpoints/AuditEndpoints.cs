using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Common;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Audit trail reads. Per user: everything the user did (actor) and everything done to their account (target).
/// Estate-wide: every entry, with filters. Both need Users.View; a scoped administrator only sees entries whose
/// actor or target is a user inside their own buildings (system entries without a user are hidden from them).
/// </summary>
public static class AuditEndpoints
{
    private const string View = "Users.View";

    public static IEndpointRouteBuilder MapAudit(this IEndpointRouteBuilder app)
    {
        app.MapGet("api/admin/users/{id:guid}/audit", UserHistoryAsync)
            .WithTags("Admin: audit").RequireAuthorization(View)
            .WithSummary("Audit history of a user, newest first: actions they performed and changes made to their account. Filters: action, from, to, skip/take.");
        app.MapGet("api/admin/audit", ListAsync)
            .WithTags("Admin: audit").RequireAuthorization(View)
            .WithSummary("Estate-wide audit log, newest first. Filters: action, entityType, entityId, search (actor name or user id), from, to, skip/take.");
        return app;
    }

    private static async Task<IResult> UserHistoryAsync(Guid id, string? action, DateTimeOffset? from, DateTimeOffset? to, int? skip, int? take,
        AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.Buildings).ThenInclude(b => b.Building).FirstOrDefaultAsync(u => u.Id == id, ct)
                   ?? throw ApiProblemException.NotFound("User not found");
        if (!scope.All && (user.AllBuildings || user.Buildings.Any(b => !scope.Allows(b.Building.Code))))
            throw ApiProblemException.Forbidden("User outside your scope");

        var q = db.AuditEntries.AsNoTracking().Where(a => a.ActorUserId == id || a.TargetUserId == id);
        q = ApplyCommon(q, action, from, to);
        return Results.Ok(await PageAsync(q, skip, take, ct));
    }

    private static async Task<IResult> ListAsync(string? action, string? entityType, string? entityId, string? search,
        DateTimeOffset? from, DateTimeOffset? to, int? skip, int? take,
        AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = db.AuditEntries.AsNoTracking();
        if (!scope.All)
        {
            // Same visibility rule as the user list: no estate-wide users, only people inside (or without) the caller's buildings.
            var visible = db.Users.Where(u => !u.AllBuildings && (u.Buildings.Count == 0 || u.Buildings.Any(b => scope.Codes.Contains(b.Building.Code)))).Select(u => u.Id);
            q = q.Where(a => (a.ActorUserId != null && visible.Contains(a.ActorUserId.Value)) || (a.TargetUserId != null && visible.Contains(a.TargetUserId.Value)));
        }
        if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(a => a.EntityType == entityType);
        if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(a => a.EntityId == entityId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = Guid.TryParse(s, out var userId)
                ? q.Where(a => a.ActorUserId == userId || a.TargetUserId == userId)
                : q.Where(a => a.ActorName != null && a.ActorName.Contains(s));
        }
        q = ApplyCommon(q, action, from, to);
        return Results.Ok(await PageAsync(q, skip, take, ct));
    }

    private static IQueryable<AuditEntry> ApplyCommon(IQueryable<AuditEntry> q, string? action, DateTimeOffset? from, DateTimeOffset? to)
    {
        if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action == action);
        if (from is { } f) q = q.Where(a => a.OccurredOnUtc >= f.UtcDateTime);
        if (to is { } t) q = q.Where(a => a.OccurredOnUtc <= t.UtcDateTime);
        return q;
    }

    private static async Task<PagedResult<AuditEntryDto>> PageAsync(IQueryable<AuditEntry> q, int? skip, int? take, CancellationToken ct)
    {
        var pageSkip = Math.Max(0, skip ?? 0);
        var pageTake = Math.Clamp(take ?? 50, 1, 200);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(a => a.OccurredOnUtc).ThenByDescending(a => a.Id).Skip(pageSkip).Take(pageTake)
            .Select(a => new AuditEntryDto(a.Id, new DateTimeOffset(a.OccurredOnUtc, TimeSpan.Zero), a.ActorUserId, a.ActorName,
                a.Action, a.EntityType, a.EntityId, a.TargetUserId, a.Changes, a.IpAddress))
            .ToListAsync(ct);
        return new PagedResult<AuditEntryDto>(items, total, pageSkip, pageTake);
    }
}
