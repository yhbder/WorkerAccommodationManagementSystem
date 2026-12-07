using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Maintenance;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Preventive maintenance: recurring plans and their scheduled occurrences, next to the corrective
/// requests in <see cref="MaintenanceEndpoints"/>. Same permissions (Maintenance.View / Maintenance.Edit)
/// and the same building scope rules.
/// </summary>
public static class PreventiveMaintenanceEndpoints
{
    private const string View = "Maintenance.View";
    private const string Edit = "Maintenance.Edit";
    private const int MaxChecklistItems = 50;

    public static IEndpointRouteBuilder MapPreventiveMaintenance(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/maintenance/preventive").WithTags("Preventive maintenance");

        g.MapGet("plans", ListPlansAsync).RequireAuthorization(View)
            .WithSummary("Paged plans; filters: buildingCode, category, includeInactive, skip/take.");
        g.MapGet("plans/{id:guid}", GetPlanAsync).RequireAuthorization(View);
        g.MapPost("plans", CreatePlanAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Create a plan; its first occurrence is scheduled on the start date.");
        g.MapPut("plans/{id:guid}", UpdatePlanAsync).RequireAuthorization(Edit)
            .WithSummary("Update a plan. A not-yet-started occurrence is rescheduled from the new settings.");
        g.MapDelete("plans/{id:guid}", DeletePlanAsync).RequireAuthorization(Edit)
            .WithSummary("Deactivates the plan (history is kept) and removes its scheduled occurrence.");

        g.MapGet("occurrences", ListOccurrencesAsync).RequireAuthorization(View)
            .WithSummary("Paged occurrences; filters: assignedToMe, buildingCode, status, open, dueFrom/dueTo, overdue, planId, skip/take.");
        g.MapGet("occurrences/{id:guid}", GetOccurrenceAsync).RequireAuthorization(View);
        g.MapPost("occurrences/{id:guid}/start", StartAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Scheduled → InProgress. An unassigned visit is taken by the caller.");
        g.MapPost("occurrences/{id:guid}/complete", CompleteAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Records checklist ticks and notes, closes the visit and schedules the next one.");
        g.MapPost("occurrences/{id:guid}/skip", SkipAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Skips the visit with a reason and schedules the next one.");
        g.MapPost("occurrences/{id:guid}/raise-request", RaiseRequestAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Opens a corrective maintenance request for a defect found during the visit and links it.");
        return app;
    }

    // ---- Plans ----------------------------------------------------------------------------------

    private static IQueryable<PreventivePlan> ScopedPlans(AppDbContext db, BuildingScope scope)
    {
        var q = db.PreventivePlans.AsNoTracking().Include(p => p.Building).Include(p => p.Room).Include(p => p.Technician);
        return scope.All ? q : q.Where(p => scope.Codes.Contains(p.Building.Code));
    }

    private static async Task<IResult> ListPlansAsync(string? buildingCode, MaintenanceCategory? category, bool? includeInactive, int? skip, int? take,
        AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = ScopedPlans(db, scope);
        if (!string.IsNullOrWhiteSpace(buildingCode))
        {
            if (!scope.Allows(buildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(p => p.Building.Code == buildingCode);
        }
        if (category is { } c) q = q.Where(p => p.Category == c);
        if (includeInactive != true) q = q.Where(p => p.IsActive);

        var pageTake = Math.Clamp(take is null or <= 0 ? 25 : take.Value, 1, 200);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(p => p.Building.Code).ThenBy(p => p.NextDueAt).ThenBy(p => p.Title)
            .Skip(pageSkip).Take(pageTake)
            .Select(p => new
            {
                Plan = p,
                Open = p.Occurrences.Count(o => o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress),
                Completed = p.Occurrences.Count(o => o.Status == PreventiveOccurrenceStatus.Completed)
            })
            .ToListAsync(ct);
        return Results.Ok(new PagedResult<PreventivePlanDto>(items.Select(x => ToDto(x.Plan, x.Open, x.Completed)).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> GetPlanAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var x = await ScopedPlans(db, scope).Where(p => p.Id == id)
            .Select(p => new
            {
                Plan = p,
                Open = p.Occurrences.Count(o => o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress),
                Completed = p.Occurrences.Count(o => o.Status == PreventiveOccurrenceStatus.Completed)
            })
            .FirstOrDefaultAsync(ct);
        return x is null ? Results.Problem(title: "Preventive plan not found", statusCode: 404) : Results.Ok(ToDto(x.Plan, x.Open, x.Completed));
    }

    private static async Task<IResult> CreatePlanAsync(SavePreventivePlanRequest request, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var plan = new PreventivePlan { Id = Guid.NewGuid(), CreatedAt = now, CreatedByUserId = http.User.UserId() };
        var related = await ApplyAsync(plan, request, db, scope, now, ct);
        db.PreventivePlans.Add(plan);
        await PreventiveScheduling.EnsureOpenOccurrenceAsync(db, plan, now, ct);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        (plan.Building, plan.Room, plan.Technician) = related;
        return Results.Created($"/api/maintenance/preventive/plans/{plan.Id}", ToDto(plan, plan.IsActive ? 1 : 0, 0));
    }

    private static async Task<IResult> UpdatePlanAsync(Guid id, SavePreventivePlanRequest request, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var plan = await db.PreventivePlans.Include(p => p.Building).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (plan is null) return Results.Problem(title: "Preventive plan not found", statusCode: 404);
        if (!scope.Allows(plan.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");

        var now = clock.GetUtcNow();
        var related = await ApplyAsync(plan, request, db, scope, now, ct);

        // A visit nobody has started yet follows the new schedule, technician and checklist; one in progress is kept.
        var scheduled = await db.PreventiveOccurrences.Where(o => o.PlanId == plan.Id && o.Status == PreventiveOccurrenceStatus.Scheduled).ToListAsync(ct);
        db.PreventiveOccurrences.RemoveRange(scheduled);
        await db.SaveChangesAsync(ct);
        await PreventiveScheduling.EnsureOpenOccurrenceAsync(db, plan, now, ct);
        await db.SaveChangesAsync(ct);

        var counts = await Counts(db, plan.Id, ct);
        db.ChangeTracker.Clear();
        (plan.Building, plan.Room, plan.Technician) = related;
        return Results.Ok(ToDto(plan, counts.Open, counts.Completed));
    }

    private static async Task<IResult> DeletePlanAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var plan = await db.PreventivePlans.Include(p => p.Building).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (plan is null) return Results.Problem(title: "Preventive plan not found", statusCode: 404);
        if (!scope.Allows(plan.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");

        plan.IsActive = false;
        plan.NextDueAt = null;
        await db.PreventiveOccurrences.Where(o => o.PlanId == plan.Id && o.Status == PreventiveOccurrenceStatus.Scheduled).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Validates and copies the request onto the plan (shared by create and update). Only foreign keys are set:
    /// the returned (untracked) related entities are attached for the response after the save.
    /// </summary>
    private static async Task<(Building Building, Room? Room, AppUser? Technician)> ApplyAsync(PreventivePlan plan, SavePreventivePlanRequest request, AppDbContext db, BuildingScope scope, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
            throw ApiProblemException.Validation(nameof(request.Title), "Title is required.");
        if (request.Title.Trim().Length > 200)
            throw ApiProblemException.Validation(nameof(request.Title), "Title must be at most 200 characters.");
        if (request.Description is { Length: > 2000 })
            throw ApiProblemException.Validation(nameof(request.Description), "Description must be at most 2000 characters.");
        if (request.Interval is < 1 or > 365)
            throw ApiProblemException.Validation(nameof(request.Interval), "Interval must be between 1 and 365.");
        if (request.AssetTag is { Length: > 100 })
            throw ApiProblemException.Validation(nameof(request.AssetTag), "Asset tag must be at most 100 characters.");

        var building = await scope.EnsureAsync(request.BuildingId, ct);
        Room? room = null;
        if (request.RoomId is { } roomId)
            room = await db.Rooms.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roomId && r.BuildingId == building.Id, ct)
                   ?? throw ApiProblemException.Validation(nameof(request.RoomId), "Room does not belong to the building.");

        AppUser? tech = null;
        if (request.TechnicianId is { } techId)
        {
            tech = await db.Users.AsNoTracking().Include(u => u.Roles).ThenInclude(r => r.Role).FirstOrDefaultAsync(u => u.Id == techId && u.IsActive, ct)
                   ?? throw ApiProblemException.Validation(nameof(request.TechnicianId), "Technician not found.");
            if (!tech.Roles.Any(r => r.Role.Name == MaintenanceEndpoints.TechnicianRole || r.Role.GrantsAllPermissions))
                throw ApiProblemException.Validation(nameof(request.TechnicianId), "The selected user is not a technician.");
        }

        var checklist = (request.Checklist ?? []).Select(s => s?.Trim() ?? "").Where(s => s.Length > 0).ToList();
        if (checklist.Count > MaxChecklistItems)
            throw ApiProblemException.Validation(nameof(request.Checklist), $"At most {MaxChecklistItems} checklist items.");
        if (checklist.Any(s => s.Length > 200))
            throw ApiProblemException.Validation(nameof(request.Checklist), "Each checklist item must be at most 200 characters.");

        plan.Title = request.Title.Trim();
        plan.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        plan.Category = request.Category;
        plan.BuildingId = building.Id;
        plan.RoomId = room?.Id;
        plan.AssetTag = string.IsNullOrWhiteSpace(request.AssetTag) ? null : request.AssetTag.Trim();
        plan.Frequency = request.Frequency;
        plan.Interval = request.Interval;
        plan.StartDate = request.StartDate == default ? DateOnly.FromDateTime(now.UtcDateTime) : request.StartDate;
        plan.TechnicianId = tech?.Id;
        plan.Checklist = checklist;
        plan.IsActive = request.IsActive;
        return (building, room, tech);
    }

    private static async Task<(int Open, int Completed)> Counts(AppDbContext db, Guid planId, CancellationToken ct)
    {
        var x = await db.PreventiveOccurrences.Where(o => o.PlanId == planId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Open = g.Count(o => o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress),
                Completed = g.Count(o => o.Status == PreventiveOccurrenceStatus.Completed)
            }).FirstOrDefaultAsync(ct);
        return (x?.Open ?? 0, x?.Completed ?? 0);
    }

    // ---- Occurrences -----------------------------------------------------------------------------

    private static IQueryable<PreventiveOccurrence> ScopedOccurrences(AppDbContext db, BuildingScope scope, bool tracking = false)
    {
        var q = (tracking ? db.PreventiveOccurrences : db.PreventiveOccurrences.AsNoTracking())
            .Include(o => o.Plan).ThenInclude(p => p.Building)
            .Include(o => o.Plan).ThenInclude(p => p.Room)
            .Include(o => o.Technician)
            .Include(o => o.MaintenanceRequest);
        return scope.All ? q : q.Where(o => scope.Codes.Contains(o.Plan.Building.Code));
    }

    private static async Task<IResult> ListOccurrencesAsync(
        bool? assignedToMe, string? buildingCode, PreventiveOccurrenceStatus? status, bool? open, DateOnly? dueFrom, DateOnly? dueTo, bool? overdue, Guid? planId,
        int? skip, int? take, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var q = ScopedOccurrences(db, scope);

        if (assignedToMe == true) { var me = http.User.UserId(); q = q.Where(o => o.TechnicianId == me); }
        if (!string.IsNullOrWhiteSpace(buildingCode))
        {
            if (!scope.Allows(buildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(o => o.Plan.Building.Code == buildingCode);
        }
        if (status is { } s) q = q.Where(o => o.Status == s);
        if (open is { } onlyOpen)
            q = onlyOpen
                ? q.Where(o => o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress)
                : q.Where(o => o.Status == PreventiveOccurrenceStatus.Completed || o.Status == PreventiveOccurrenceStatus.Skipped);
        if (dueFrom is { } from) { var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(o => o.DueAt >= start); }
        if (dueTo is { } to) { var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(o => o.DueAt < end); }
        if (overdue is { } onlyOverdue)
            q = onlyOverdue
                ? q.Where(o => (o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress) && o.DueAt < now)
                : q.Where(o => o.Status == PreventiveOccurrenceStatus.Completed || o.Status == PreventiveOccurrenceStatus.Skipped || o.DueAt >= now);
        if (planId is { } pid) q = q.Where(o => o.PlanId == pid);

        // Open visits first, soonest due on top; history below, most recent first.
        q = q.OrderBy(o => o.Status == PreventiveOccurrenceStatus.Completed || o.Status == PreventiveOccurrenceStatus.Skipped ? 1 : 0)
             .ThenBy(o => o.Status == PreventiveOccurrenceStatus.Completed || o.Status == PreventiveOccurrenceStatus.Skipped ? (DateTimeOffset?)null : o.DueAt)
             .ThenByDescending(o => o.DueAt);

        var pageTake = Math.Clamp(take is null or <= 0 ? 25 : take.Value, 1, 200);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        return Results.Ok(new PagedResult<PreventiveOccurrenceListItemDto>(items.Select(o => ToListItem(o, now)).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> GetOccurrenceAsync(Guid id, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var o = await ScopedOccurrences(db, scope).FirstOrDefaultAsync(x => x.Id == id, ct);
        return o is null ? Results.Problem(title: "Preventive occurrence not found", statusCode: 404) : Results.Ok(ToDto(o, clock.GetUtcNow()));
    }

    /// <summary>Loads a tracked occurrence for a write; 404 when unknown, 403 when its building is out of scope.</summary>
    private static async Task<PreventiveOccurrence?> LoadForWriteAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var o = await db.PreventiveOccurrences
            .Include(x => x.Plan).ThenInclude(p => p.Building)
            .Include(x => x.Plan).ThenInclude(p => p.Room)
            .Include(x => x.Technician)
            .Include(x => x.MaintenanceRequest)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null) return null;
        if (!scope.Allows(o.Plan.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        return o;
    }

    private static async Task<IResult> StartAsync(Guid id, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var o = await LoadForWriteAsync(id, db, scope, ct);
        if (o is null) return Results.Problem(title: "Preventive occurrence not found", statusCode: 404);
        if (o.Status != PreventiveOccurrenceStatus.Scheduled)
            throw ApiProblemException.Conflict("Visit cannot be started", $"The visit is {o.Status}.");

        var now = clock.GetUtcNow();
        o.Status = PreventiveOccurrenceStatus.InProgress;
        o.StartedAt = now;
        if (o.TechnicianId is null)
        {
            // Whoever starts an unassigned visit takes it (same rule as corrective requests).
            o.TechnicianId = http.User.UserId();
            o.Technician = await db.Users.FirstAsync(u => u.Id == o.TechnicianId, ct);
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(o, now));
    }

    private static async Task<IResult> CompleteAsync(Guid id, CompletePreventiveOccurrenceRequest request, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var o = await LoadForWriteAsync(id, db, scope, ct);
        if (o is null) return Results.Problem(title: "Preventive occurrence not found", statusCode: 404);
        if (!o.IsOpen) throw ApiProblemException.Conflict("Visit is closed", $"The visit is already {o.Status}.");
        if (request.Notes is { Length: > 2000 }) throw ApiProblemException.Validation(nameof(request.Notes), "Notes must be at most 2000 characters.");

        var now = clock.GetUtcNow();
        if (request.Checklist is { Count: > 0 })
        {
            // Tick marks are matched by text; unknown lines are appended so ad-hoc checks are kept.
            var ticks = request.Checklist.Where(c => !string.IsNullOrWhiteSpace(c.Text))
                .GroupBy(c => c.Text.Trim(), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Any(c => c.Done), StringComparer.OrdinalIgnoreCase);
            var merged = o.Checklist.Select(c => new PreventiveChecklistItemDto(c.Text, ticks.TryGetValue(c.Text, out var done) ? done : c.Done)).ToList();
            foreach (var extra in ticks.Keys.Where(k => !merged.Any(m => string.Equals(m.Text, k, StringComparison.OrdinalIgnoreCase))).Take(MaxChecklistItems))
                merged.Add(new PreventiveChecklistItemDto(extra, ticks[extra]));
            o.Checklist = merged;
        }
        o.Status = PreventiveOccurrenceStatus.Completed;
        o.StartedAt ??= now;
        o.CompletedAt = now;
        o.CompletedByUserId = http.User.UserId();
        o.CompletedByName = http.User.DisplayName();
        o.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        o.TechnicianId ??= o.CompletedByUserId;

        await PreventiveScheduling.EnsureOpenOccurrenceAsync(db, o.Plan, now, ct);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(o, now));
    }

    private static async Task<IResult> SkipAsync(Guid id, SkipPreventiveOccurrenceRequest request, HttpContext http, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var o = await LoadForWriteAsync(id, db, scope, ct);
        if (o is null) return Results.Problem(title: "Preventive occurrence not found", statusCode: 404);
        if (!o.IsOpen) throw ApiProblemException.Conflict("Visit is closed", $"The visit is already {o.Status}.");
        if (request.Reason is { Length: > 2000 }) throw ApiProblemException.Validation(nameof(request.Reason), "Reason must be at most 2000 characters.");

        var now = clock.GetUtcNow();
        o.Status = PreventiveOccurrenceStatus.Skipped;
        o.CompletedAt = now;
        o.CompletedByUserId = http.User.UserId();
        o.CompletedByName = http.User.DisplayName();
        o.Notes = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

        await PreventiveScheduling.EnsureOpenOccurrenceAsync(db, o.Plan, now, ct);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(o, now));
    }

    private static async Task<IResult> RaiseRequestAsync(Guid id, RaiseRequestFromOccurrenceRequest request, HttpContext http, AppDbContext db,
        BuildingScope scope, AttachmentStorage storage, TimeProvider clock, CancellationToken ct)
    {
        var o = await LoadForWriteAsync(id, db, scope, ct);
        if (o is null) return Results.Problem(title: "Preventive occurrence not found", statusCode: 404);
        if (o.MaintenanceRequest is not null)
            throw ApiProblemException.Conflict("Request already raised", $"Request {o.MaintenanceRequest.Number} is linked to this visit.");
        if (string.IsNullOrWhiteSpace(request.Description))
            throw ApiProblemException.Validation(nameof(request.Description), "Description is required.");
        if (request.Description.Length > 2000)
            throw ApiProblemException.Validation(nameof(request.Description), "Description must be at most 2000 characters.");

        var plan = o.Plan;
        Room? room = plan.Room;
        if (request.RoomId is { } roomId && roomId != plan.RoomId)
        {
            if (plan.RoomId is not null)
                throw ApiProblemException.Validation(nameof(request.RoomId), "The plan is bound to another room.");
            room = await db.Rooms.FirstOrDefaultAsync(r => r.Id == roomId && r.BuildingId == plan.BuildingId, ct)
                   ?? throw ApiProblemException.Validation(nameof(request.RoomId), "Room does not belong to the building.");
        }
        Bed? bed = null;
        if (request.BedId is { } bedId)
        {
            bed = await db.Beds.Include(b => b.Room).FirstOrDefaultAsync(b => b.Id == bedId && b.Room.BuildingId == plan.BuildingId, ct)
                  ?? throw ApiProblemException.Validation(nameof(request.BedId), "Bed does not belong to the building.");
            if (room is not null && bed.RoomId != room.Id)
                throw ApiProblemException.Validation(nameof(request.BedId), "Bed is not in the given room.");
            room ??= bed.Room;
        }

        var now = clock.GetUtcNow();
        var userId = http.User.UserId();
        var userName = http.User.DisplayName();
        var technicianId = o.TechnicianId ?? plan.TechnicianId;

        var mr = new MaintenanceRequest
        {
            Id = Guid.NewGuid(),
            BuildingId = plan.BuildingId,
            RoomId = room?.Id,
            BedId = bed?.Id,
            Category = plan.Category,
            Priority = request.Priority,
            Status = technicianId is null ? MaintenanceStatus.New : MaintenanceStatus.Assigned,
            Description = request.Description.Trim(),
            ReportedByUserId = userId,
            ReportedByName = userName,
            ReportedAt = now,
            DueAt = now + MaintenanceEndpoints.SlaFor(request.Priority),
            TechnicianId = technicianId,
            AffectsBedAvailability = request.AffectsBedAvailability
        };
        mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = now, ByUserId = userId, ByName = userName, Status = MaintenanceStatus.New, Text = $"Raised from preventive visit: {plan.Title}" });
        if (technicianId is not null)
        {
            var techName = (await db.Users.AsNoTracking().Where(u => u.Id == technicianId).Select(u => u.FullName).FirstOrDefaultAsync(ct)) ?? "technician";
            mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = now, ByUserId = userId, ByName = userName, Status = MaintenanceStatus.Assigned, Text = $"Assigned to {techName}" });
        }
        if (request.AffectsBedAvailability && bed is not null && bed.Status is BedStatus.Available or BedStatus.Reserved)
        {
            bed.Status = BedStatus.UnderMaintenance;
            bed.StatusChangedAt = now;
            mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = now, ByUserId = userId, ByName = userName, Text = $"Bed {bed.Code} set to Under maintenance" });
        }

        db.MaintenanceRequests.Add(mr);
        o.MaintenanceRequestId = mr.Id;
        o.MaintenanceRequest = mr;
        await SaveWithNumberAsync(db, mr, now, ct);

        if (request.AttachmentIds is { Count: > 0 })
        {
            var ids = request.AttachmentIds.Distinct().ToList();
            await db.Attachments.Where(a => ids.Contains(a.Id) && (a.EntityId == null || a.EntityId == mr.Id) && a.UploadedByUserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.EntityId, mr.Id).SetProperty(a => a.EntityType, MaintenanceEndpoints.AttachmentEntity), ct);
        }
        var photos = await db.Attachments.AsNoTracking().Where(a => a.EntityType == MaintenanceEndpoints.AttachmentEntity && a.EntityId == mr.Id).ToListAsync(ct);

        mr.Building = plan.Building; mr.Room = room; mr.Bed = bed;
        mr.Technician = technicianId is null ? null : await db.Users.FirstOrDefaultAsync(u => u.Id == technicianId, ct);   // tracked: the idempotency filter saves after us
        return Results.Created($"/api/maintenance/{mr.Id}", mr.ToDto(photos, storage, now));
    }

    /// <summary>Same numbering as MaintenanceEndpoints (MR-yyyy-nnnn); a collision under concurrent inserts is retried.</summary>
    private static async Task SaveWithNumberAsync(AppDbContext db, MaintenanceRequest mr, DateTimeOffset now, CancellationToken ct)
    {
        var prefix = $"MR-{now.Year}-";
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var last = await db.MaintenanceRequests.Where(r => r.Number.StartsWith(prefix))
                .Select(r => r.Number).OrderByDescending(n => n).FirstOrDefaultAsync(ct);
            var next = last is null ? 1 : int.Parse(last[prefix.Length..]) + 1;
            mr.Number = $"{prefix}{next:0000}";
            try { await db.SaveChangesAsync(ct); return; }
            catch (DbUpdateException) when (attempt < 4) { /* number taken by a concurrent insert: retry */ }
        }
    }

    // ---- Mapping --------------------------------------------------------------------------------

    public static bool IsOverdue(PreventiveOccurrence o, DateTimeOffset now) => o.IsOpen && o.DueAt < now;

    private static PreventivePlanDto ToDto(PreventivePlan p, int open, int completed) =>
        new(p.Id, p.Title, p.Description, p.Category, p.BuildingId, p.Building.Code, p.Building.Name,
            p.RoomId, p.Room?.Number, p.AssetTag, p.Frequency, p.Interval, p.StartDate, p.NextDueAt,
            p.TechnicianId, p.Technician?.FullName, p.Checklist, p.IsActive, p.CreatedAt, open, completed);

    private static PreventiveOccurrenceDto ToDto(PreventiveOccurrence o, DateTimeOffset now) =>
        new(o.Id, o.PlanId, o.Plan.Title, o.Plan.Description, o.Plan.Category, o.Plan.Frequency, o.Plan.Interval,
            o.Plan.BuildingId, o.Plan.Building.Code, o.Plan.Building.Name, o.Plan.RoomId, o.Plan.Room?.Number, o.Plan.AssetTag,
            o.DueAt, o.Status, IsOverdue(o, now), o.TechnicianId, o.Technician?.FullName,
            o.StartedAt, o.CompletedAt, o.CompletedByName, o.Notes, o.Checklist,
            o.MaintenanceRequestId, o.MaintenanceRequest?.Number,
            o.IsOpen ? null : o.Plan.NextDueAt);

    private static PreventiveOccurrenceListItemDto ToListItem(PreventiveOccurrence o, DateTimeOffset now) =>
        new(o.Id, o.PlanId, o.Plan.Title, o.Plan.Building.Code, o.Plan.Room?.Number, o.Plan.AssetTag, o.Plan.Category,
            o.DueAt, o.Status, IsOverdue(o, now), o.Technician?.FullName,
            o.Checklist.Count(c => c.Done), o.Checklist.Count);
}
