using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Common;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>Per-user audit history: everything the user did (actor) and everything done to their account (target).</summary>
public static class AuditEndpoints
{
    public static IEndpointRouteBuilder MapAudit(this IEndpointRouteBuilder app)
    {
        app.MapGet("api/admin/users/{id:guid}/audit", UserHistoryAsync)
            .WithTags("Admin: users").RequireAuthorization("Users.View")
            .WithSummary("Audit history of a user, newest first: actions they performed and changes made to their account. Filters: action, from, to, skip/take.");
        return app;
    }

    private static async Task<IResult> UserHistoryAsync(Guid id, string? action, DateTimeOffset? from, DateTimeOffset? to, int? skip, int? take,
        AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Include(u => u.Buildings).ThenInclude(b => b.Building).FirstOrDefaultAsync(u => u.Id == id, ct)
                   ?? throw ApiProblemException.NotFound("User not found");
        if (!scope.All && (user.AllBuildings || user.Buildings.Any(b => !scope.Allows(b.Building.Code))))
            throw ApiProblemException.Forbidden("User outside your scope");

        var q = db.Set<Data.Entities.AuditEntry>().AsNoTracking().Where(a => a.ActorUserId == id || a.TargetUserId == id);
        if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action == action);
        if (from is { } f) q = q.Where(a => a.OccurredOnUtc >= f.UtcDateTime);
        if (to is { } t) q = q.Where(a => a.OccurredOnUtc <= t.UtcDateTime);

        var pageSkip = Math.Max(0, skip ?? 0);
        var pageTake = Math.Clamp(take ?? 50, 1, 200);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(a => a.OccurredOnUtc).ThenByDescending(a => a.Id).Skip(pageSkip).Take(pageTake)
            .Select(a => new AuditEntryDto(a.Id, new DateTimeOffset(a.OccurredOnUtc, TimeSpan.Zero), a.ActorUserId, a.ActorName,
                a.Action, a.EntityType, a.EntityId, a.TargetUserId, a.Changes, a.IpAddress))
            .ToListAsync(ct);
        return Results.Ok(new PagedResult<AuditEntryDto>(items, total, pageSkip, pageTake));
    }
}
