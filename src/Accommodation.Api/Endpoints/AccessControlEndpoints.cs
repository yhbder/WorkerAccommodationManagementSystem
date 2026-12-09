using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.AccessControl;
using Accommodation.Contracts.Common;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Access-control groups and the command log. Commands are produced by movements and the daily sweeps; here the
/// office reads them, retries them, and in manual mode confirms the ones the security desk did by hand.
/// </summary>
public static class AccessControlEndpoints
{
    private const string View = "AccessControl.View";
    private const string Edit = "AccessControl.Edit";

    public static IEndpointRouteBuilder MapAccessControl(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/access-control").WithTags("Access control");
        g.MapGet("summary", SummaryAsync).RequireAuthorization(View);
        g.MapGet("groups", ListGroupsAsync).RequireAuthorization(View);
        g.MapPost("groups", CreateGroupAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("groups/{id:guid}", UpdateGroupAsync).RequireAuthorization(Edit);
        g.MapGet("commands", ListCommandsAsync).RequireAuthorization(View)
            .WithSummary("Paged command log; filters: status, type, buildingCode, workerId, from, to (created date), search, skip/take.");
        g.MapGet("commands/{id:guid}", GetCommandAsync).RequireAuthorization(View);
        g.MapPost("commands/{id:guid}/retry", RetryAsync).RequireAuthorization(Edit).WithSummary("Puts a failed or waiting command at the front of the queue.");
        g.MapPost("commands/{id:guid}/complete", CompleteAsync).RequireAuthorization(Edit).WithSummary("Records that the security desk applied the command by hand.");
        g.MapPost("commands/{id:guid}/cancel", CancelAsync).RequireAuthorization(Edit);
        g.MapPost("run", RunAsync).RequireAuthorization(Edit).WithSummary("Runs the dispatcher now, including the daily expiry sweep and reconciliation.");
        return app;
    }

    private static IQueryable<AccessCommand> Scoped(AppDbContext db, BuildingScope scope)
    {
        var q = db.AccessCommands.AsNoTracking().Include(c => c.Worker).Include(c => c.AccessGroup).ThenInclude(g => g.Building).Include(c => c.Movement);
        return scope.All ? q : q.Where(c => c.AccessGroup.Building == null || scope.Codes.Contains(c.AccessGroup.Building.Code));
    }

    private static async Task<IResult> SummaryAsync(AppDbContext db, BuildingScope scope, AccessControlService service, TimeProvider clock, CancellationToken ct)
    {
        var settings = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct) ?? new SystemSettings();
        var today = clock.GetUtcNow().Date;
        var q = Scoped(db, scope);
        return Results.Ok(new AccessControlSummaryDto(settings.AccessControlMode, await service.ProviderAsync(ct) is not null,
            await q.CountAsync(c => c.Status == AccessCommandStatus.Pending, ct),
            await q.CountAsync(c => c.Status == AccessCommandStatus.Failed, ct),
            // "Completed today" means done (by the vendor or by hand); a cancelled command also carries CompletedAt but was never done.
            await q.CountAsync(c => c.CompletedAt != null && c.CompletedAt >= today && c.Status != AccessCommandStatus.Cancelled, ct),
            AccessControlService.LastReconciliationAt, AccessControlService.LastReconciliationQueued));
    }

