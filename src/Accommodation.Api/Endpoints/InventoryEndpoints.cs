using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

public static class InventoryEndpoints
{
    private const string View = "Inventory.View";
    private const string Edit = "Inventory.Edit";
    /// <summary>Photos attached to a count as a whole (per-bed photos use <see cref="InventoryReportLine.AttachmentEntity"/>).</summary>
    public const string AttachmentEntity = "InventoryReport";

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
        inv.MapGet("reports/{id:guid}", ReportAsync).RequireAuthorization(View)
            .WithSummary("One count with every counted bed, its photos and the office's resolution per line.");
        inv.MapPost("reports/{id:guid}/resolve", ResolveReportAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Resolve discrepancy lines: Confirmed updates the bed, Dismissed keeps the system, RaiseMaintenance opens a linked request.");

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
            .Include(r => r.Beds).ThenInclude(b => b.ReservedForWorker)
            .OrderBy(r => r.Floor.Number).ThenBy(r => r.Number)
            .ToListAsync(ct);

        var floors = await db.Floors.AsNoTracking()
            .Where(f => f.BuildingId == id)
            .OrderBy(f => f.Number)
            .Select(f => new FloorDto(f.Id, f.BuildingId, f.Number, f.Name,
                f.Rooms.Count,
                f.Rooms.SelectMany(r => r.Beds).Count(),
                f.Rooms.SelectMany(r => r.Beds).Count(b => b.Status == BedStatus.Occupied), f.NameAr))
            .ToListAsync(ct);

        var roomDtos = rooms.Select(r => new RoomDto(
            r.Id, r.FloorId, r.BuildingId, r.Number, r.Type, r.Capacity,
            r.Beds.Count(b => b.Status == BedStatus.Occupied),
            Mapping.RoomStatus(r.Beds), r.QrToken)).ToList();

        var bedDtos = rooms.SelectMany(r => r.Beds.OrderBy(b => b.Code).Select(b => new BedDto(
            b.Id, r.Id, b.Code, b.Status, b.WorkerId,
            Names.OrNull(b.Worker?.FullName, b.Worker?.FullNameAr), b.Worker?.EmployeeNumber, Names.OrNull(b.Worker?.Employer.Name, b.Worker?.Employer.NameAr),
            b.Status == BedStatus.Reserved ? Names.OrNull(b.ReservedForWorker?.FullName, b.ReservedForWorker?.FullNameAr) : null,
            b.Status == BedStatus.Reserved ? b.ReservedForWorker?.EmployeeNumber : null))).ToList();

        return Results.Ok(new BuildingSnapshotDto(building, floors, roomDtos, bedDtos, clock.GetUtcNow()));
    }

    private static async Task<IResult> SubmitReportAsync(
        SubmitInventoryRequest request, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, NotificationService notifications, CancellationToken ct)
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
        var lineByBed = new Dictionary<Guid, InventoryReportLine>();
        foreach (var o in request.Beds)
        {
            var discrepancy = o.Discrepancy != DiscrepancyKind.None || o.ObservedStatus != o.ExpectedStatus;
            if (discrepancy) report.Discrepancies++;
            var line = new InventoryReportLine
            {
                Id = Guid.NewGuid(),
                BedId = o.BedId,
                ExpectedStatus = o.ExpectedStatus,
                ObservedStatus = o.ObservedStatus,
                Discrepancy = o.Discrepancy == DiscrepancyKind.None && discrepancy ? DiscrepancyKind.Other : o.Discrepancy,
                ObservedWorkerEmployeeNumber = o.ObservedWorkerEmployeeNumber,
                Note = o.Note
            };
            report.Lines.Add(line);
            lineByBed[o.BedId] = line;
        }
        report.Resolved = report.Discrepancies == 0;

        db.InventoryReports.Add(report);
        await db.SaveChangesAsync(ct);

