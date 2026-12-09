using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

public static class MaintenanceEndpoints
{
    private const string View = "Maintenance.View";
    private const string Edit = "Maintenance.Edit";
    /// <summary>Shared with the clients so the mobile app's "Assigned to me" default keys on the same role name.</summary>
    public const string TechnicianRole = WellKnownRoles.Technician;
    public const string AttachmentEntity = "MaintenanceRequest";

    public static IEndpointRouteBuilder MapMaintenance(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/maintenance").WithTags("Maintenance");
        g.MapGet("", ListAsync).RequireAuthorization(View)
            .WithSummary("Paged list; filters: assignedToMe, status, buildingCode, overdue, search, sortBy/sortDesc, skip/take.");
        g.MapGet("technicians", TechniciansAsync).RequireAuthorization(View);
        g.MapGet("{id:guid}", GetAsync).RequireAuthorization(View);
        g.MapPost("", CreateAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Create a request. Send Idempotency-Key so retries are safe.");
        g.MapPost("{id:guid}/status", ChangeStatusAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Change status (New → Assigned → InProgress → Completed, OnHold, Cancelled). 409 on an invalid transition.");
        return app;
    }

    private static IQueryable<MaintenanceRequest> Scoped(AppDbContext db, BuildingScope scope)
    {
        var q = db.MaintenanceRequests.AsNoTracking()
            .Include(r => r.Building).Include(r => r.Room).Include(r => r.Bed).Include(r => r.Technician).Include(r => r.Asset);
        return scope.All ? q : q.Where(r => scope.Codes.Contains(r.Building.Code));
    }

    private static async Task<IResult> ListAsync(
        bool? assignedToMe, MaintenanceStatus? status, string? buildingCode, bool? overdue, string? search, Guid? assetId,
        int? skip, int? take, string? sortBy, bool? sortDesc,
        HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        // Every query value is optional (the client omits what it does not filter on).
        var filter = new MaintenanceFilter
        {
            AssignedToMe = assignedToMe ?? false, Status = status, BuildingCode = buildingCode, Overdue = overdue,
            Search = search, AssetId = assetId, Skip = skip ?? 0, Take = take ?? 25, SortBy = sortBy, SortDesc = sortDesc ?? false
        };
        var now = clock.GetUtcNow();
        var q = Scoped(db, scope);

        if (filter.AssignedToMe) { var me = http.User.UserId(); q = q.Where(r => r.TechnicianId == me); }
        if (filter.Status is { } wantedStatus) q = q.Where(r => r.Status == wantedStatus);
        if (filter.AssetId is { } wantedAsset) q = q.Where(r => r.AssetId == wantedAsset);
        if (!string.IsNullOrWhiteSpace(filter.BuildingCode))
        {
            if (!scope.Allows(filter.BuildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(r => r.Building.Code == filter.BuildingCode);
        }
        if (filter.Overdue is { } onlyOverdue)
        {
            q = onlyOverdue
                ? q.Where(r => r.Status != MaintenanceStatus.Completed && r.Status != MaintenanceStatus.Cancelled && r.DueAt < now)
                : q.Where(r => r.Status == MaintenanceStatus.Completed || r.Status == MaintenanceStatus.Cancelled || r.DueAt == null || r.DueAt >= now);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            q = q.Where(r => r.Number.Contains(s) || r.Description.Contains(s) || (r.Room != null && r.Room.Number.Contains(s)) || (r.Asset != null && r.Asset.Tag.Contains(s)));
        }

        q = (filter.SortBy?.ToLowerInvariant(), filter.SortDesc) switch
        {
            ("dueat", false) => q.OrderBy(r => r.DueAt),
            ("dueat", true) => q.OrderByDescending(r => r.DueAt),
            ("priority", false) => q.OrderBy(r => r.Priority).ThenByDescending(r => r.ReportedAt),
            ("priority", true) => q.OrderByDescending(r => r.Priority).ThenByDescending(r => r.ReportedAt),
            ("status", false) => q.OrderBy(r => r.Status).ThenByDescending(r => r.ReportedAt),
            ("status", true) => q.OrderByDescending(r => r.Status).ThenByDescending(r => r.ReportedAt),
            ("reportedat", false) => q.OrderBy(r => r.ReportedAt),
            _ => q.OrderByDescending(r => r.ReportedAt)
        };

        var pageTake = Math.Clamp(filter.Take <= 0 ? 25 : filter.Take, 1, 200);
        var pageSkip = Math.Max(0, filter.Skip);
        var total = await q.CountAsync(ct);
        var items = await q.Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        return Results.Ok(new PagedResult<MaintenanceListItemDto>(items.Select(r => r.ToListItem(now)).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> TechniciansAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Roles.Any(r => r.Role.Name == TechnicianRole))
            .OrderBy(u => u.FullName)
            .Select(u => new LookupDto(u.Id, u.EmployeeNumber, u.FullName, u.FullNameAr))
            .ToListAsync(ct));

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, BuildingScope scope, AttachmentStorage storage, TimeProvider clock, CancellationToken ct)
    {
        var r = await Scoped(db, scope).Include(x => x.Events).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return Results.Problem(title: "Maintenance request not found", statusCode: 404);
        var photos = await db.Attachments.AsNoTracking().Where(a => a.EntityType == AttachmentEntity && a.EntityId == id).OrderBy(a => a.UploadedAt).ToListAsync(ct);
        return Results.Ok(r.ToDto(photos, storage, clock.GetUtcNow()));
    }

    private static async Task<IResult> CreateAsync(CreateMaintenanceRequest request, HttpContext http, AppDbContext db,
        BuildingScope scope, AttachmentStorage storage, TimeProvider clock, LookupService lookups, NotificationService notifications, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Description))
            throw ApiProblemException.Validation(nameof(request.Description), "Description is required.");
        if (request.Description.Length > 2000)
            throw ApiProblemException.Validation(nameof(request.Description), "Description must be at most 2000 characters.");
        var category = (await lookups.ResolveAsync(LookupKind.MaintenanceCategory, request.Category, nameof(request.Category), required: true, ct))!;

        // The bed row is locked before it is read, so a hold never lands on a bed a check-in is taking at the same time.
        return await db.WithLockedBedsAsync(_ => Task.FromResult<IEnumerable<Guid>?>(request.BedId is { } lockBed ? [lockBed] : null), async _ =>
        {
        var building = await scope.EnsureAsync(request.BuildingId, ct);
        Room? room = null;
        Bed? bed = null;
        if (request.RoomId is { } roomId)
            room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId && r.BuildingId == building.Id, ct)
                   ?? throw ApiProblemException.Validation(nameof(request.RoomId), "Room does not belong to the building.");
        if (request.BedId is { } bedId)
        {
            bed = await db.Beds.Include(b => b.Room).FirstOrDefaultAsync(b => b.Id == bedId && b.Room.BuildingId == building.Id, ct)
                  ?? throw ApiProblemException.Validation(nameof(request.BedId), "Bed does not belong to the building.");
            if (room is not null && bed.RoomId != room.Id)
                throw ApiProblemException.Validation(nameof(request.BedId), "Bed is not in the given room.");
            room ??= bed.Room;
        }
        Asset? asset = null;
        if (request.AssetId is { } assetId)
        {
            asset = await db.Assets.Include(a => a.Room).FirstOrDefaultAsync(a => a.Id == assetId && a.BuildingId == building.Id, ct)
                    ?? throw ApiProblemException.Validation(nameof(request.AssetId), "Asset does not belong to the building.");
            if (asset.Status == AssetStatus.Disposed)
                throw ApiProblemException.Validation(nameof(request.AssetId), "A disposed asset cannot receive requests.");
            if (room is not null && asset.RoomId is { } assetRoom && assetRoom != room.Id)
                throw ApiProblemException.Validation(nameof(request.AssetId), "Asset is not in the given room.");
            room ??= asset.Room;
        }

        var now = clock.GetUtcNow();
        var userId = http.User.UserId();
        var mr = NewRequest(building, room, bed, category, request.Priority, request.Description, request.AffectsBedAvailability,
            userId, http.User.DisplayName(), now, MaintenanceEvents.Created(now, userId, http.User.DisplayName()));
        if (asset is not null) HoldAsset(mr, asset, userId, http.User.DisplayName(), now);

        db.MaintenanceRequests.Add(mr);
        await SaveWithNumberAsync(db, [mr], now, ct);

        mr.Building = building; mr.Room = room; mr.Bed = bed; mr.Asset = asset;
        await notifications.RequestCreatedAsync(mr, userId, ct);

        if (request.AttachmentIds is { Count: > 0 })
            await LinkAttachmentsAsync(db, request.AttachmentIds, mr.Id, userId, ct);

        var photos = await db.Attachments.AsNoTracking().Where(a => a.EntityType == AttachmentEntity && a.EntityId == mr.Id).ToListAsync(ct);
        return Results.Created($"/api/maintenance/{mr.Id}", mr.ToDto(photos, storage, now));
        }, ct);
    }

    private static async Task<IResult> ChangeStatusAsync(Guid id, ChangeMaintenanceStatusRequest request, HttpContext http, AppDbContext db,
        BuildingScope scope, AttachmentStorage storage, NotificationService notifications, TimeProvider clock, CancellationToken ct)
    {
        // Events on an already-tracked request must be added through the DbSet: a pre-keyed entity discovered
        // through the navigation would be tracked as Modified and its UPDATE would hit no row.
        void AddEvent(MaintenanceRequest r, MaintenanceEvent e)
        {
            e.RequestId = r.Id;
            db.MaintenanceEvents.Add(e);
            r.Events.Add(e);
        }

        // Completing or cancelling releases the bed hold: the bed row is locked first, so the release sees the bed as a
        // check-in or check-out that ran meanwhile left it, instead of overwriting it with a stale copy.
        return await db.WithLockedBedsAsync(async c =>
        {
            var heldBed = await db.MaintenanceRequests.AsNoTracking().Where(r => r.Id == id && r.AffectsBedAvailability).Select(r => r.BedId).FirstOrDefaultAsync(c);
            return heldBed is { } b ? [b] : null;
        }, async _ =>
        {
        var mr = await db.MaintenanceRequests
            .Include(r => r.Building).Include(r => r.Room).Include(r => r.Bed).Include(r => r.Technician).Include(r => r.Events).Include(r => r.Asset)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (mr is null) return Results.Problem(title: "Maintenance request not found", statusCode: 404);
        if (!scope.Allows(mr.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");

        if (!mr.IsOpen)
            throw ApiProblemException.Conflict("Request is closed", $"Request {mr.Number} is {mr.Status} and cannot change status.");
        if (!Allowed(mr.Status).Contains(request.Status))
            throw ApiProblemException.Conflict("Invalid status transition", $"{mr.Status} → {request.Status} is not allowed.");

        var now = clock.GetUtcNow();
        var userId = http.User.UserId();
        var userName = http.User.DisplayName();

        if (request.Status == MaintenanceStatus.Assigned || request.TechnicianId is not null)
        {
            var techId = request.TechnicianId ?? mr.TechnicianId
                         ?? throw ApiProblemException.Validation(nameof(request.TechnicianId), "A technician is required to assign the request.");
            var tech = await db.Users.Include(u => u.Roles).ThenInclude(r => r.Role).FirstOrDefaultAsync(u => u.Id == techId && u.IsActive, ct)
                       ?? throw ApiProblemException.Validation(nameof(request.TechnicianId), "Technician not found.");
            if (!tech.Roles.Any(r => r.Role.Name == TechnicianRole || r.Role.GrantsAllPermissions))
                throw ApiProblemException.Validation(nameof(request.TechnicianId), "The selected user is not a technician.");
            if (mr.TechnicianId != tech.Id)
            {
                AddEvent(mr, MaintenanceEvents.Assigned(now, userId, userName, tech.FullName, null));
                mr.Technician = tech;
                await notifications.RequestAssignedAsync(mr, tech.Id, userId, userName, ct);
            }
            mr.TechnicianId = tech.Id;
            mr.Technician = tech;
        }
        if (request.Status == MaintenanceStatus.InProgress && mr.TechnicianId is null)
        {
            // A technician who starts work on an unassigned request takes it.
            mr.TechnicianId = userId;
            mr.Technician = await db.Users.FirstAsync(u => u.Id == userId, ct);
        }

        if (request.Cost is { } cost)
        {
            if (cost < 0) throw ApiProblemException.Validation(nameof(request.Cost), "Cost cannot be negative.");
            mr.Cost = cost;
        }

        mr.Status = request.Status;
        AddEvent(mr, string.IsNullOrWhiteSpace(request.Note)
            ? MaintenanceEvents.StatusChanged(now, userId, userName, request.Status)
            : MaintenanceEvents.Note(now, userId, userName, request.Status, request.Note.Trim()));

        if (request.Status is MaintenanceStatus.Completed or MaintenanceStatus.Cancelled)
        {
            mr.CompletedAt = now;
            if (mr.AffectsBedAvailability && mr.Bed is { Status: BedStatus.UnderMaintenance } bed)
            {
                bed.Status = bed.WorkerId is null ? BedStatus.Available : BedStatus.Occupied;
                bed.StatusChangedAt = now;
                AddEvent(mr, MaintenanceEvents.BedBackTo(now, userId, userName, bed.Code, bed.Status));
            }
            if (mr.Asset is { Status: AssetStatus.UnderMaintenance } asset && !await HasOtherOpenRequestsAsync(db, asset.Id, mr.Id, ct))
            {
                asset.Status = AssetStatus.InService;
                AddEvent(mr, MaintenanceEvents.AssetBackInService(now, userId, userName, asset.Tag));
            }
        }

        await db.SaveChangesAsync(ct);
        if (request.Status == MaintenanceStatus.Completed) await notifications.RequestCompletedAsync(mr, userId, userName, ct);
        if (request.AttachmentIds is { Count: > 0 })
            await LinkAttachmentsAsync(db, request.AttachmentIds, mr.Id, userId, ct);

        var photos = await db.Attachments.AsNoTracking().Where(a => a.EntityType == AttachmentEntity && a.EntityId == mr.Id).OrderBy(a => a.UploadedAt).ToListAsync(ct);
        return Results.Ok(mr.ToDto(photos, storage, now));
        }, ct);
    }

    private static MaintenanceStatus[] Allowed(MaintenanceStatus from) => from switch
    {
        MaintenanceStatus.New => [MaintenanceStatus.Assigned, MaintenanceStatus.InProgress, MaintenanceStatus.OnHold, MaintenanceStatus.Cancelled],
        MaintenanceStatus.Assigned => [MaintenanceStatus.Assigned, MaintenanceStatus.InProgress, MaintenanceStatus.OnHold, MaintenanceStatus.Cancelled],
        MaintenanceStatus.InProgress => [MaintenanceStatus.OnHold, MaintenanceStatus.Completed, MaintenanceStatus.Cancelled],
        MaintenanceStatus.OnHold => [MaintenanceStatus.Assigned, MaintenanceStatus.InProgress, MaintenanceStatus.Cancelled],
        _ => []
    };

    public static TimeSpan SlaFor(MaintenancePriority p) => p switch
    {
        MaintenancePriority.Urgent => TimeSpan.FromHours(4),
        MaintenancePriority.High => TimeSpan.FromHours(24),
        MaintenancePriority.Normal => TimeSpan.FromDays(3),
        _ => TimeSpan.FromDays(7)
    };

    /// <summary>
    /// Builds a new corrective request with its "created" event and, when it affects availability, flags an
    /// Available/Reserved bed as Under maintenance. Shared with the inventory resolution workflow; the caller
    /// adds the request to the DbSet and saves through <see cref="SaveWithNumberAsync"/>.
    /// </summary>
    public static MaintenanceRequest NewRequest(Building building, Room? room, Bed? bed, string category, MaintenancePriority priority,
        string description, bool affectsBedAvailability, Guid userId, string userName, DateTimeOffset now, MaintenanceEvent created)
    {
        var mr = new MaintenanceRequest
        {
            Id = Guid.NewGuid(),
            BuildingId = building.Id,
            RoomId = room?.Id,
            BedId = bed?.Id,
            Category = category,
            Priority = priority,
            Status = MaintenanceStatus.New,
            Description = description.Trim(),
            ReportedByUserId = userId,
            ReportedByName = userName,
            ReportedAt = now,
            DueAt = now + SlaFor(priority),
            AffectsBedAvailability = affectsBedAvailability
        };
        mr.Events.Add(created);

        if (affectsBedAvailability && bed is not null && bed.Status is BedStatus.Available or BedStatus.Reserved)
        {
            bed.Status = BedStatus.UnderMaintenance;
            bed.StatusChangedAt = now;
            mr.Events.Add(MaintenanceEvents.BedUnderMaintenance(now, userId, userName, bed.Code));
        }
        return mr;
    }

    /// <summary>Links a new request to an asset and, while the request is open, holds the asset as Under maintenance.</summary>
    public static void HoldAsset(MaintenanceRequest mr, Asset asset, Guid userId, string userName, DateTimeOffset now)
    {
        mr.AssetId = asset.Id;
        mr.Asset = asset;
        if (asset.Status != AssetStatus.InService) return;
        asset.Status = AssetStatus.UnderMaintenance;
        mr.Events.Add(MaintenanceEvents.AssetUnderMaintenance(now, userId, userName, asset.Tag));
    }

    public static Task<bool> HasOtherOpenRequestsAsync(AppDbContext db, Guid assetId, Guid exceptRequestId, CancellationToken ct) =>
        db.MaintenanceRequests.AnyAsync(r => r.AssetId == assetId && r.Id != exceptRequestId && r.Status != MaintenanceStatus.Completed && r.Status != MaintenanceStatus.Cancelled, ct);

    /// <summary>
    /// Numbers the new requests MR-yyyy-nnnn (consecutively) and saves every pending change; a collision under
    /// concurrent inserts is retried with the next numbers. With no new request it is a plain save.
    /// </summary>
    public static async Task SaveWithNumberAsync(AppDbContext db, IReadOnlyList<MaintenanceRequest> requests, DateTimeOffset now, CancellationToken ct)
    {
        if (requests.Count == 0) { await db.SaveChangesAsync(ct); return; }
        var prefix = $"MR-{now.Year}-";
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                // MR-yyyy-nnnn from the year's counter row; the only race left is two callers creating the row
                // for a new year at the same moment, which the duplicate key below reports.
                var first = await NumberSequences.NextAsync(db, prefix, requests.Count,
                    async c => NumberSequences.Tail(await db.MaintenanceRequests.Where(r => r.Number.StartsWith(prefix)).MaxAsync(r => (string?)r.Number, c), prefix), ct);
                var numbers = NumberSequences.Format(prefix, first, requests.Count);
                for (var i = 0; i < requests.Count; i++) requests[i].Number = numbers[i];
                await db.SaveChangesAsync(ct);
                return;
            }
            catch (Exception ex) when (attempt < 4 && NumberSequences.IsCollision(ex)) { /* retry with the next numbers */ }
        }
    }

    private static async Task LinkAttachmentsAsync(AppDbContext db, IReadOnlyList<Guid> ids, Guid requestId, Guid userId, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        await db.Attachments
            .Where(a => list.Contains(a.Id) && (a.EntityId == null || a.EntityId == requestId) && a.UploadedByUserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.EntityId, requestId).SetProperty(a => a.EntityType, AttachmentEntity), ct);
    }
}