    private static async Task<IResult> ListGroupsAsync(AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = db.AccessGroups.AsNoTracking().Include(g => g.Building).AsQueryable();
        if (!scope.All) q = q.Where(g => g.Building == null || scope.Codes.Contains(g.Building.Code));
        var groups = await q.OrderBy(g => g.Building == null ? "" : g.Building.Code).ThenBy(g => g.Code).ToListAsync(ct);
        var ids = groups.Select(g => g.Id).ToList();
        var pending = await db.AccessCommands.Where(c => ids.Contains(c.AccessGroupId) && (c.Status == AccessCommandStatus.Pending || c.Status == AccessCommandStatus.Failed))
            .GroupBy(c => c.AccessGroupId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return Results.Ok(groups.Select(g => ToDto(g, pending.GetValueOrDefault(g.Id))).ToList());
    }

    private static async Task<IResult> CreateGroupAsync(SaveAccessGroupRequest request, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var g = new AccessGroup { Id = Guid.NewGuid() };
        await ApplyAsync(g, request, db, scope, ct);
        db.AccessGroups.Add(g);
        await db.SaveChangesAsync(ct);
        g.Building = g.BuildingId is null ? null : await db.Buildings.AsNoTracking().FirstAsync(b => b.Id == g.BuildingId, ct);
        return Results.Created($"/api/access-control/groups/{g.Id}", ToDto(g, 0));
    }

    private static async Task<IResult> UpdateGroupAsync(Guid id, SaveAccessGroupRequest request, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var g = await db.AccessGroups.Include(x => x.Building).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (g is null) return Results.Problem(title: "Access group not found", statusCode: 404);
        await ApplyAsync(g, request, db, scope, ct);
        await db.SaveChangesAsync(ct);
        g.Building = g.BuildingId is null ? null : await db.Buildings.AsNoTracking().FirstAsync(b => b.Id == g.BuildingId, ct);
        var pending = await db.AccessCommands.CountAsync(c => c.AccessGroupId == id && (c.Status == AccessCommandStatus.Pending || c.Status == AccessCommandStatus.Failed), ct);
        return Results.Ok(ToDto(g, pending));
    }

    private static async Task ApplyAsync(AccessGroup g, SaveAccessGroupRequest r, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var code = r.Code?.Trim().ToUpperInvariant() ?? "";
        var name = r.Name?.Trim() ?? "";
        if (code.Length is 0 or > 50) throw ApiProblemException.Validation(nameof(r.Code), "Code is required (at most 50 characters).");
        if (name.Length is 0 or > 200) throw ApiProblemException.Validation(nameof(r.Name), "Name is required (at most 200 characters).");
        if (r.ExternalId is { Length: > 100 }) throw ApiProblemException.Validation(nameof(r.ExternalId), "External id must be at most 100 characters.");
        if (await db.AccessGroups.AnyAsync(x => x.Code == code && x.Id != g.Id, ct)) throw ApiProblemException.Conflict("Group code already in use");
        if (r.BuildingId is { } buildingId) await scope.EnsureAsync(buildingId, ct);
        else if (!scope.All) throw ApiProblemException.Forbidden("Estate-wide groups need access to all buildings");
        g.Code = code;
        g.Name = name;
        g.NameAr = Names.Clean(r.NameAr, nameof(r.NameAr));
        g.BuildingId = r.BuildingId;
        g.IsRestricted = r.IsRestricted;
        g.IsActive = r.IsActive;
        g.ExternalId = string.IsNullOrWhiteSpace(r.ExternalId) ? null : r.ExternalId.Trim();
    }

    private static async Task<IResult> ListCommandsAsync(AccessCommandStatus? status, AccessCommandType? type, string? buildingCode, Guid? workerId, DateOnly? from, DateOnly? to,
        string? search, int? skip, int? take, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = Scoped(db, scope);
        if (status is { } s) q = q.Where(c => c.Status == s);
        if (type is { } t) q = q.Where(c => c.Type == t);
        if (!string.IsNullOrWhiteSpace(buildingCode))
        {
            if (!scope.Allows(buildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(c => c.AccessGroup.Building != null && c.AccessGroup.Building.Code == buildingCode);
        }
        if (workerId is { } w) q = q.Where(c => c.WorkerId == w);
        if (from is { } f) { var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(c => c.CreatedAt >= start); }
        if (to is { } tt) { var end = new DateTimeOffset(tt.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(c => c.CreatedAt < end); }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            q = q.Where(c => c.Worker.EmployeeNumber.Contains(text) || c.Worker.FullName.Contains(text) || c.AccessGroup.Code.Contains(text) || (c.Movement != null && c.Movement.Number.Contains(text)));
        }
        var pageTake = Math.Clamp(take is null or <= 0 ? 25 : take.Value, 1, 500);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(c => c.Status == AccessCommandStatus.Failed ? 0 : c.Status == AccessCommandStatus.Pending ? 1 : 2).ThenByDescending(c => c.CreatedAt)
            .Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        return Results.Ok(new PagedResult<AccessCommandDto>(items.Select(ToDto).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> GetCommandAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var c = await Scoped(db, scope).FirstOrDefaultAsync(x => x.Id == id, ct);
        return c is null ? Results.Problem(title: "Command not found", statusCode: 404) : Results.Ok(ToDto(c));
    }

    private static async Task<IResult> RetryAsync(Guid id, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var c = await LoadForEditAsync(id, db, scope, ct);
        if (c is null) return Results.Problem(title: "Command not found", statusCode: 404);
        if (!c.IsOpen) throw ApiProblemException.Conflict("Command is closed", $"The command is {c.Status}.");
        c.Status = AccessCommandStatus.Pending;
        c.NextAttemptAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(c));
    }

    private static async Task<IResult> CompleteAsync(Guid id, CompleteAccessCommandRequest request, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        if (request.Note is { Length: > 2000 }) throw ApiProblemException.Validation(nameof(request.Note), "Note must be at most 2000 characters.");
        var c = await LoadForEditAsync(id, db, scope, ct);
        if (c is null) return Results.Problem(title: "Command not found", statusCode: 404);
        if (!c.IsOpen) throw ApiProblemException.Conflict("Command is closed", $"The command is {c.Status}.");
        var now = clock.GetUtcNow();
        c.Status = AccessCommandStatus.ManuallyCompleted;
        c.CompletedAt = now;
        c.CompletedByUserId = http.User.UserId();
        c.CompletedByName = http.User.DisplayName();
        c.CompletionNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        c.NextAttemptAt = null;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(c));
    }

    private static async Task<IResult> CancelAsync(Guid id, CompleteAccessCommandRequest request, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var c = await LoadForEditAsync(id, db, scope, ct);
        if (c is null) return Results.Problem(title: "Command not found", statusCode: 404);
        if (!c.IsOpen) throw ApiProblemException.Conflict("Command is closed", $"The command is {c.Status}.");
        c.Status = AccessCommandStatus.Cancelled;
        c.CompletedAt = clock.GetUtcNow();
        c.CompletedByUserId = http.User.UserId();
        c.CompletedByName = http.User.DisplayName();
        c.CompletionNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        c.NextAttemptAt = null;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(c));
    }

    private static async Task<IResult> RunAsync(AccessControlDispatcher dispatcher, CancellationToken ct)
    {
        var (confirmed, expired, reconciled) = await dispatcher.RunOnceAsync(ct, forceDaily: true);
        return Results.Ok(new { confirmed, expiredContractRevokes = expired, reconciliationCommands = reconciled });
    }

    private static async Task<AccessCommand?> LoadForEditAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var c = await db.AccessCommands.Include(x => x.Worker).Include(x => x.AccessGroup).ThenInclude(g => g.Building).Include(x => x.Movement).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return null;
        if (c.AccessGroup.Building is { } b && !scope.Allows(b.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        return c;
    }

    public static AccessGroupDto ToDto(AccessGroup g, int pending) =>
        new(g.Id, g.Code, g.Name, g.BuildingId, g.Building?.Code, Names.OrNull(g.Building?.Name, g.Building?.NameAr), g.IsRestricted, g.IsActive, g.ExternalId, pending, g.NameAr);

    public static AccessCommandDto ToDto(AccessCommand c) =>
        new(c.Id, c.Type, c.Status, c.Trigger, c.WorkerId, c.Worker.EmployeeNumber, Names.Of(c.Worker.FullName, c.Worker.FullNameAr), c.AccessGroupId, c.AccessGroup.Code, Names.Of(c.AccessGroup.Name, c.AccessGroup.NameAr),
            c.AccessGroup.Building?.Code, c.MovementId, c.Movement?.Number, c.Attempts, c.NextAttemptAt, c.LastError, c.ExternalReference,
            c.CreatedAt, c.SentAt, c.CompletedAt, c.CompletedByName, c.CompletionNote);
}
