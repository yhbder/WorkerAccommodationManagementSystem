using System.Security.Cryptography;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Estate setup: the Site → Building → Floor → Room → Bed hierarchy managed from the office, bulk bed creation and
/// bed recommendations. Inventory.Edit / Inventory.Delete; sites and buildings need access to every building,
/// everything below a building is checked against the caller's building scope. Deleting anything that carries
/// occupancy, a reservation or history is refused (409) or, for a building, turned into a deactivation.
/// </summary>
public static class EstateEndpoints
{
    private const string View = "Inventory.View";
    private const string Edit = "Inventory.Edit";
    private const string Delete = "Inventory.Delete";

    public static IEndpointRouteBuilder MapEstate(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/estate").WithTags("Estate");
        g.MapGet("sites", SitesAsync).RequireAuthorization(View);
        g.MapPost("sites", CreateSiteAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("sites/{id:guid}", UpdateSiteAsync).RequireAuthorization(Edit);
        g.MapDelete("sites/{id:guid}", DeleteSiteAsync).RequireAuthorization(Delete);

        g.MapGet("buildings", BuildingsAsync).RequireAuthorization(View).WithSummary("Every building in scope, inactive ones included; optional siteId.");
        g.MapPost("buildings", CreateBuildingAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("buildings/{id:guid}", UpdateBuildingAsync).RequireAuthorization(Edit);
        g.MapDelete("buildings/{id:guid}", DeleteBuildingAsync).RequireAuthorization(Delete)
            .WithSummary("Deletes an empty building; a building with rooms is deactivated instead (kept for history).");

        g.MapPost("buildings/{id:guid}/floors", CreateFloorAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("floors/{id:guid}", UpdateFloorAsync).RequireAuthorization(Edit);
        g.MapDelete("floors/{id:guid}", DeleteFloorAsync).RequireAuthorization(Delete);

        g.MapPost("buildings/{id:guid}/rooms", CreateRoomAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("rooms/{id:guid}", UpdateRoomAsync).RequireAuthorization(Edit);
        g.MapDelete("rooms/{id:guid}", DeleteRoomAsync).RequireAuthorization(Delete);

        g.MapPost("rooms/{id:guid}/beds", CreateBedAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("beds/{id:guid}", UpdateBedAsync).RequireAuthorization(Edit);
        g.MapDelete("beds/{id:guid}", DeleteBedAsync).RequireAuthorization(Delete);
        g.MapPost("buildings/{id:guid}/beds/bulk", BulkBedsAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Adds beds to a room, a floor or the whole building, continuing each room's code pattern up to its capacity.");

        app.MapGet("api/beds/recommend", RecommendAsync).WithTags("Estate").RequireAuthorization(View)
            .WithSummary("Free beds ranked for a worker: same employer first, then same category and shift, then rooms already partly filled.");
        return app;
    }

    // ---- Sites -------------------------------------------------------------------------------------

    private static async Task<IResult> SitesAsync(AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = db.Sites.AsNoTracking();
        if (!scope.All) q = q.Where(s => s.Buildings.Any(b => scope.Codes.Contains(b.Code)));
        return Results.Ok(await q.OrderBy(s => s.Code)
            .Select(s => new SiteDetailDto(s.Id, s.Code, s.Name, s.City, s.Buildings.Count, s.Buildings.SelectMany(b => b.Rooms).SelectMany(r => r.Beds).Count(), s.NameAr))
            .ToListAsync(ct));
    }

    private static async Task<IResult> CreateSiteAsync(SaveSiteRequest r, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        RequireAll(scope);
        var (code, name, city) = ValidateSite(r);
        if (await db.Sites.AnyAsync(s => s.Code == code, ct)) throw ApiProblemException.Conflict("Site code already in use");
        var site = new Site { Id = Guid.NewGuid(), Code = code, Name = name, NameAr = Names.Clean(r.NameAr, nameof(r.NameAr)), City = city };
        db.Sites.Add(site);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/estate/sites/{site.Id}", new SiteDetailDto(site.Id, site.Code, site.Name, site.City, 0, 0, site.NameAr));
    }

    private static async Task<IResult> UpdateSiteAsync(Guid id, SaveSiteRequest r, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        RequireAll(scope);
        var site = await db.Sites.Include(s => s.Buildings).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw ApiProblemException.NotFound("Site not found");
        var (code, name, city) = ValidateSite(r);
        if (await db.Sites.AnyAsync(s => s.Code == code && s.Id != id, ct)) throw ApiProblemException.Conflict("Site code already in use");
        site.Code = code; site.Name = name; site.NameAr = Names.Clean(r.NameAr, nameof(r.NameAr)); site.City = city;
        await db.SaveChangesAsync(ct);
        var beds = await db.Beds.CountAsync(b => b.Room.Building.SiteId == id, ct);
        return Results.Ok(new SiteDetailDto(site.Id, site.Code, site.Name, site.City, site.Buildings.Count, beds, site.NameAr));
    }

    private static async Task<IResult> DeleteSiteAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        RequireAll(scope);
        var site = await db.Sites.Include(s => s.Buildings).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw ApiProblemException.NotFound("Site not found");
        if (site.Buildings.Count > 0) throw ApiProblemException.Conflict("Site has buildings", "Move or delete its buildings first.");
        db.Sites.Remove(site);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static (string Code, string Name, string? City) ValidateSite(SaveSiteRequest r)
    {
        var code = r.Code?.Trim().ToUpperInvariant() ?? "";
        var name = r.Name?.Trim() ?? "";
        if (code.Length is 0 or > 20) throw ApiProblemException.Validation(nameof(r.Code), "Code is required (at most 20 characters).");
        if (name.Length is 0 or > 200) throw ApiProblemException.Validation(nameof(r.Name), "Name is required (at most 200 characters).");
        if (r.City is { Length: > 100 }) throw ApiProblemException.Validation(nameof(r.City), "City must be at most 100 characters.");
        return (code, name, string.IsNullOrWhiteSpace(r.City) ? null : r.City.Trim());
    }

    // ---- Buildings ---------------------------------------------------------------------------------

    private static async Task<IResult> BuildingsAsync(Guid? siteId, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = scope.Apply(db.Buildings.AsNoTracking());
        if (siteId is { } s) q = q.Where(b => b.SiteId == s);
        var items = await q.OrderBy(b => b.Code).ToBuildingDtos().ToListAsync(ct);
        var inactive = await q.Where(b => !b.IsActive).Select(b => b.Id).ToListAsync(ct);
        return Results.Ok(items.Select(b => new EstateBuildingDto(b, !inactive.Contains(b.Id))).ToList());
    }

    private static async Task<IResult> CreateBuildingAsync(SaveBuildingRequest r, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        RequireAll(scope);
        var (code, name) = ValidateBuilding(r);
        var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == r.SiteId, ct) ?? throw ApiProblemException.Validation(nameof(r.SiteId), "Site not found.");
        if (await db.Buildings.AnyAsync(b => b.Code == code, ct)) throw ApiProblemException.Conflict("Building code already in use");
        var building = new Building { Id = Guid.NewGuid(), SiteId = site.Id, Code = code, Name = name, NameAr = Names.Clean(r.NameAr, nameof(r.NameAr)), IsActive = r.IsActive };
        AddressValidation.Apply(building.Address, r.Address);
        db.Buildings.Add(building);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/buildings/{building.Id}", await EstateBuildingAsync(building.Id, db, ct));
    }

    private static async Task<IResult> UpdateBuildingAsync(Guid id, SaveBuildingRequest r, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var building = await ScopedBuildingAsync(id, db, scope, ct);
        var (code, name) = ValidateBuilding(r);
        if (code != building.Code && !scope.All) throw ApiProblemException.Forbidden("Only a user with access to every building can change a building code.");
        if (!await db.Sites.AnyAsync(s => s.Id == r.SiteId, ct)) throw ApiProblemException.Validation(nameof(r.SiteId), "Site not found.");
        if (await db.Buildings.AnyAsync(b => b.Code == code && b.Id != id, ct)) throw ApiProblemException.Conflict("Building code already in use");
        building.SiteId = r.SiteId; building.Code = code; building.Name = name; building.NameAr = Names.Clean(r.NameAr, nameof(r.NameAr)); building.IsActive = r.IsActive;
        AddressValidation.Apply(building.Address, r.Address);
        await db.SaveChangesAsync(ct);
        return Results.Ok(await EstateBuildingAsync(id, db, ct));
    }

    private static async Task<IResult> DeleteBuildingAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        RequireAll(scope);
        var building = await db.Buildings.Include(b => b.Rooms).FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw ApiProblemException.NotFound("Building not found");
        if (building.Rooms.Count > 0 || await db.MaintenanceRequests.AnyAsync(m => m.BuildingId == id, ct) || await db.Assets.AnyAsync(a => a.BuildingId == id, ct))
        {
            building.IsActive = false;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }
        db.Buildings.Remove(building);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static (string Code, string Name) ValidateBuilding(SaveBuildingRequest r)
    {
        var code = r.Code?.Trim().ToUpperInvariant() ?? "";
        var name = r.Name?.Trim() ?? "";
        if (code.Length is 0 or > 20) throw ApiProblemException.Validation(nameof(r.Code), "Code is required (at most 20 characters).");
        if (name.Length is 0 or > 200) throw ApiProblemException.Validation(nameof(r.Name), "Name is required (at most 200 characters).");
        return (code, name);
    }

    private static async Task<EstateBuildingDto> EstateBuildingAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        var dto = await db.Buildings.AsNoTracking().Where(b => b.Id == id).ToBuildingDtos().FirstAsync(ct);
        var active = await db.Buildings.AsNoTracking().Where(b => b.Id == id).Select(b => b.IsActive).FirstAsync(ct);
        return new EstateBuildingDto(dto, active);
    }

    // ---- Floors ------------------------------------------------------------------------------------

    private static async Task<IResult> CreateFloorAsync(Guid id, SaveFloorRequest r, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var building = await ScopedBuildingAsync(id, db, scope, ct);
        var name = ValidateFloor(r);
        if (await db.Floors.AnyAsync(f => f.BuildingId == id && f.Number == r.Number, ct)) throw ApiProblemException.Conflict("Floor already exists", $"Building {building.Code} already has floor {r.Number}.");
        var floor = new Floor { Id = Guid.NewGuid(), BuildingId = id, Number = r.Number, Name = name, NameAr = Names.Clean(r.NameAr, nameof(r.NameAr), 100) };
        db.Floors.Add(floor);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/estate/floors/{floor.Id}", new FloorDto(floor.Id, id, floor.Number, floor.Name, 0, 0, 0, floor.NameAr));
    }

    private static async Task<IResult> UpdateFloorAsync(Guid id, SaveFloorRequest r, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var floor = await db.Floors.Include(f => f.Building).FirstOrDefaultAsync(f => f.Id == id, ct) ?? throw ApiProblemException.NotFound("Floor not found");
        EnsureScope(scope, floor.Building);
        var name = ValidateFloor(r);
        if (await db.Floors.AnyAsync(f => f.BuildingId == floor.BuildingId && f.Number == r.Number && f.Id != id, ct)) throw ApiProblemException.Conflict("Floor already exists");
        floor.Number = r.Number; floor.Name = name; floor.NameAr = Names.Clean(r.NameAr, nameof(r.NameAr), 100);
        await db.SaveChangesAsync(ct);
        var stats = await db.Floors.AsNoTracking().Where(f => f.Id == id)
            .Select(f => new { Rooms = f.Rooms.Count, Beds = f.Rooms.SelectMany(x => x.Beds).Count(), Occupied = f.Rooms.SelectMany(x => x.Beds).Count(b => b.Status == BedStatus.Occupied) }).FirstAsync(ct);
        return Results.Ok(new FloorDto(floor.Id, floor.BuildingId, floor.Number, floor.Name, stats.Rooms, stats.Beds, stats.Occupied, floor.NameAr));
    }

    private static async Task<IResult> DeleteFloorAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var floor = await db.Floors.Include(f => f.Building).Include(f => f.Rooms).FirstOrDefaultAsync(f => f.Id == id, ct) ?? throw ApiProblemException.NotFound("Floor not found");
        EnsureScope(scope, floor.Building);
        if (floor.Rooms.Count > 0) throw ApiProblemException.Conflict("Floor has rooms", "Delete or move its rooms first.");
        db.Floors.Remove(floor);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static string ValidateFloor(SaveFloorRequest r)
    {
        if (r.Number is < -5 or > 200) throw ApiProblemException.Validation(nameof(r.Number), "Floor number must be between -5 and 200.");
        var name = string.IsNullOrWhiteSpace(r.Name) ? (r.Number == 0 ? "Ground floor" : $"Floor {r.Number}") : r.Name.Trim();
        if (name.Length > 100) throw ApiProblemException.Validation(nameof(r.Name), "Name must be at most 100 characters.");
        return name;
    }

    // ---- Rooms -------------------------------------------------------------------------------------

    private static async Task<IResult> CreateRoomAsync(Guid id, SaveRoomRequest r, AppDbContext db, BuildingScope scope, LookupService lookups, CancellationToken ct)
    {
        var building = await ScopedBuildingAsync(id, db, scope, ct);
        var number = ValidateRoom(r);
        var floor = await db.Floors.FirstOrDefaultAsync(f => f.Id == r.FloorId && f.BuildingId == id, ct) ?? throw ApiProblemException.Validation(nameof(r.FloorId), "Floor does not belong to the building.");
        if (await db.Rooms.AnyAsync(x => x.BuildingId == id && x.Number == number, ct)) throw ApiProblemException.Conflict("Room already exists", $"Building {building.Code} already has room {number}.");
        var type = await lookups.ResolveAsync(LookupKind.RoomType, r.Type, nameof(r.Type), required: true, ct);
        var room = new Room { Id = Guid.NewGuid(), BuildingId = id, FloorId = floor.Id, Number = number, Type = type!, Capacity = r.Capacity, QrToken = NewQrToken(building.Code, number) };
        db.Rooms.Add(room);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/estate/rooms/{room.Id}", new RoomDto(room.Id, room.FloorId, room.BuildingId, room.Number, room.Type, room.Capacity, 0, BedStatus.OutOfService, room.QrToken));
    }

    private static async Task<IResult> UpdateRoomAsync(Guid id, SaveRoomRequest r, AppDbContext db, BuildingScope scope, LookupService lookups, CancellationToken ct)
    {
        var room = await db.Rooms.Include(x => x.Building).Include(x => x.Beds).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiProblemException.NotFound("Room not found");
        EnsureScope(scope, room.Building);
        var number = ValidateRoom(r);
        if (!await db.Floors.AnyAsync(f => f.Id == r.FloorId && f.BuildingId == room.BuildingId, ct)) throw ApiProblemException.Validation(nameof(r.FloorId), "Floor does not belong to the building.");
        if (await db.Rooms.AnyAsync(x => x.BuildingId == room.BuildingId && x.Number == number && x.Id != id, ct)) throw ApiProblemException.Conflict("Room already exists");
        if (r.Capacity < room.Beds.Count) throw ApiProblemException.Validation(nameof(r.Capacity), $"The room has {room.Beds.Count} bed(s); remove beds before lowering the capacity.");
        room.FloorId = r.FloorId; room.Number = number; room.Type = (await lookups.ResolveAsync(LookupKind.RoomType, r.Type, nameof(r.Type), required: true, ct))!; room.Capacity = r.Capacity;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new RoomDto(room.Id, room.FloorId, room.BuildingId, room.Number, room.Type, room.Capacity, room.Beds.Count(b => b.Status == BedStatus.Occupied), Mapping.RoomStatus(room.Beds), room.QrToken));
    }

    private static Task<IResult> DeleteRoomAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct) =>
        db.WithLockedBedsAsync(async c => (IEnumerable<Guid>?)await db.Beds.AsNoTracking().Where(b => b.RoomId == id).Select(b => b.Id).ToListAsync(c), async _ =>
    {
        var room = await db.Rooms.Include(x => x.Building).Include(x => x.Beds).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiProblemException.NotFound("Room not found");
        EnsureScope(scope, room.Building);
        foreach (var bed in room.Beds) await EnsureBedRemovableAsync(bed, db, ct);
        if (await db.MaintenanceRequests.AnyAsync(m => m.RoomId == id, ct) || await db.Assets.AnyAsync(a => a.RoomId == id, ct) || await db.InventoryReports.AnyAsync(i => i.RoomId == id, ct))
            throw ApiProblemException.Conflict("Room has history", $"Room {room.Number} carries maintenance, asset or inventory records and cannot be deleted; set its beds out of service instead.");
        db.Beds.RemoveRange(room.Beds);
        db.Rooms.Remove(room);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }, ct);

    private static string ValidateRoom(SaveRoomRequest r)
    {
        var number = r.Number?.Trim() ?? "";
        if (number.Length is 0 or > 20) throw ApiProblemException.Validation(nameof(r.Number), "Room number is required (at most 20 characters).");
        if (r.Capacity is < 1 or > 50) throw ApiProblemException.Validation(nameof(r.Capacity), "Capacity must be between 1 and 50.");
        return number;
    }

    private static string NewQrToken(string buildingCode, string roomNumber) => $"{buildingCode}-{roomNumber}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4))}";

    // ---- Beds --------------------------------------------------------------------------------------

    private static async Task<IResult> CreateBedAsync(Guid id, SaveBedRequest r, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var room = await db.Rooms.Include(x => x.Building).Include(x => x.Beds).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw ApiProblemException.NotFound("Room not found");
        EnsureScope(scope, room.Building);
        var code = ValidateBed(r);
        if (room.Beds.Count >= room.Capacity) throw ApiProblemException.Conflict("Room is at capacity", $"Room {room.Number} is built for {room.Capacity} bed(s); raise the capacity first.");
        if (room.Beds.Any(b => b.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) throw ApiProblemException.Conflict("Bed code already exists in this room");
        var bed = new Bed { Id = Guid.NewGuid(), RoomId = id, Code = code, Status = r.Status, StatusChangedAt = clock.GetUtcNow() };
        db.Beds.Add(bed);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/estate/beds/{bed.Id}", new BedDto(bed.Id, id, bed.Code, bed.Status, null, null, null, null));
    }

    private static Task<IResult> UpdateBedAsync(Guid id, SaveBedRequest r, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct) =>
        // The bed row is locked first: "in use" is judged on the committed state, not on a copy a check-in may have overtaken.
        db.WithLockedBedsAsync(_ => Task.FromResult<IEnumerable<Guid>?>([id]), async _ =>
    {
        var bed = await db.Beds.Include(b => b.Room).ThenInclude(x => x.Building).Include(b => b.Worker).ThenInclude(w => w!.Employer)
            .FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw ApiProblemException.NotFound("Bed not found");
        EnsureScope(scope, bed.Room.Building);
        var code = ValidateBed(r);
        if (await db.Beds.AnyAsync(b => b.RoomId == bed.RoomId && b.Code == code && b.Id != id, ct)) throw ApiProblemException.Conflict("Bed code already exists in this room");
        bed.Code = code;
        if (bed.Status is BedStatus.Occupied or BedStatus.Reserved)
        {
            if (r.Status != bed.Status) throw ApiProblemException.Conflict("Bed is in use", $"Bed {bed.Code} is {bed.Status}; move the worker or cancel the reservation before changing its state.");
        }
        else if (bed.Status != r.Status) { bed.Status = r.Status; bed.StatusChangedAt = clock.GetUtcNow(); }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new BedDto(bed.Id, bed.RoomId, bed.Code, bed.Status, bed.WorkerId, Names.OrNull(bed.Worker?.FullName, bed.Worker?.FullNameAr), bed.Worker?.EmployeeNumber, Names.OrNull(bed.Worker?.Employer.Name, bed.Worker?.Employer.NameAr)));
    }, ct);

    private static Task<IResult> DeleteBedAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct) =>
        db.WithLockedBedsAsync(_ => Task.FromResult<IEnumerable<Guid>?>([id]), async _ =>
    {
        var bed = await db.Beds.Include(b => b.Room).ThenInclude(x => x.Building).FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw ApiProblemException.NotFound("Bed not found");
        EnsureScope(scope, bed.Room.Building);
        await EnsureBedRemovableAsync(bed, db, ct);
        db.Beds.Remove(bed);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }, ct);

    private static string ValidateBed(SaveBedRequest r)
    {
        var code = r.Code?.Trim().ToUpperInvariant() ?? "";
        if (code.Length is 0 or > 10) throw ApiProblemException.Validation(nameof(r.Code), "Bed code is required (at most 10 characters).");
        if (r.Status is not (BedStatus.Available or BedStatus.UnderMaintenance or BedStatus.OutOfService))
            throw ApiProblemException.Validation(nameof(r.Status), "A bed can be set to Available, UnderMaintenance or OutOfService; occupancy comes from movements.");
        return code;
    }

    /// <summary>A bed with an occupant, a reservation or any history stays; set it out of service instead.</summary>
    private static async Task EnsureBedRemovableAsync(Bed bed, AppDbContext db, CancellationToken ct)
    {
        if (bed.WorkerId is not null || bed.Status is BedStatus.Occupied or BedStatus.Reserved || bed.ReservedForWorkerId is not null)
            throw ApiProblemException.Conflict("Bed is in use", $"Bed {bed.Code} is {bed.Status}; move the worker or cancel the reservation first.");
        if (await db.Movements.AnyAsync(m => m.FromBedId == bed.Id || m.ToBedId == bed.Id, ct)
            || await db.MaintenanceRequests.AnyAsync(m => m.BedId == bed.Id, ct)
            || await db.Assets.AnyAsync(a => a.BedId == bed.Id, ct)
            || await db.InventoryReportLines.AnyAsync(l => l.BedId == bed.Id, ct))
            throw ApiProblemException.Conflict("Bed has history", $"Bed {bed.Code} appears in movements, maintenance, assets or inventory counts and cannot be deleted; set it out of service instead.");
    }

    // ---- Bulk beds ---------------------------------------------------------------------------------

    private static async Task<IResult> BulkBedsAsync(Guid id, BulkBedsRequest r, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var building = await ScopedBuildingAsync(id, db, scope, ct);
        if (r.Count is < 1 or > 50) throw ApiProblemException.Validation(nameof(r.Count), "Count must be between 1 and 50, or empty to fill each room to its capacity.");
        var rooms = db.Rooms.Include(x => x.Beds).Where(x => x.BuildingId == id);
        if (r.RoomId is { } roomId) rooms = rooms.Where(x => x.Id == roomId);
        else if (r.FloorId is { } floorId) rooms = rooms.Where(x => x.FloorId == floorId);
        var list = await rooms.OrderBy(x => x.Floor.Number).ThenBy(x => x.Number).ToListAsync(ct);
        if (list.Count == 0) throw ApiProblemException.Validation(nameof(r.RoomId), r.RoomId is not null ? "Room not found in the building." : r.FloorId is not null ? "The floor has no rooms." : "The building has no rooms.");

        var now = clock.GetUtcNow();
        var created = 0; var touched = 0; var skipped = new List<string>();
        foreach (var room in list)
        {
            var free = room.Capacity - room.Beds.Count;
            var wanted = Math.Min(free, r.Count ?? free);
            if (wanted <= 0) { skipped.Add($"{room.Number}: at capacity ({room.Capacity})"); continue; }
            var numeric = room.Beds.Count > 0 ? room.Beds.All(b => int.TryParse(b.Code, out _)) : r.NumericCodes;
            var existing = room.Beds.Select(b => b.Code.ToUpperInvariant()).ToHashSet();
            for (var i = 0; i < wanted; i++)
            {
                var code = NextCode(existing, numeric);
                existing.Add(code);
                db.Beds.Add(new Bed { Id = Guid.NewGuid(), RoomId = room.Id, Code = code, Status = BedStatus.Available, StatusChangedAt = now });
                created++;
            }
            touched++;
            if (wanted < (r.Count ?? wanted)) skipped.Add($"{room.Number}: only {wanted} added, capacity {room.Capacity}");
        }
        _ = building;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new BulkBedsResult(touched, created, skipped));
    }