        // Photos were uploaded ahead of the count (EntityId null); link each one to the bed's line so the
        // office sees them next to the discrepancy.
        foreach (var o in request.Beds.Where(b => b.AttachmentIds is { Count: > 0 }))
        {
            var ids = o.AttachmentIds!.Distinct().ToList();
            var lineId = lineByBed[o.BedId].Id;
            await db.Attachments.Where(a => ids.Contains(a.Id) && a.EntityId == null)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.EntityId, lineId).SetProperty(a => a.EntityType, InventoryReportLine.AttachmentEntity), ct);
        }

        report.Building = building;
        report.Room = room;
        await notifications.InventoryCountSubmittedAsync(report, ct);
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

    private static async Task<IResult> ReportAsync(Guid id, AppDbContext db, BuildingScope scope, AttachmentStorage storage, CancellationToken ct)
    {
        var head = await db.InventoryReports.AsNoTracking().Where(r => r.Id == id).Select(r => new { r.Building.Code }).FirstOrDefaultAsync(ct);
        if (head is null) return Results.Problem(title: "Report not found", statusCode: 404);
        if (!scope.Allows(head.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        return Results.Ok(await DetailAsync(id, db, storage, ct));
    }

    /// <summary>
    /// Applies the office's decision to the given discrepancy lines. Lines may be resolved over several calls;
    /// the report is Resolved once every discrepancy line has an action. Validation fails before anything is
    /// written, and one SaveChanges commits the bed updates, the new requests and the line stamps together.
    /// </summary>
    private static async Task<IResult> ResolveReportAsync(Guid id, ResolveInventoryReportRequest request, HttpContext http, AppDbContext db,
        BuildingScope scope, AttachmentStorage storage, MovementService movements, TimeProvider clock, CancellationToken ct)
    {
        if (request.Lines is null || request.Lines.Count == 0)
            throw ApiProblemException.Validation(nameof(request.Lines), "At least one line action is required.");
        if (request.Lines.Select(l => l.LineId).Distinct().Count() != request.Lines.Count)
            throw ApiProblemException.Validation(nameof(request.Lines), "A line appears more than once.");
        if (request.ResolutionNote is { Length: > 2000 })
            throw ApiProblemException.Validation(nameof(request.ResolutionNote), "Resolution note must be at most 2000 characters.");
        if (request.Lines.Any(l => l.Note is { Length: > 1000 }))
            throw ApiProblemException.Validation(nameof(request.Lines), "A line note must be at most 1000 characters.");

        // Confirming a line changes beds: their rows are locked first, so the confirmation works on the committed
        // state and a check-in that ran meanwhile is not overwritten by what the clerk saw earlier.
        return await db.WithLockedBedsAsync(async c => (IEnumerable<Guid>?)await db.InventoryReportLines.AsNoTracking().Where(l => l.ReportId == id).Select(l => l.BedId).ToListAsync(c), async _ =>
        {
        var report = await db.InventoryReports.Include(r => r.Building).Include(r => r.Room).Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (report is null) return Results.Problem(title: "Report not found", statusCode: 404);
        if (!scope.Allows(report.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        if (report.Resolved)
            throw ApiProblemException.Conflict("Report already resolved", "Every discrepancy of this count has already been resolved.");

        var lines = report.Lines.ToDictionary(l => l.Id);
        var bedIds = report.Lines.Select(l => l.BedId).ToList();
        var beds = await db.Beds.Include(b => b.Room).Where(b => bedIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);

        var now = clock.GetUtcNow();
        var userId = http.User.UserId();
        var userName = http.User.DisplayName();
        var raised = new List<MaintenanceRequest>();

        foreach (var action in request.Lines)
        {
            if (!lines.TryGetValue(action.LineId, out var line))
                throw ApiProblemException.Validation(nameof(request.Lines), $"Line {action.LineId} does not belong to this report.");
            if (!line.IsDiscrepancy)
                throw ApiProblemException.Validation(nameof(request.Lines), $"Line {action.LineId} has no discrepancy to resolve.");
            if (!beds.TryGetValue(line.BedId, out var bed))
                throw ApiProblemException.Conflict("Bed no longer exists", $"The bed counted on line {action.LineId} has been removed; dismiss the line.");
            if (line.Resolved)
                throw ApiProblemException.Conflict("Line already resolved", $"Bed {bed.Room.Number}/{bed.Code} was resolved by {line.ResolvedByName} on {line.ResolvedAt:yyyy-MM-dd HH:mm} UTC.");
            var note = string.IsNullOrWhiteSpace(action.Note) ? null : action.Note.Trim();

            switch (action.Action)
            {
                case InventoryResolutionAction.Confirmed:
                    await ApplyObservedStateAsync(line, bed, report, note, db, movements, now, ct);
                    break;
                case InventoryResolutionAction.Dismissed:
                    break;
                case InventoryResolutionAction.RaiseMaintenance:
                    var description = note ?? line.Note ?? $"Inventory count {report.CountedAt:yyyy-MM-dd}: {line.Discrepancy}";
                    var mr = MaintenanceEndpoints.NewRequest(report.Building, bed.Room, bed, MaintenanceCategory.Furniture, MaintenancePriority.Normal,
                        description, affectsBedAvailability: true, userId, userName, now,
                        MaintenanceEvents.RaisedFromInventory(now, userId, userName, bed.Room.Number, report.CountedAt, line.Discrepancy));
                    db.MaintenanceRequests.Add(mr);
                    raised.Add(mr);
                    line.MaintenanceRequestId = mr.Id;
                    line.MaintenanceRequest = mr;
                    break;
                default:
                    throw ApiProblemException.Validation(nameof(request.Lines), $"Unknown action '{action.Action}'.");
            }

            line.Resolved = true;
            line.ResolutionAction = action.Action;
            line.ResolutionNote = note;
            line.ResolvedByUserId = userId;
            line.ResolvedByName = userName;
            line.ResolvedAt = now;
        }

        if (!string.IsNullOrWhiteSpace(request.ResolutionNote)) report.ResolutionNote = request.ResolutionNote.Trim();
        if (report.Lines.Where(l => l.IsDiscrepancy).All(l => l.Resolved))
        {
            report.Resolved = true;
            report.ResolvedByUserId = userId;
            report.ResolvedByName = userName;
            report.ResolvedAt = now;
        }

        await MaintenanceEndpoints.SaveWithNumberAsync(db, raised, now, ct);
        return Results.Ok(await DetailAsync(id, db, storage, ct));
        }, ct);
    }

    /// <summary>
    /// "Confirmed": the bed takes the state the clerk observed. A worker found in the bed is checked into it and a
    /// worker registered in a bed found empty is checked out of it through the movement service, so the Movements
    /// page, the audit and the access-control queue see what the count proved (dry-run defect D-025). Occupied needs
    /// a registered worker who has no other bed; Under maintenance / Out of service keep the registered worker on
    /// record and only change the bed's state.
    /// </summary>
    private static async Task ApplyObservedStateAsync(InventoryReportLine line, Bed bed, InventoryReport report, string? note,
        AppDbContext db, MovementService movements, DateTimeOffset now, CancellationToken ct)
    {
        var reason = $"Inventory count of {report.CountedAt:yyyy-MM-dd} ({report.Building.Code} / {bed.Room.Number} / {bed.Code}): {line.Discrepancy}"
                     + (note is null ? "" : $" – {note}");
        switch (line.ObservedStatus)
        {
            case BedStatus.Occupied:
                var number = line.ObservedWorkerEmployeeNumber?.Trim();
                if (string.IsNullOrEmpty(number))
                {
                    if (bed.WorkerId is null)
                        throw ApiProblemException.Conflict("No worker to confirm",
                            $"Bed {bed.Room.Number}/{bed.Code}: the count did not record who occupies it. Register the worker and assign the bed from the Workers page, or dismiss the line.");
                    break;   // occupied by the registered worker, as the system says
                }
                var worker = await db.Workers.FirstOrDefaultAsync(w => w.EmployeeNumber == number && w.IsActive, ct)
                             ?? throw ApiProblemException.Conflict("Unknown worker",
                                 $"Employee number {number} is not a registered worker. Register the worker first, or dismiss the line.");
                if (worker.Id == bed.WorkerId) break;   // the registered worker, as the system says
                var elsewhere = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).FirstOrDefaultAsync(b => b.WorkerId == worker.Id, ct);
                if (elsewhere is not null)
                    throw ApiProblemException.Conflict("Worker has another bed",
                        $"{worker.FullName} ({number}) is registered in {elsewhere.Room.Building.Code} room {elsewhere.Room.Number} bed {elsewhere.Code}. Move the worker from the Workers page, or dismiss the line.");
                if (bed.WorkerId is { } registered)
                {
                    // A different worker than the registered one: the registered worker leaves the bed first.
                    await movements.RecordFromInventoryAsync(MovementType.CheckOut, registered, null, reason, now, ct);
                    await db.SaveChangesAsync(ct);
                }
                await movements.RecordFromInventoryAsync(MovementType.CheckIn, worker.Id, bed.Id, reason, now, ct);
                break;
            case BedStatus.Available:
            case BedStatus.Reserved:
                if (bed.WorkerId is { } occupant)
                {
                    await movements.RecordFromInventoryAsync(MovementType.CheckOut, occupant, null, reason, now, ct);
                    await db.SaveChangesAsync(ct);
                }
                bed.WorkerId = null;
                bed.Status = line.ObservedStatus;
                bed.StatusChangedAt = now;
                break;
            default:
                bed.Status = line.ObservedStatus;
                bed.StatusChangedAt = now;
                break;
        }
    }

    private static async Task<InventoryReportDetailDto> DetailAsync(Guid id, AppDbContext db, AttachmentStorage storage, CancellationToken ct)
    {
        var r = await db.InventoryReports.AsNoTracking().Include(x => x.Building).Include(x => x.Room)
            .Include(x => x.Lines).ThenInclude(l => l.MaintenanceRequest)
            .FirstAsync(x => x.Id == id, ct);
        var bedIds = r.Lines.Select(l => l.BedId).ToList();
        var beds = await db.Beds.AsNoTracking().Include(b => b.Room).Where(b => bedIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var lineIds = r.Lines.Select(l => l.Id).ToList();
        var photos = await db.Attachments.AsNoTracking()
            .Where(a => (a.EntityType == AttachmentEntity && a.EntityId == id)
                        || (a.EntityType == InventoryReportLine.AttachmentEntity && a.EntityId != null && lineIds.Contains(a.EntityId.Value)))
            .OrderBy(a => a.UploadedAt).ToListAsync(ct);
        return r.ToDetailDto(beds, photos, storage);
    }

    private static async Task<IResult> RoomByQrAsync(string token, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var room = await db.Rooms.AsNoTracking().Include(r => r.Building).Include(r => r.Floor)
            .FirstOrDefaultAsync(r => r.QrToken == token, ct);
        if (room is null) return Results.Problem(title: "Unknown room code", statusCode: 404);
        if (!scope.Allows(room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        return Results.Ok(new RoomQrResolutionDto(room.Id, room.Number, room.BuildingId, room.Building.Code, Names.Of(room.Building.Name, room.Building.NameAr), room.Floor.Number));
    }

    private static async Task<IResult> WorkersAsync(string? search, string? buildingCode, bool? identityExpiring, int? skip, int? take,
        HttpContext http, AppDbContext db, BuildingScope scope, ContractService contracts, TimeProvider clock, CancellationToken ct)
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
        {
            // Name, employee number, national ID / Iqama (exact or trailing digits, so a masked value still finds the worker) or bed code / "B1 / 105 / A".
            var s = search.Trim();
            q = q.Where(x => x.w.FullName.Contains(s) || (x.w.FullNameAr != null && x.w.FullNameAr.Contains(s)) || x.w.EmployeeNumber.Contains(s) || x.w.NationalId == s || (s.Length >= 4 && x.w.NationalId.EndsWith(s))
                             || (x.b != null && (x.b.Code == s || (x.b.Room.Building.Code + " / " + x.b.Room.Number + " / " + x.b.Code).Contains(s) || (x.b.Room.Building.Code + "/" + x.b.Room.Number + "/" + x.b.Code).Contains(s))));
        }
        if (identityExpiring == true)
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var limit = today.AddDays((await contracts.SettingsAsync(ct)).NationalIdExpiryWarningDays);
            q = q.Where(x => x.w.NationalIdExpiry != null && x.w.NationalIdExpiry <= limit);
        }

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
