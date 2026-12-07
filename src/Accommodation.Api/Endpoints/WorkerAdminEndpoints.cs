using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Workers master data for the office: create / update / deactivate workers, assign or release a bed, list
/// employers. Reads stay in InventoryEndpoints (GET api/workers). Permissions: Workers.Edit / Workers.Delete;
/// bed moves are checked against the caller's building scope.
/// </summary>
public static class WorkerAdminEndpoints
{
    private const string Edit = "Workers.Edit";
    private const string Delete = "Workers.Delete";

    public static IEndpointRouteBuilder MapWorkerAdmin(this IEndpointRouteBuilder app)
    {
        app.MapGet("api/employers", EmployersAsync).WithTags("Workers").RequireAuthorization("Workers.View")
            .WithSummary("Employers (contracting companies) with contracted beds and active head count.");

        var w = app.MapGroup("api/workers").WithTags("Workers");
        w.MapPost("", CreateAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Create a worker (no bed yet).");
        w.MapPut("{id:guid}", UpdateAsync).RequireAuthorization(Edit)
            .WithSummary("Update a worker's master data.");
        w.MapPost("{id:guid}/bed", AssignBedAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Move the worker to a bed (Available or Reserved, inside your scope) or release the current one (bedId = null).");
        w.MapDelete("{id:guid}", DeactivateAsync).RequireAuthorization(Delete)
            .WithSummary("Deactivate a worker and release their bed.");
        return app;
    }

    private static async Task<IResult> EmployersAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Employers.AsNoTracking().OrderBy(e => e.Name)
            .Select(e => new EmployerDto(e.Id, e.Code, e.Name, e.ContractedBeds, e.ContractStart, e.ContractEnd, e.Workers.Count(w => w.IsActive)))
            .ToListAsync(ct));

    private static async Task<IResult> CreateAsync(SaveWorkerRequest request, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var (employer, employee, name, nationalId) = await ValidateAsync(request, null, db, ct);
        var worker = new Worker
        {
            Id = Guid.NewGuid(),
            EmployerId = employer.Id,
            Employer = employer,
            EmployeeNumber = employee,
            FullName = name,
            Nationality = Trim(request.Nationality, 60),
            NationalId = nationalId,
            Phone = Trim(request.Phone, 30),
            ExpectedCheckOut = request.ExpectedCheckOut,
            IsActive = true
        };
        db.Workers.Add(worker);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/workers/{worker.Id}", worker.ToDto(null, http.User.CanViewSensitive()));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveWorkerRequest request, HttpContext http, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var worker = await db.Workers.Include(w => w.Employer).FirstOrDefaultAsync(w => w.Id == id, ct)
                     ?? throw ApiProblemException.NotFound("Worker not found");
        var bed = await CurrentBedAsync(id, db, ct);
        if (bed is not null && !scope.Allows(bed.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");

        var (employer, employee, name, nationalId) = await ValidateAsync(request, id, db, ct);
        worker.EmployerId = employer.Id;
        worker.Employer = employer;
        worker.EmployeeNumber = employee;
        worker.FullName = name;
        worker.Nationality = Trim(request.Nationality, 60);
        worker.NationalId = nationalId;
        worker.Phone = Trim(request.Phone, 30);
        worker.ExpectedCheckOut = request.ExpectedCheckOut;
        await db.SaveChangesAsync(ct);
        return Results.Ok(worker.ToDto(bed, http.User.CanViewSensitive()));
    }

    private static async Task<IResult> AssignBedAsync(Guid id, AssignBedRequest request, HttpContext http, AppDbContext db, BuildingScope scope,
        TimeProvider clock, CancellationToken ct)
    {
        var worker = await db.Workers.Include(w => w.Employer).FirstOrDefaultAsync(w => w.Id == id, ct)
                     ?? throw ApiProblemException.NotFound("Worker not found");
        if (!worker.IsActive) throw ApiProblemException.Conflict("Worker is inactive");
        var now = clock.GetUtcNow();

        var current = await CurrentBedAsync(id, db, ct);
        if (current is not null && !scope.Allows(current.Room.Building.Code))
            throw ApiProblemException.Forbidden("Building outside your scope", $"The worker's current bed is in {current.Room.Building.Code}.");

        Bed? target = null;
        if (request.BedId is { } bedId)
        {
            if (current?.Id == bedId) return Results.Ok(worker.ToDto(current, http.User.CanViewSensitive()));
            target = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).FirstOrDefaultAsync(b => b.Id == bedId, ct)
                     ?? throw ApiProblemException.Validation(nameof(request.BedId), "Bed not found.");
            if (!scope.Allows(target.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
            if (target.Status is not (BedStatus.Available or BedStatus.Reserved) || target.WorkerId is not null)
                throw ApiProblemException.Conflict("Bed is not available", $"Bed {target.Code} in room {target.Room.Number} is {target.Status}.");
        }

        if (current is not null)
        {
            current.WorkerId = null;
            current.Status = BedStatus.Available;
            current.StatusChangedAt = now;
        }
        if (target is not null)
        {
            target.WorkerId = worker.Id;
            target.Status = BedStatus.Occupied;
            target.StatusChangedAt = now;
            worker.CheckedInAt ??= now;
        }
        else
        {
            worker.CheckedInAt = null;
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(worker.ToDto(target, http.User.CanViewSensitive()));
    }

    private static async Task<IResult> DeactivateAsync(Guid id, AppDbContext db, BuildingScope scope, TimeProvider clock, CancellationToken ct)
    {
        var worker = await db.Workers.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw ApiProblemException.NotFound("Worker not found");
        var bed = await CurrentBedAsync(id, db, ct);
        if (bed is not null)
        {
            if (!scope.Allows(bed.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
            bed.WorkerId = null;
            bed.Status = BedStatus.Available;
            bed.StatusChangedAt = clock.GetUtcNow();
        }
        worker.IsActive = false;
        worker.CheckedInAt = null;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ---- helpers --------------------------------------------------------------------------------------
    private static Task<Bed?> CurrentBedAsync(Guid workerId, AppDbContext db, CancellationToken ct) =>
        db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).FirstOrDefaultAsync(b => b.WorkerId == workerId, ct);

    private static async Task<(Employer Employer, string Employee, string Name, string NationalId)> ValidateAsync(
        SaveWorkerRequest request, Guid? existingId, AppDbContext db, CancellationToken ct)
    {
        var employee = Required(request.EmployeeNumber, nameof(request.EmployeeNumber), 30);
        var name = Required(request.FullName, nameof(request.FullName), 200);
        var nationalId = Required(request.NationalId, nameof(request.NationalId), 30);
        if (nationalId.Length < 5) throw ApiProblemException.Validation(nameof(request.NationalId), "National ID must be at least 5 characters.");

        var employer = await db.Employers.FirstOrDefaultAsync(e => e.Id == request.EmployerId, ct)
                       ?? throw ApiProblemException.Validation(nameof(request.EmployerId), "Employer not found.");
        if (await db.Workers.AnyAsync(w => w.EmployeeNumber == employee && w.Id != existingId, ct))
            throw ApiProblemException.Conflict("Employee number already in use");
        return (employer, employee, name, nationalId);
    }

    private static string Required(string? value, string field, int maxLength)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) throw ApiProblemException.Validation(field, $"{field} is required.");
        if (v.Length > maxLength) throw ApiProblemException.Validation(field, $"{field} must be at most {maxLength} characters.");
        return v;
    }

    private static string? Trim(string? value, int maxLength)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) ? null : v.Length > maxLength ? v[..maxLength] : v;
    }
}
