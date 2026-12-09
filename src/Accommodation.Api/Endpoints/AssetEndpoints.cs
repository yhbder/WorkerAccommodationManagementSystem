using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// The asset register: equipment per building / room / bed with its repair history. Assets live in a building,
/// so the caller's building scope applies like it does for maintenance. Assets.View / Edit / Delete decide access.
/// </summary>
public static class AssetEndpoints
{
    private const string View = "Assets.View";
    private const string Edit = "Assets.Edit";
    private const string Delete = "Assets.Delete";

    public static IEndpointRouteBuilder MapAssets(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/assets").WithTags("Assets");
        g.MapGet("", ListAsync).RequireAuthorization(View)
            .WithSummary("Paged assets; filters: buildingCode, roomId, category, status, includeDisposed, search, skip/take.");
        g.MapGet("{id:guid}", GetAsync).RequireAuthorization(View)
            .WithSummary("One asset with its corrective requests (newest first).");
        g.MapPost("", CreateAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("{id:guid}", UpdateAsync).RequireAuthorization(Edit);
        g.MapDelete("{id:guid}", DeleteAsync).RequireAuthorization(Delete)
            .WithSummary("Deletes an asset that has no maintenance history; otherwise 409 (set its status to Disposed instead).");
        return app;
    }

    private static IQueryable<Asset> Scoped(AppDbContext db, BuildingScope scope)
    {
        var q = db.Assets.AsNoTracking().Include(a => a.Building).Include(a => a.Room).Include(a => a.Bed);
        return scope.All ? q : q.Where(a => scope.Codes.Contains(a.Building.Code));
    }

    private static async Task<IResult> ListAsync(string? buildingCode, Guid? roomId, AssetCategory? category, AssetStatus? status, bool? includeDisposed,
        string? search, int? skip, int? take, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var q = Scoped(db, scope);
        if (!string.IsNullOrWhiteSpace(buildingCode))
        {
            if (!scope.Allows(buildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(a => a.Building.Code == buildingCode);
        }
        if (roomId is { } rid) q = q.Where(a => a.RoomId == rid);
        if (category is { } cat) q = q.Where(a => a.Category == cat);
        if (status is { } st) q = q.Where(a => a.Status == st);
        else if (includeDisposed != true) q = q.Where(a => a.Status != AssetStatus.Disposed);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(a => a.Tag.Contains(s) || a.Name.Contains(s) || (a.NameAr != null && a.NameAr.Contains(s)) || (a.SerialNumber != null && a.SerialNumber.Contains(s))
                             || (a.Manufacturer != null && a.Manufacturer.Contains(s)) || (a.Model != null && a.Model.Contains(s))
                             || (a.Room != null && a.Room.Number.Contains(s)));
        }

        var pageTake = Math.Clamp(take is null or <= 0 ? 25 : take.Value, 1, 500);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(a => a.Building.Code).ThenBy(a => a.Room == null ? "" : a.Room.Number).ThenBy(a => a.Tag)
            .Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        var dtos = await ToDtosAsync(items, db, clock, ct);
        return Results.Ok(new PagedResult<AssetDto>(dtos, total, pageSkip, pageTake));
    }

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var a = await Scoped(db, scope).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Results.Problem(title: "Asset not found", statusCode: 404);
        var now = clock.GetUtcNow();
        var requests = await db.MaintenanceRequests.AsNoTracking()
            .Include(r => r.Building).Include(r => r.Room).Include(r => r.Technician)
            .Where(r => r.AssetId == id).OrderByDescending(r => r.ReportedAt).ToListAsync(ct);
        var dto = (await ToDtosAsync([a], db, clock, ct))[0];
        return Results.Ok(new AssetDetailDto(dto, requests.Select(r => r.ToListItem(now)).ToList()));
    }

    private static async Task<IResult> CreateAsync(SaveAssetRequest request, AppDbContext db, BuildingScope scope, TimeProvider clock, LookupService lookups, CancellationToken ct)
    {
        var a = new Asset { Id = Guid.NewGuid() };
        await ApplyAsync(a, request, db, scope, lookups, ct);
        db.Assets.Add(a);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/assets/{a.Id}", await ReloadAsync(a.Id, db, scope, clock, ct));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveAssetRequest request, AppDbContext db, BuildingScope scope, TimeProvider clock, LookupService lookups, CancellationToken ct)
    {
        var a = await db.Assets.Include(x => x.Building).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Results.Problem(title: "Asset not found", statusCode: 404);
        if (!scope.Allows(a.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        var hadOpenRequests = await db.MaintenanceRequests.AnyAsync(r => r.AssetId == id && r.Status != MaintenanceStatus.Completed && r.Status != MaintenanceStatus.Cancelled, ct);
        await ApplyAsync(a, request, db, scope, lookups, ct);
        // An open corrective request keeps the asset under maintenance whatever the form says; "disposed" and
        // "out of service" are deliberate decisions and stick.
        if (hadOpenRequests && a.Status == AssetStatus.InService) a.Status = AssetStatus.UnderMaintenance;
        await db.SaveChangesAsync(ct);
        return Results.Ok(await ReloadAsync(a.Id, db, scope, clock, ct));
    }

    private static async Task<IResult> DeleteAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var a = await db.Assets.Include(x => x.Building).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Results.Problem(title: "Asset not found", statusCode: 404);
        if (!scope.Allows(a.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        if (await db.MaintenanceRequests.AnyAsync(r => r.AssetId == id, ct))
            throw ApiProblemException.Conflict("Asset has maintenance history", $"Asset {a.Tag} has maintenance requests; set its status to Disposed instead of deleting it.");
        db.Assets.Remove(a);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task ApplyAsync(Asset a, SaveAssetRequest r, AppDbContext db, BuildingScope scope, LookupService lookups, CancellationToken ct)
    {
        var tag = r.Tag?.Trim().ToUpperInvariant() ?? "";
        var name = r.Name?.Trim() ?? "";
        if (tag.Length is 0 or > 50) throw ApiProblemException.Validation(nameof(r.Tag), "Asset tag is required (at most 50 characters).");
        if (name.Length is 0 or > 200) throw ApiProblemException.Validation(nameof(r.Name), "Name is required (at most 200 characters).");
        if (r.SerialNumber is { Length: > 100 }) throw ApiProblemException.Validation(nameof(r.SerialNumber), "Serial number must be at most 100 characters.");
        // Make and model are codes from Setup › Asset manufacturers / Asset models; a model must belong to the make.
        var manufacturer = await lookups.ResolveAsync(LookupKind.AssetManufacturer, r.Manufacturer, nameof(r.Manufacturer), required: false, ct);
        if (manufacturer is null && !string.IsNullOrWhiteSpace(r.Model))
            throw ApiProblemException.Validation(nameof(r.Manufacturer), "Choose the manufacturer before the model.");
        var model = await lookups.ResolveAsync(LookupKind.AssetModel, r.Model, nameof(r.Model), required: false, ct, parentCode: manufacturer);
        if (r.Notes is { Length: > 2000 }) throw ApiProblemException.Validation(nameof(r.Notes), "Notes must be at most 2000 characters.");
        if (r.PurchaseCost is < 0) throw ApiProblemException.Validation(nameof(r.PurchaseCost), "Purchase cost cannot be negative.");
        if (r.PurchaseDate is { } bought && r.WarrantyEnd is { } warranty && warranty < bought)
            throw ApiProblemException.Validation(nameof(r.WarrantyEnd), "The warranty cannot end before the purchase date.");
        if (!Enum.IsDefined(r.Category)) throw ApiProblemException.Validation(nameof(r.Category), "Unknown category.");
        if (!Enum.IsDefined(r.Status)) throw ApiProblemException.Validation(nameof(r.Status), "Unknown status.");
        if (await db.Assets.AnyAsync(x => x.Tag == tag && x.Id != a.Id, ct)) throw ApiProblemException.Conflict("Asset tag already in use");

        var building = await scope.EnsureAsync(r.BuildingId, ct);
        Room? room = null;
        Bed? bed = null;
        if (r.RoomId is { } roomId)
            room = await db.Rooms.FirstOrDefaultAsync(x => x.Id == roomId && x.BuildingId == building.Id, ct)
                   ?? throw ApiProblemException.Validation(nameof(r.RoomId), "Room does not belong to the building.");
        if (r.BedId is { } bedId)
        {
            bed = await db.Beds.Include(b => b.Room).FirstOrDefaultAsync(b => b.Id == bedId && b.Room.BuildingId == building.Id, ct)
                  ?? throw ApiProblemException.Validation(nameof(r.BedId), "Bed does not belong to the building.");
            if (room is not null && bed.RoomId != room.Id) throw ApiProblemException.Validation(nameof(r.BedId), "Bed is not in the given room.");
            room ??= bed.Room;
        }

        a.Tag = tag;
        a.Name = name;
        a.NameAr = Names.Clean(r.NameAr, nameof(r.NameAr));
        a.Category = r.Category;
        a.SerialNumber = Clean(r.SerialNumber);
        a.Manufacturer = manufacturer;
        a.Model = model;
        a.PurchaseDate = r.PurchaseDate;
        a.PurchaseCost = r.PurchaseCost;
        a.WarrantyEnd = r.WarrantyEnd;
        a.Status = r.Status;
        a.BuildingId = building.Id;
        a.RoomId = room?.Id;
        a.BedId = bed?.Id;
        a.Notes = Clean(r.Notes);

        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static async Task<AssetDto> ReloadAsync(Guid id, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var a = await Scoped(db, scope).FirstAsync(x => x.Id == id, ct);
        return (await ToDtosAsync([a], db, clock, ct))[0];
    }

    /// <summary>Projects assets with their request counts and summed repair cost, fetched in one grouped query.</summary>
    internal static async Task<List<AssetDto>> ToDtosAsync(IReadOnlyList<Asset> items, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var ids = items.Select(a => a.Id).ToList();
        var stats = await db.MaintenanceRequests.AsNoTracking()
            .Where(r => r.AssetId != null && ids.Contains(r.AssetId.Value))
            .GroupBy(r => r.AssetId!.Value)
            .Select(g => new
            {
                AssetId = g.Key,
                Total = g.Count(),
                Open = g.Count(r => r.Status != MaintenanceStatus.Completed && r.Status != MaintenanceStatus.Cancelled),
                Cost = g.Sum(r => r.Cost ?? 0)
            })
            .ToDictionaryAsync(x => x.AssetId, ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        return items.Select(a =>
        {
            stats.TryGetValue(a.Id, out var s);
            return new AssetDto(a.Id, a.Tag, a.Name, a.Category, a.SerialNumber, a.Manufacturer, a.Model, a.PurchaseDate, a.PurchaseCost, a.WarrantyEnd,
                a.WarrantyEnd is { } w && w >= today, a.Status, a.BuildingId, a.Building.Code, Names.Of(a.Building.Name, a.Building.NameAr), a.RoomId, a.Room?.Number, a.BedId, a.Bed?.Code,
                a.Notes, s?.Open ?? 0, s?.Total ?? 0, s?.Cost ?? 0, new DateTimeOffset(a.CreatedOnUtc, TimeSpan.Zero), a.NameAr);
        }).ToList();
    }
}
