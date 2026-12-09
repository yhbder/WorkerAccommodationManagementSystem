using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Workers;
using Accommodation.Contracts.Setup;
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
        Results.Ok(await db.Employers.AsNoTracking().OrderBy(e => e.Name).ToEmployerDtos().ToListAsync(ct));

    private static async Task<IResult> CreateAsync(SaveWorkerRequest request, HttpContext http, AppDbContext db, LookupService lookups, CancellationToken ct)
    {
        var (employer, employee, name, nationalId) = await ValidateAsync(request, null, db, ct);
        var (nationality, category) = await LookupsAsync(request, lookups, ct);
        var worker = new Worker
        {
            Id = Guid.NewGuid(),
            EmployerId = employer.Id,
            Employer = employer,
            EmployeeNumber = employee,
            FullName = name,
            FullNameAr = Names.Clean(request.FullNameAr, nameof(request.FullNameAr)),
            Nationality = nationality,
            NationalId = nationalId,
            Phone = Trim(request.Phone, 30),
            ExpectedCheckOut = request.ExpectedCheckOut,
            NationalIdExpiry = request.NationalIdExpiry,
            Category = category,
            Shift = request.Shift,
            IsActive = true
        };
        db.Workers.Add(worker);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/workers/{worker.Id}", worker.ToDto(null, http.User.CanViewSensitive()));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveWorkerRequest request, HttpContext http, AppDbContext db, BuildingScope scope, LookupService lookups, CancellationToken ct)
    {
        var worker = await db.Workers.Include(w => w.Employer).FirstOrDefaultAsync(w => w.Id == id, ct)
                     ?? throw ApiProblemException.NotFound("Worker not found");
        var bed = await CurrentBedAsync(id, db, ct);
        if (bed is not null && !scope.Allows(bed.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");

        var (employer, employee, name, nationalId) = await ValidateAsync(request, id, db, ct);
        var (nationality, category) = await LookupsAsync(request, lookups, ct);
        worker.EmployerId = employer.Id;
        worker.Employer = employer;
        worker.EmployeeNumber = employee;
        worker.FullName = name;
        worker.FullNameAr = Names.Clean(request.FullNameAr, nameof(request.FullNameAr));
        worker.Nationality = nationality;
        worker.NationalId = nationalId;
        worker.Phone = Trim(request.Phone, 30);
        worker.ExpectedCheckOut = request.ExpectedCheckOut;
        worker.NationalIdExpiry = request.NationalIdExpiry;
        worker.Category = category;
        worker.Shift = request.Shift;
        await db.SaveChangesAsync(ct);
        return Results.Ok(worker.ToDto(bed, http.User.CanViewSensitive()));
    }

    /// <summary>
    /// Kept for the mobile client and older callers: the bed change is recorded as a movement (check-in, transfer or
    /// check-out) through <see cref="MovementService"/>, so history and contract limits apply here too. When the
    /// settings require approval the movement waits and 202 is returned with the worker unchanged.
    /// </summary>
    private static async Task<IResult> AssignBedAsync(Guid id, AssignBedRequest request, HttpContext http, AppDbContext db, MovementService movements, CancellationToken ct)
    {
        var worker = await db.Workers.AsNoTracking().Include(w => w.Employer).FirstOrDefaultAsync(w => w.Id == id, ct)
                     ?? throw ApiProblemException.NotFound("Worker not found");
        var current = await db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(r => r.Building).FirstOrDefaultAsync(b => b.WorkerId == id, ct);
        if (request.BedId == current?.Id) return Results.Ok(worker.ToDto(current, http.User.CanViewSensitive()));

        var type = request.BedId is null ? MovementType.CheckOut : current is null ? MovementType.CheckIn : MovementType.Transfer;
        var m = await movements.RequestAsync(new RequestMovementRequest(type, id, request.BedId, "Assigned from the Workers page", null, null), ct);
        var dto = await WorkerDtoAsync(id, db, http, ct);
        return m.Status == MovementStatus.Executed ? Results.Ok(dto) : Results.Accepted($"/api/movements/{m.Id}", dto);
    }

    /// <summary>Recorded as a move-out movement; 202 when it has to wait for approval.</summary>
    private static async Task<IResult> DeactivateAsync(Guid id, AppDbContext db, MovementService movements, CancellationToken ct)
    {
        var worker = await db.Workers.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw ApiProblemException.NotFound("Worker not found");
        if (!worker.IsActive && !await db.Beds.AnyAsync(b => b.WorkerId == id, ct)) return Results.NoContent();
        var m = await movements.RequestAsync(new RequestMovementRequest(MovementType.MoveOut, id, null, "Deactivated from the Workers page", null, null), ct);
        return m.Status == MovementStatus.Executed ? Results.NoContent() : Results.Accepted($"/api/movements/{m.Id}");
    }

    private static async Task<WorkerDto> WorkerDtoAsync(Guid id, AppDbContext db, HttpContext http, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var worker = await db.Workers.AsNoTracking().Include(w => w.Employer).FirstAsync(w => w.Id == id, ct);
        var bed = await db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(r => r.Building).FirstOrDefaultAsync(b => b.WorkerId == id, ct);
        return worker.ToDto(bed, http.User.CanViewSensitive());
    }

    // ---- helpers --------------------------------------------------------------------------------------
    /// <summary>Nationality and category are codes from the Setup lists; both optional.</summary>
    private static async Task<(string? Nationality, string? Category)> LookupsAsync(SaveWorkerRequest request, LookupService lookups, CancellationToken ct) =>
        (await lookups.ResolveAsync(LookupKind.Nationality, request.Nationality, nameof(request.Nationality), required: false, ct),
         await lookups.ResolveAsync(LookupKind.WorkerCategory, request.Category, nameof(request.Category), required: false, ct));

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
        if (await db.Workers.AnyAsync(w => w.NationalId == nationalId && w.Id != existingId, ct))
            throw ApiProblemException.Conflict("National ID already registered", "Another worker holds this national ID / Iqama number.");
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