    /// <summary>A, B, C… (then AA, AB…) or 1, 2, 3…, skipping codes the room already has.</summary>
    internal static string NextCode(HashSet<string> existing, bool numeric)
    {
        if (numeric)
        {
            var n = existing.Select(c => int.TryParse(c, out var v) ? v : 0).DefaultIfEmpty(0).Max() + 1;
            while (existing.Contains(n.ToString())) n++;
            return n.ToString();
        }
        for (var i = 0; i < 26 * 27; i++)
        {
            var code = i < 26 ? ((char)('A' + i)).ToString() : $"{(char)('A' + i / 26 - 1)}{(char)('A' + i % 26)}";
            if (!existing.Contains(code)) return code;
        }
        throw ApiProblemException.Conflict("No bed code left");
    }

    // ---- Recommendations ---------------------------------------------------------------------------

    private static async Task<IResult> RecommendAsync(Guid workerId, Guid? buildingId, int? take, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var worker = await db.Workers.AsNoTracking().Include(w => w.Employer).FirstOrDefaultAsync(w => w.Id == workerId, ct) ?? throw ApiProblemException.NotFound("Worker not found");
        // Rooms kept for one employer by a contract in force: another employer's worker is never sent there, and the
        // employer's own worker is sent there first.
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var contracted = (await db.ContractRooms.AsNoTracking()
                .Where(r => r.Contract.Unit == Accommodation.Contracts.Employers.ContractUnit.SpecificRooms && r.Contract.IsActive && r.Contract.StartDate <= today && r.Contract.EndDate >= today)
                .Select(r => new { r.RoomId, r.Contract.EmployerId }).ToListAsync(ct))
            .GroupBy(r => r.RoomId).ToDictionary(g => g.Key, g => g.Select(x => x.EmployerId).ToList());
        var roomsQuery = db.Rooms.AsNoTracking().Include(r => r.Building).Include(r => r.Beds).ThenInclude(b => b.Worker)
            .Where(r => r.Building.IsActive && r.Beds.Any(b => b.Status == BedStatus.Available || (b.Status == BedStatus.Reserved && b.ReservedForWorkerId == workerId)));
        if (!scope.All) roomsQuery = roomsQuery.Where(r => scope.Codes.Contains(r.Building.Code));
        if (buildingId is { } bid) roomsQuery = roomsQuery.Where(r => r.BuildingId == bid);
        var rooms = await roomsQuery.ToListAsync(ct);

        var result = new List<BedRecommendationDto>();
        foreach (var room in rooms)
        {
            var holders = contracted.GetValueOrDefault(room.Id);
            if (holders is not null && !holders.Contains(worker.EmployerId)) continue;
            var occupants = room.Beds.Where(b => b.Worker is not null).Select(b => b.Worker!).ToList();
            var sameEmployer = occupants.Count(o => o.EmployerId == worker.EmployerId);
            var otherEmployer = occupants.Count - sameEmployer;
            var sameCategory = worker.Category is null ? 0 : occupants.Count(o => o.Category == worker.Category);
            var sameShift = worker.Shift is null ? 0 : occupants.Count(o => o.Shift == worker.Shift);
            var otherShift = worker.Shift is null ? 0 : occupants.Count(o => o.Shift is not null && o.Shift != worker.Shift);
            var usable = room.Beds.Count(b => b.Status != BedStatus.OutOfService);
            var occupied = room.Beds.Count(b => b.Status == BedStatus.Occupied);
            var free = room.Beds.Count(b => b.Status == BedStatus.Available || (b.Status == BedStatus.Reserved && b.ReservedForWorkerId == workerId));

            foreach (var bed in room.Beds.Where(b => b.Status == BedStatus.Available || (b.Status == BedStatus.Reserved && b.ReservedForWorkerId == workerId)).OrderBy(b => b.Code))
            {
                var score = 0; var reasons = new List<BedReasonDto>();
                if (bed.Status == BedStatus.Reserved) { score += 100; reasons.Add(new("ReservedForWorker")); }
                if (holders is not null) { score += 80; reasons.Add(new("ContractedRoom", 0, Names.Of(worker.Employer.Name, worker.Employer.NameAr))); }
                if (sameEmployer > 0) { score += 50 + Math.Min(30, (sameEmployer - 1) * 10); reasons.Add(new("SameEmployer", sameEmployer, Names.Of(worker.Employer.Name, worker.Employer.NameAr))); }
                if (otherEmployer > 0) { score -= 30; reasons.Add(new("OtherEmployer", otherEmployer)); }
                if (sameCategory > 0) { score += 20; reasons.Add(new("SameCategory", sameCategory, worker.Category.ToString())); }
                if (sameShift > 0) { score += 15; reasons.Add(new("SameShift", sameShift, worker.Shift.ToString())); }
                if (otherShift > 0) { score -= 15; reasons.Add(new("OtherShift", otherShift)); }
                if (occupied > 0 && free > 0) { score += 25; reasons.Add(new("PartlyFilled", occupied, usable.ToString())); }
                else if (occupied == 0) reasons.Add(new("EmptyRoom"));
                if (room.Type == RoomType.Supervisor && worker.Category != WorkerCategory.Supervisor) { score -= 40; reasons.Add(new("SupervisorRoom")); }
                if (room.Type == RoomType.Isolation) { score -= 60; reasons.Add(new("IsolationRoom")); }
                result.Add(new BedRecommendationDto(bed.Id, room.Id, room.BuildingId, room.Building.Code, room.Number, bed.Code, room.Type, score, reasons,
                    occupied, room.Capacity, sameEmployer, sameCategory, sameShift));
            }
        }
        var top = result.OrderByDescending(r => r.Score).ThenBy(r => r.BuildingCode).ThenBy(r => r.RoomNumber).ThenBy(r => r.BedCode)
            .Take(Math.Clamp(take ?? 10, 1, 50)).ToList();
        return Results.Ok(top);
    }

    // ---- helpers -----------------------------------------------------------------------------------

    private static void RequireAll(BuildingScope scope)
    {
        if (!scope.All) throw ApiProblemException.Forbidden("Estate-wide access required", "Only a user with access to every building can change sites and buildings.");
    }

    private static async Task<Building> ScopedBuildingAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var building = await db.Buildings.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw ApiProblemException.NotFound("Building not found");
        EnsureScope(scope, building);
        return building;
    }

    private static void EnsureScope(BuildingScope scope, Building building)
    {
        if (!scope.Allows(building.Code)) throw ApiProblemException.Forbidden("Building outside your scope", $"Building {building.Code} is not assigned to you.");
    }
}
