using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Movements;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Accommodation movements: request, approve or reject, cancel, bulk check-in / transfer, and the history per
/// worker. The rules live in <see cref="MovementService"/>. Permissions: Movements.View / Movements.Edit; the
/// approver must not be the requester. A movement is visible when either of its beds is inside the caller's scope.
/// </summary>
public static class MovementEndpoints
{
    private const string View = "Movements.View";
    private const string Edit = "Movements.Edit";

    public static IEndpointRouteBuilder MapMovements(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/movements").WithTags("Movements");
        g.MapGet("", ListAsync).RequireAuthorization(View)
            .WithSummary("Paged movements, newest first; filters: workerId, buildingCode, type, status, pending, from/to, search, skip/take.");
        g.MapGet("{id:guid}", GetAsync).RequireAuthorization(View);
        g.MapGet("capacity/{employerId:guid}", CapacityAsync).RequireAuthorization(View)
            .WithSummary("Contracted vs. occupied and reserved beds of an employer, with the over-contract policy.");
        g.MapPost("", RequestAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Request a movement. Executed at once unless the settings (or an over-contract exception) require approval.");
        g.MapPost("bulk", BulkAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Bulk check-in or transfer: all items are validated, then executed in one transaction or all wait for approval.");
        g.MapPost("{id:guid}/approve", ApproveAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Approve and execute a pending movement (not your own request).");
        g.MapPost("{id:guid}/reject", RejectAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPost("{id:guid}/cancel", CancelAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Withdraw a pending request or release an active reservation.");

        app.MapGet("api/workers/{id:guid}/movements", WorkerHistoryAsync).WithTags("Movements").RequireAuthorization(View)
            .WithSummary("The worker's accommodation history, newest first.");
        return app;
    }

    private static IQueryable<Movement> Scoped(AppDbContext db, BuildingScope scope)
    {
        var q = db.Movements.AsNoTracking()
            .Include(m => m.Worker).ThenInclude(w => w.Employer)
            .Include(m => m.FromBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
            .Include(m => m.ToBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building);
        if (scope.All) return q;
        var codes = scope.Codes;
        return q.Where(m => (m.FromBed != null && codes.Contains(m.FromBed.Room.Building.Code))
                            || (m.ToBed != null && codes.Contains(m.ToBed.Room.Building.Code)));
    }

    private static async Task<IResult> ListAsync(Guid? workerId, string? buildingCode, MovementType? type, MovementStatus? status, bool? pending,
        DateOnly? from, DateOnly? to, string? search, int? skip, int? take, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = Scoped(db, scope);
        if (workerId is { } w) q = q.Where(m => m.WorkerId == w);
        if (!string.IsNullOrWhiteSpace(buildingCode))
        {
            if (!scope.Allows(buildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(m => (m.FromBed != null && m.FromBed.Room.Building.Code == buildingCode) || (m.ToBed != null && m.ToBed.Room.Building.Code == buildingCode));
        }
        if (type is { } t) q = q.Where(m => m.Type == t);
        if (status is { } s) q = q.Where(m => m.Status == s);
        if (pending is { } p) q = p ? q.Where(m => m.Status == MovementStatus.Requested) : q.Where(m => m.Status != MovementStatus.Requested);
        if (from is { } f) { var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(m => m.RequestedAt >= start); }
        if (to is { } e) { var end = new DateTimeOffset(e.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(m => m.RequestedAt < end); }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            q = q.Where(m => m.Number.Contains(term) || m.Worker.FullName.Contains(term) || m.Worker.EmployeeNumber.Contains(term));
        }

        var pageTake = Math.Clamp(take is null or <= 0 ? 25 : take.Value, 1, 200);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(m => m.RequestedAt).Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        return Results.Ok(new PagedResult<MovementDto>(items.Select(ToDto).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var m = await Scoped(db, scope).FirstOrDefaultAsync(x => x.Id == id, ct);
        return m is null ? Results.Problem(title: "Movement not found", statusCode: 404) : Results.Ok(ToDto(m));
    }

    private static async Task<IResult> WorkerHistoryAsync(Guid id, int? skip, int? take, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        if (!await db.Workers.AnyAsync(w => w.Id == id, ct)) return Results.Problem(title: "Worker not found", statusCode: 404);
        var q = Scoped(db, scope).Where(m => m.WorkerId == id);
        var pageTake = Math.Clamp(take is null or <= 0 ? 50 : take.Value, 1, 200);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(m => m.RequestedAt).Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        return Results.Ok(new PagedResult<MovementDto>(items.Select(ToDto).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> CapacityAsync(Guid employerId, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var employer = await db.Employers.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employerId, ct);
        if (employer is null) return Results.Problem(title: "Employer not found", statusCode: 404);
        var cap = await contracts.CapacityAsync(employerId, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), ct);
        var settings = await contracts.SettingsAsync(ct);
        return Results.Ok(new EmployerCapacityDto(employer.Id, Names.Of(employer.Name, employer.NameAr), cap.Contracted, cap.Occupied, cap.Reserved, cap.Free, settings.OverContractPolicy,
            cap.RoomIds, cap.FreeOutsideRooms));
    }

    private static async Task<IResult> RequestAsync(RequestMovementRequest request, MovementService movements, AppDbContext db, CancellationToken ct)
    {
        var m = await movements.RequestAsync(request, ct);
        return Results.Created($"/api/movements/{m.Id}", await ReloadAsync(m.Id, db, ct));
    }

    private static async Task<IResult> BulkAsync(BulkMovementRequest request, MovementService movements, AppDbContext db, CancellationToken ct)
    {
        var (batch, items, pending) = await movements.BulkAsync(request, ct);
        var ids = items.Select(m => m.Id).ToList();
        db.ChangeTracker.Clear();
        var dtos = (await Loaded(db).Where(m => ids.Contains(m.Id)).ToListAsync(ct)).OrderBy(m => m.Number).Select(ToDto).ToList();
        return Results.Created("/api/movements", new BulkMovementResult(batch, dtos, pending));
    }

    private static async Task<IResult> ApproveAsync(Guid id, DecideMovementRequest? request, MovementService movements, AppDbContext db, CancellationToken ct) =>
        Results.Ok(await ReloadAsync((await movements.ApproveAsync(id, request?.Note, ct)).Id, db, ct));

    private static async Task<IResult> RejectAsync(Guid id, DecideMovementRequest? request, MovementService movements, AppDbContext db, CancellationToken ct) =>
        Results.Ok(await ReloadAsync((await movements.RejectAsync(id, request?.Note, ct)).Id, db, ct));

    private static async Task<IResult> CancelAsync(Guid id, DecideMovementRequest? request, MovementService movements, AppDbContext db, CancellationToken ct) =>
        Results.Ok(await ReloadAsync((await movements.CancelAsync(id, request?.Note, ct)).Id, db, ct));

    private static IQueryable<Movement> Loaded(AppDbContext db) =>
        db.Movements.AsNoTracking()
            .Include(m => m.Worker).ThenInclude(w => w.Employer)
            .Include(m => m.FromBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
            .Include(m => m.ToBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building);

    /// <summary>Re-reads the committed row with its navigations so the response reflects exactly what was stored.</summary>
    private static async Task<MovementDto> ReloadAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        return ToDto(await Loaded(db).FirstAsync(m => m.Id == id, ct));
    }

    public static MovementDto ToDto(Movement m) =>
        new(m.Id, m.Number, m.Type, m.Status,
            m.WorkerId, m.Worker.EmployeeNumber, Names.Of(m.Worker.FullName, m.Worker.FullNameAr), m.Worker.EmployerId, Names.Of(m.Worker.Employer.Name, m.Worker.Employer.NameAr),
            m.FromBedId, m.FromLocation, m.FromBed?.Room.Building.Code,
            m.ToBedId, m.ToLocation, m.ToBed?.Room.Building.Code,
            m.Reason, m.OverContract, m.ExceptionReason, m.RequiresApproval,
            m.RequestedByUserId, m.RequestedByName, m.RequestedAt,
            m.DecidedByName, m.DecidedAt, m.DecisionNote,
            m.ExecutedAt, m.ExecutedByName,
            m.ReservedUntil, m.KeyHandedOver, m.CardHandedOver,
            m.InspectionPassed, m.InspectionNotes, m.BatchId);
}
