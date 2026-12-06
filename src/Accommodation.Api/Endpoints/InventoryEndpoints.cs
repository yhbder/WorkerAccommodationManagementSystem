using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

public static class InventoryEndpoints
{
    private const string View = "Inventory.View";
    private const string Edit = "Inventory.Edit";

    /// <summary>Snapshots older than this are refused when a report is submitted (the device enforces 12h).</summary>
    private static readonly TimeSpan MaxSnapshotAge = TimeSpan.FromHours(24);

    public static IEndpointRouteBuilder MapInventory(this IEndpointRouteBuilder app)
    {
        app.MapGet("api/buildings/mine", MyBuildingsAsync)
            .WithTags("Buildings").RequireAuthorization()
            .WithSummary("Buildings in the caller's scope with live bed counts.");

        app.MapGet("api/buildings/{id:guid}", BuildingAsync)
            .WithTags("Buildings").RequireAuthorization();

        var inv = app.MapGroup("api/inventory").WithTags("Inventory");
        inv.MapGet("buildings/{id:guid}/snapshot", SnapshotAsync).RequireAuthorization(View)
            .WithSummary("Full floor/room/bed hierarchy of one building for offline counting.");
        inv.MapPost("reports", SubmitReportAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Submit a room (or building) count. Send Idempotency-Key so retries are safe.");
        inv.MapGet("reports", ReportsAsync).RequireAuthorization(View);
        inv.MapGet("reports/{id:guid}", ReportAsync).RequireAuthorization(View);

        app.MapGet("api/rooms/by-qr/{token}", RoomByQrAsync)
            .WithTags("Rooms").RequireAuthorization()
            .WithSummary("Resolve the token printed in a room's QR code.");

        var workers = app.MapGroup("api/workers").WithTags("Workers");
        workers.MapGet("", WorkersAsync).RequireAuthorization("Workers.View")
            .WithSummary("Workers in scope; national ID masked unless Workers.ViewSensitive.");
        workers.MapGet("{id:guid}", WorkerAsync).RequireAuthorization("Workers.View");
        return app;
    }

    private static async Task<IResult> MyBuildingsAsync(AppDbContext db, BuildingScope scope, CancellationToken ct) =>
        Results.Ok(await scope.Apply(db.Buildings.Where(b => b.IsActive)).OrderBy(b => b.Code).ToBuildingDtos().ToListAsync(ct));

    private static async Task<IResult> BuildingAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        await scope.EnsureAsync(id, ct);
        var dto = await db.Buildings.Where(b => b.Id == id).ToBuildingDtos().FirstAsync(ct);
        return Results.Ok(dto);
    }

    private static async Task<IResult> SnapshotAsync(Guid id, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        await scope.EnsureAsync(id, ct);
        var building = await db.Buildings.Where(b => b.Id == id).ToBuildingDtos().FirstAsync(ct);

        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.BuildingId == id)
            .Include(r => r.Beds).ThenInclude(b => b.Worker).ThenInclude(w => w!.Employer)
            .OrderBy(r => r.Floor.Number).ThenBy(r => r.Number)
            .ToListAsync(ct);

        var floors = await db.Floors.AsNoTracking()
            .Where(f => f.BuildingId == id)
            .OrderBy(f => f.Number)
            .Select(f => new FloorDto(f.Id, f.BuildingId, f.Number, f.Name,
                f.Rooms.Count,
                f.Rooms.SelectMany(r => r.Beds).Count(),
                f.Rooms.SelectMany(r => r.Beds).Count(b => b.Status == BedStatus.Occupied)))
            .ToListAsync(ct);

        var roomDtos = rooms.Select(r => new RoomDto(
            r.Id, r.FloorId, r.BuildingId, r.Number, r.Type, r.Capacity,
            r.Beds.Count(b => b.Status == BedStatus.Occupied),
            Mapping.RoomStatus(r.Beds), r.QrToken)).ToList();

        var bedDtos = rooms.SelectMany(r => r.Beds.OrderBy(b => b.Code).Select(b => new BedDto(
            b.Id, r.Id, b.Code, b.Status, b.WorkerId,
            b.Worker?.FullName, b.Worker?.EmployeeNumber, b.Worker?.Employer.Name))).ToList();

        return Results.Ok(new BuildingSnapshotDto(building, floors, roomDtos, bedDtos, clock.GetUtcNow()));
    }

    private static async Task<IResult> SubmitReportAsync(
        SubmitInventoryRequest request, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (request.Beds is null || request.Beds.Count == 0)
            throw ApiProblemException.Validation(nameof(request.Beds), "At least one observed bed is required.");
        if (now - request.SnapshotAt > MaxSnapshotAge)
            throw ApiProblemException.Conflict("Snapshot too old", "Download a fresh building snapshot before submitting a count.");
        if (request.CountedAt > now.AddMinutes(10))
            throw ApiProblemException.Validation(nameof(request.CountedAt), "CountedAt is in the future.");

        var building = await scope.EnsureAsync(request.BuildingId, ct);

        Room? room = null;
        if (request.RoomId is { } roomId)
        {
            room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId && r.BuildingId == building.Id, ct)
                   ?? throw ApiProblemException.Validation(nameof(request.RoomId), "Room does not belong to the building.");
        }

        var bedIds = request.Beds.Select(b => b.BedId).Distinct().ToList();
        if (bedIds.Count != request.Beds.Count)
            throw ApiProblemException.Validation(nameof(request.Beds), "A bed appears more than once.");

        var beds = await db.Beds.Where(b => bedIds.Contains(b.Id) && b.Room.BuildingId == building.Id
                                            && (room == null || b.RoomId == room.Id))
            .ToDictionaryAsync(b => b.Id, ct);
        if (beds.Count != bedIds.Count)
            throw ApiProblemException.Validation(nameof(request.Beds), "One or more beds do not belong to the room/building.");

        var report = new InventoryReport
        {
            Id = Guid.NewGuid(),
            BuildingId = building.Id,
            RoomId = room?.Id,
            SnapshotAt = request.SnapshotAt,
            CountedAt = request.CountedAt,
            ReceivedAt = now,
            CountedByUserId = http.User.UserId(),
            CountedByName = http.User.DisplayName(),
            Note = request.Note,
            BedsCounted = request.Beds.Count
        };
        foreach (var o in request.Beds)
        {
            var discrepancy = o.Discrepancy != DiscrepancyKind.None || o.ObservedStatus != o.ExpectedStatus;
            if (discrepancy) report.Discrepancies++;
            report.Lines.Add(new InventoryReportLine
            {
                Id = Guid.NewGuid(),
                BedId = o.BedId,
                ExpectedStatus = o.ExpectedStatus,
                ObservedStatus = o.ObservedStatus,
                Discrepancy = o.Discrepancy == DiscrepancyKind.None && discrepancy ? DiscrepancyKind.Other : o.Discrepancy,
                ObservedWorkerEmployeeNumber = o.ObservedWorkerEmployeeNumber,
                Note = o.Note
            });
        }
        report.Resolved = report.Discrepancies == 0;

        db.InventoryReports.Add(report);

        if (request.Beds.Any(b => b.AttachmentIds is { Count: > 0 }))
        {
            var ids = request.Beds.SelectMany(b => b.AttachmentIds ?? []).Distinct().ToList();
            await db.Attachments.Where(a => ids.Contains(a.Id) && a.EntityId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.EntityId, report.Id).SetProperty(a => a.EntityType, "InventoryReport"), ct);
        }

        await db.SaveChangesAsync(ct);
        report.Building = building;
        report.Room = room;
        return Results.Created($"/api/inventory/reports/{report.Id}", report.ToDto());
    }

    private static async Task<IResult> ReportsAsync(string? buildingCode, int? take, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = db.InventoryReports.AsNoTracking().Include(r => r.Building).Include(r => r.Room).AsQueryable();
        if (!scope.All) q = q.Where(r => scope.Codes.Contains(r.Building.Code));
        if (!string.IsNullOrWhiteSpace(buildingCode))
        {
            if (!scope.Allows(buildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(r => r.Building.Code == buildingCode);
        }
        var items = await q.OrderByDescending(r => r.CountedAt).Take(Math.Clamp(take ?? 100, 1, 500)).ToListAsync(ct);
        return Results.Ok(items.Select(r => r.ToDto()).ToList());
    }

    private static async Task<IResult> ReportAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var r = await db.InventoryReports.AsNoTracking().Include(x => x.Building).Include(x => x.Room)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return Results.Problem(title: "Report not found", statusCode: 404);
        if (!scope.Allows(r.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        return Results.Ok(r.ToDto());
    }

    private static async Task<IResult> RoomByQrAsync(string token, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().Include(r => r.Building).Include(r => r.Floor)
            .FirstOrDefaultAsync(r => r.QrToken == token, ct);
        if (room is null) return Results.Problem(title: "Unknown room code", statusCode: 404);
        if (!scope.Allows(room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        return Results.Ok(new RoomQrResolutionDto(room.Id, room.Number, room.BuildingId, room.Building.Code, room.Building.Name, room.Floor.Number));
    }

    private static async Task<IResult> WorkersAsync(string? search, string? buildingCode, int? skip, int? take,
        HttpContext http, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var unmask = http.User.CanViewSensitive();
        var beds = db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).Where(b => b.WorkerId != null);
        if (!scope.All) beds = beds.Where(b => scope.Codes.Contains(b.Room.Building.Code));
        if (!string.IsNullOrWhiteSpace(buildingCode)) beds = beds.Where(b => b.Room.Building.Code == buildingCode);

        var q = from w in db.Workers.AsNoTracking().Include(w => w.Employer)
                join b in beds on w.Id equals b.WorkerId into bb
                from b in bb.DefaultIfEmpty()
                where w.IsActive && (scope.All && string.IsNullOrEmpty(buildingCode) || b != null)
                select new { w, b };
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(x => x.w.FullName.Contains(search) || x.w.EmployeeNumber.Contains(search));

        var total = await q.CountAsync(ct);
        var page = await q.OrderBy(x => x.w.FullName).Skip(skip ?? 0).Take(Math.Clamp(take ?? 50, 1, 200)).ToListAsync(ct);
        return Results.Ok(new Contracts.Common.PagedResult<WorkerDto>(
            page.Select(x => x.w.ToDto(x.b, unmask)).ToList(), total, skip ?? 0, take ?? 50));
    }

    private static async Task<IResult> WorkerAsync(Guid id, HttpContext http, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var w = await db.Workers.AsNoTracking().Include(w => w.Employer).FirstOrDefaultAsync(w => w.Id == id, ct);
        if (w is null) return Results.Problem(title: "Worker not found", statusCode: 404);
        var bed = await db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(r => r.Building).FirstOrDefaultAsync(b => b.WorkerId == id, ct);
        if (bed is not null && !scope.Allows(bed.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        return Results.Ok(w.ToDto(bed, http.User.CanViewSensitive()));
    }
}
