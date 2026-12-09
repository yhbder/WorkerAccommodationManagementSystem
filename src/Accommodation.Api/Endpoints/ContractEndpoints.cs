using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Employer contracts (period, contracted beds or rooms, allocated buildings) and the employers themselves. Contracts
/// are per employer, not per building, so they are estate-wide: Contracts.View / Edit / Delete decide access. A
/// contract by specific rooms keeps those rooms for the employer; the movement service enforces that.
/// </summary>
public static class ContractEndpoints
{
    private const string View = "Contracts.View";
    private const string Edit = "Contracts.Edit";
    private const string Delete = "Contracts.Delete";

    public static IEndpointRouteBuilder MapContracts(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/contracts").WithTags("Contracts");
        g.MapGet("", ListAsync).RequireAuthorization(View)
            .WithSummary("Paged contracts with the employer's contracted vs. used beds; filters: employerId, includeInactive, expiringWithinDays or expiringOnly (the configured warning window), skip/take.");
        g.MapGet("expiring", ExpiringAsync).RequireAuthorization(View)
            .WithSummary("Contracts ending within N days (default: the configured warning window), each with the workers it affects.");
        g.MapGet("{id:guid}", GetAsync).RequireAuthorization(View);
        g.MapPost("", CreateAsync).RequireAuthorization(Edit).WithIdempotency();
        g.MapPut("{id:guid}", UpdateAsync).RequireAuthorization(Edit);
        g.MapDelete("{id:guid}", TerminateAsync).RequireAuthorization(Delete)
            .WithSummary("Terminates the contract (kept for history); the employer's contracted beds drop accordingly.");

        var e = app.MapGroup("api/employers").WithTags("Workers");
        e.MapPost("", CreateEmployerAsync).RequireAuthorization(Edit).WithIdempotency();
        e.MapPut("{id:guid}", UpdateEmployerAsync).RequireAuthorization(Edit);
        return app;
    }

    private static IQueryable<EmployerContract> Loaded(AppDbContext db) =>
        db.EmployerContracts.AsNoTracking().Include(c => c.Employer).Include(c => c.Buildings).ThenInclude(b => b.Building)
            .Include(c => c.Rooms).ThenInclude(r => r.Room).ThenInclude(r => r.Building)
            .Include(c => c.Rooms).ThenInclude(r => r.Room).ThenInclude(r => r.Beds);

    private static async Task<IResult> ListAsync(Guid? employerId, bool? includeInactive, int? expiringWithinDays, bool? expiringOnly, int? skip, int? take,
        AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var q = Loaded(db);
        if (employerId is { } eid) q = q.Where(c => c.EmployerId == eid);
        if (includeInactive != true) q = q.Where(c => c.IsActive && c.EndDate >= today);
        // expiringOnly=true means "within the configured warning window", the same window as the Expiring state
        // and the dashboard tile, so the office never sees a different number than the badge.
        if (expiringOnly == true && expiringWithinDays is null) expiringWithinDays = (await contracts.SettingsAsync(ct)).ContractExpiryWarningDays;
        if (expiringWithinDays is { } days)
        {
            var limit = today.AddDays(days);
            q = q.Where(c => c.IsActive && c.EndDate >= today && c.EndDate <= limit);
        }

        var pageTake = Math.Clamp(take is null or <= 0 ? 25 : take.Value, 1, 200);
        var pageSkip = Math.Max(0, skip ?? 0);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(c => c.IsActive && c.EndDate >= today ? 0 : 1).ThenBy(c => c.EndDate).ThenBy(c => c.Employer.Name)
            .Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        var dtos = await ToDtosAsync(items, db, contracts, today, ct);
        return Results.Ok(new PagedResult<ContractDto>(dtos, total, pageSkip, pageTake));
    }

    private static async Task<IResult> ExpiringAsync(int? days, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var settings = await contracts.SettingsAsync(ct);
        var limit = today.AddDays(Math.Clamp(days ?? settings.ContractExpiryWarningDays, 0, 3650));
        var items = await Loaded(db).Where(c => c.IsActive && c.EndDate >= today && c.EndDate <= limit)
            .OrderBy(c => c.EndDate).ThenBy(c => c.Employer.Name).ToListAsync(ct);
        var dtos = await ToDtosAsync(items, db, contracts, today, ct);
        var result = new List<ContractDetailDto>();
        for (var i = 0; i < items.Count; i++)
            result.Add(new ContractDetailDto(dtos[i], await HousedWorkersAsync(items[i].EmployerId, db, ct)));
        return Results.Ok(result);
    }

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var c = await Loaded(db).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Results.Problem(title: "Contract not found", statusCode: 404);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var dto = (await ToDtosAsync([c], db, contracts, today, ct))[0];
        return Results.Ok(new ContractDetailDto(dto, await HousedWorkersAsync(c.EmployerId, db, ct)));
    }

    private static async Task<IResult> CreateAsync(SaveContractRequest request, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var c = new EmployerContract { Id = Guid.NewGuid() };
        await ApplyAsync(c, request, db, contracts, ct);
        db.EmployerContracts.Add(c);
        await SaveAndRefreshAsync(c, db, contracts, clock, ct);
        return Results.Created($"/api/contracts/{c.Id}", await ReloadDtoAsync(c.Id, db, contracts, clock, ct));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveContractRequest request, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var c = await db.EmployerContracts.Include(x => x.Buildings).Include(x => x.Rooms).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Results.Problem(title: "Contract not found", statusCode: 404);
        var previousEmployer = c.EmployerId;
        await ApplyAsync(c, request, db, contracts, ct);
        await SaveAndRefreshAsync(c, db, contracts, clock, ct, previousEmployer);
        return Results.Ok(await ReloadDtoAsync(c.Id, db, contracts, clock, ct));
    }

    private static async Task<IResult> TerminateAsync(Guid id, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var c = await db.EmployerContracts.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Results.Problem(title: "Contract not found", statusCode: 404);
        c.IsActive = false;
        await SaveAndRefreshAsync(c, db, contracts, clock, ct);
        return Results.NoContent();
    }

    private static async Task ApplyAsync(EmployerContract c, SaveContractRequest r, AppDbContext db, ContractService contracts, CancellationToken ct)
    {
        var number = r.Number?.Trim() ?? "";
        if (number.Length == 0) throw ApiProblemException.Validation(nameof(r.Number), "Contract number is required.");
        if (number.Length > 50) throw ApiProblemException.Validation(nameof(r.Number), "Contract number must be at most 50 characters.");
        if (r.EndDate < r.StartDate) throw ApiProblemException.Validation(nameof(r.EndDate), "The end date must not be before the start date.");
        if (!Enum.IsDefined(r.Unit)) throw ApiProblemException.Validation(nameof(r.Unit), "The contract is by beds, by a number of rooms or by specific rooms.");
        if (r.Notes is { Length: > 2000 }) throw ApiProblemException.Validation(nameof(r.Notes), "Notes must be at most 2000 characters.");
        if (!await db.Employers.AnyAsync(e => e.Id == r.EmployerId, ct)) throw ApiProblemException.Validation(nameof(r.EmployerId), "Employer not found.");
        if (await db.EmployerContracts.AnyAsync(x => x.Number == number && x.Id != c.Id, ct)) throw ApiProblemException.Conflict("Contract number already in use");

        // What the contract counts. A contract by specific rooms keeps each room for one employer at a time, so the
        // rooms must be free of any other active contract that overlaps the period.
        var roomIds = r.Unit == ContractUnit.SpecificRooms ? (r.RoomIds ?? []).Distinct().ToList() : [];
        var rooms = new List<Room>();
        switch (r.Unit)
        {
            case ContractUnit.Beds:
                if (r.ContractedBeds is < 0 or > 100_000) throw ApiProblemException.Validation(nameof(r.ContractedBeds), "Contracted beds must be between 0 and 100000.");
                break;
            case ContractUnit.Rooms:
                if (r.ContractedRooms is < 1 or > 100_000) throw ApiProblemException.Validation(nameof(r.ContractedRooms), "Contracted rooms must be between 1 and 100000.");
                if (r.BedsPerRoom is null or < 1 or > 50) throw ApiProblemException.Validation(nameof(r.BedsPerRoom), "Beds per room must be between 1 and 50.");
                break;
            case ContractUnit.SpecificRooms:
                if (roomIds.Count == 0) throw ApiProblemException.Validation(nameof(r.RoomIds), "Choose at least one room.");
                rooms = await db.Rooms.Include(x => x.Building).Where(x => roomIds.Contains(x.Id)).ToListAsync(ct);
                if (rooms.Count != roomIds.Count) throw ApiProblemException.Validation(nameof(r.RoomIds), "One or more rooms do not exist.");
                var taken = await contracts.RoomConflictsAsync(roomIds, c.Id, r.StartDate, r.EndDate, ct);
                if (taken.Count > 0)
                {
                    var names = taken.Select(t => { var room = rooms.First(x => x.Id == t.RoomId); return $"{room.Building.Code}/{room.Number} ({t.Contract.Number}, {t.Contract.Employer.Name}, until {t.Contract.EndDate:yyyy-MM-dd})"; });
                    throw ApiProblemException.Conflict("Room already contracted", $"A room is in one contract at a time. Already contracted for part of this period: {string.Join("; ", names)}.");
                }
                break;
        }

        // The allocated buildings stay informational; a contract by specific rooms always lists the rooms' buildings.
        var buildingIds = (r.BuildingIds ?? []).Concat(rooms.Select(x => x.BuildingId)).Distinct().ToList();
        var known = await db.Buildings.Where(b => buildingIds.Contains(b.Id)).Select(b => b.Id).ToListAsync(ct);
        if (known.Count != buildingIds.Count) throw ApiProblemException.Validation(nameof(r.BuildingIds), "One or more buildings do not exist.");

        c.EmployerId = r.EmployerId;
        c.Number = number;
        c.StartDate = r.StartDate;
        c.EndDate = r.EndDate;
        c.Unit = r.Unit;
        c.ContractedBeds = r.Unit == ContractUnit.Beds ? r.ContractedBeds : 0;
        c.ContractedRooms = r.Unit == ContractUnit.Rooms ? r.ContractedRooms : 0;
        c.BedsPerRoom = r.Unit == ContractUnit.Rooms ? r.BedsPerRoom : null;
        c.Notes = string.IsNullOrWhiteSpace(r.Notes) ? null : r.Notes.Trim();
        c.IsActive = r.IsActive;
        c.Rooms.RemoveAll(x => !roomIds.Contains(x.RoomId));
        foreach (var id in roomIds.Where(id => c.Rooms.All(x => x.RoomId != id)))
            c.Rooms.Add(new ContractRoom { ContractId = c.Id, RoomId = id });
        await contracts.RecomputeContractedBedsAsync(c, ct);
        c.Buildings.RemoveAll(b => !buildingIds.Contains(b.BuildingId));
        foreach (var id in buildingIds.Where(id => c.Buildings.All(b => b.BuildingId != id)))
            c.Buildings.Add(new ContractBuilding { ContractId = c.Id, BuildingId = id });
    }

    /// <summary>Saves the contract and refreshes the cached summary of its employer (and the previous one when moved).</summary>
    private static async Task SaveAndRefreshAsync(EmployerContract c, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct, Guid? previousEmployer = null)
    {
        await db.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        foreach (var employerId in new[] { c.EmployerId, previousEmployer ?? c.EmployerId }.Distinct())
        {
            var employer = await db.Employers.FirstAsync(e => e.Id == employerId, ct);
            await contracts.RefreshEmployerSummaryAsync(employer, today, ct);
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task<ContractDto> ReloadDtoAsync(Guid id, AppDbContext db, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var c = await Loaded(db).FirstAsync(x => x.Id == id, ct);
        return (await ToDtosAsync([c], db, contracts, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), ct))[0];
    }

    private static async Task<List<ContractDto>> ToDtosAsync(IReadOnlyList<EmployerContract> items, AppDbContext db, ContractService contracts, DateOnly today, CancellationToken ct)
    {
        var settings = await contracts.SettingsAsync(ct);
        var caps = await contracts.CapacitiesAsync(items.Select(c => c.EmployerId).Distinct().ToList(), today, ct);
        return items.Select(c =>
        {
            var cap = caps[c.EmployerId];
            return new ContractDto(c.Id, c.EmployerId, c.Employer.Code, Names.Of(c.Employer.Name, c.Employer.NameAr), c.Number, c.StartDate, c.EndDate, c.ContractedBeds,
                c.Unit, c.ContractedRooms, c.BedsPerRoom, c.IsActive,
                ContractService.StateOf(c, today, settings.ContractExpiryWarningDays), c.EndDate.DayNumber - today.DayNumber,
                c.Buildings.OrderBy(b => b.Building.Code).Select(b => new LookupDto(b.BuildingId, b.Building.Code, b.Building.Name, b.Building.NameAr)).ToList(),
                c.Rooms.OrderBy(r => r.Room.Building.Code).ThenBy(r => r.Room.Number)
                    .Select(r => new ContractRoomDto(r.RoomId, r.Room.BuildingId, r.Room.Building.Code, r.Room.Number, r.Room.Beds.Count)).ToList(),
                c.Notes, cap.Contracted, cap.Occupied, cap.Reserved, cap.Contracted - cap.Occupied);
        }).ToList();
    }

    /// <summary>The employer's workers who hold a bed or a reservation: the people a contract change or expiry affects.</summary>
    private static async Task<List<WorkerDto>> HousedWorkersAsync(Guid employerId, AppDbContext db, CancellationToken ct)
    {
        var beds = await db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(r => r.Building)
            .Include(b => b.Worker).ThenInclude(w => w!.Employer)
            .Include(b => b.ReservedForWorker).ThenInclude(w => w!.Employer)
            .Where(b => (b.Worker != null && b.Worker.EmployerId == employerId) || (b.ReservedForWorker != null && b.ReservedForWorker.EmployerId == employerId))
            .OrderBy(b => b.Room.Building.Code).ThenBy(b => b.Room.Number).ThenBy(b => b.Code)
            .ToListAsync(ct);
        return beds.Select(b => (b.Worker ?? b.ReservedForWorker)!.ToDto(b, unmask: false)).ToList();
    }

    // ---- Employers --------------------------------------------------------------------------------

    private static async Task<IResult> CreateEmployerAsync(SaveEmployerRequest request, AppDbContext db, CancellationToken ct)
    {
        var (code, name) = Validate(request);
        if (await db.Employers.AnyAsync(e => e.Code == code, ct)) throw ApiProblemException.Conflict("Employer code already in use");
        var employer = new Employer { Id = Guid.NewGuid(), Code = code, Name = name, NameAr = Names.Clean(request.NameAr, nameof(request.NameAr)) };
        AddressValidation.Apply(employer.Address, request.Address);
        db.Employers.Add(employer);
        await SaveEmployerAsync(employer, request, db, ct);
        return Results.Created($"/api/employers/{employer.Id}", await EmployerDtoAsync(employer.Id, db, ct));
    }

    private static async Task<IResult> UpdateEmployerAsync(Guid id, SaveEmployerRequest request, AppDbContext db, CancellationToken ct)
    {
        var employer = await db.Employers.Include(e => e.Contacts).FirstOrDefaultAsync(e => e.Id == id, ct);
        if (employer is null) return Results.Problem(title: "Employer not found", statusCode: 404);
        var (code, name) = Validate(request);
        if (await db.Employers.AnyAsync(e => e.Code == code && e.Id != id, ct)) throw ApiProblemException.Conflict("Employer code already in use");
        employer.Code = code;
        employer.Name = name;
        employer.NameAr = Names.Clean(request.NameAr, nameof(request.NameAr));
        AddressValidation.Apply(employer.Address, request.Address);
        await SaveEmployerAsync(employer, request, db, ct);
        return Results.Ok(await EmployerDtoAsync(employer.Id, db, ct));
    }

    private static async Task<EmployerDto> EmployerDtoAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        return await db.Employers.AsNoTracking().Where(e => e.Id == id).ToEmployerDtos().FirstAsync(ct);
    }

    private static (string Code, string Name) Validate(SaveEmployerRequest r)
    {
        var code = r.Code?.Trim().ToUpperInvariant() ?? "";
        var name = r.Name?.Trim() ?? "";
        if (code.Length is 0 or > 20) throw ApiProblemException.Validation(nameof(r.Code), "Code is required (at most 20 characters).");
        if (name.Length is 0 or > 200) throw ApiProblemException.Validation(nameof(r.Name), "Name is required (at most 200 characters).");
        if (r.ContactName is { Length: > 200 }) throw ApiProblemException.Validation(nameof(r.ContactName), "Contact name must be at most 200 characters.");
        if (r.ContactPhone is { Length: > 30 }) throw ApiProblemException.Validation(nameof(r.ContactPhone), "Contact phone must be at most 30 characters.");
        if (r.ContactEmail is { Length: > 200 } || (!string.IsNullOrWhiteSpace(r.ContactEmail) && !r.ContactEmail.Contains('@')))
            throw ApiProblemException.Validation(nameof(r.ContactEmail), "Contact e-mail must be a valid address of at most 200 characters.");
        return (code, name);
    }

    /// <summary>
    /// Reconciles the contacts when the request carries a list, then keeps the legacy ContactName/Phone/Email columns in
    /// step with the primary contact (or with the request when the employer has no contacts) and saves. A change of
    /// primary is saved in two steps so the filtered unique index never sees two primaries at once.
    /// </summary>
    private static async Task SaveEmployerAsync(Employer e, SaveEmployerRequest r, AppDbContext db, CancellationToken ct)
    {
        var previousPrimary = e.Contacts.FirstOrDefault(c => c.IsPrimary)?.Id;
        var newPrimary = r.Contacts is null ? previousPrimary : ApplyContacts(e, r.Contacts, db);

        if (e.Contacts.Count > 0 && newPrimary is null) newPrimary = e.Contacts[0].Id;   // someone must be primary
        var primaryChanged = newPrimary != previousPrimary;
        foreach (var c in e.Contacts) c.IsPrimary = !primaryChanged && c.Id == newPrimary;   // step one: nobody new is primary yet

        var primary = e.Contacts.FirstOrDefault(c => c.Id == newPrimary);
        if (primary is not null)
        {
            e.ContactName = primary.FullName;
            e.ContactPhone = primary.Mobile ?? primary.Phone;
            e.ContactEmail = primary.Email;
        }
        else
        {
            e.ContactName = string.IsNullOrWhiteSpace(r.ContactName) ? null : r.ContactName.Trim();
            e.ContactPhone = string.IsNullOrWhiteSpace(r.ContactPhone) ? null : r.ContactPhone.Trim();
            e.ContactEmail = string.IsNullOrWhiteSpace(r.ContactEmail) ? null : r.ContactEmail.Trim();
        }
        await db.SaveChangesAsync(ct);

        if (primaryChanged && primary is not null)
        {
            primary.IsPrimary = true;   // step two: the old primary is already cleared in the database
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>Validates the list, updates matched contacts, adds the new ones, removes the rest; returns the id of the primary (the first listed when none is flagged).</summary>
    private static Guid? ApplyContacts(Employer e, IReadOnlyList<SaveEmployerContactRequest> contacts, AppDbContext db)
    {
        if (contacts.Count > 50) throw ApiProblemException.Validation("Contacts", "An employer can have at most 50 contacts.");
        if (contacts.Count(c => c.IsPrimary) > 1) throw ApiProblemException.Validation("Contacts", "Only one contact can be the primary contact.");
        var ids = contacts.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToList();
        if (ids.Distinct().Count() != ids.Count) throw ApiProblemException.Validation("Contacts", "A contact appears twice.");
        if (ids.Any(id => e.Contacts.All(c => c.Id != id))) throw ApiProblemException.Validation("Contacts", "One or more contacts do not belong to this employer.");

        Guid? primaryId = null, firstId = null;
        for (var i = 0; i < contacts.Count; i++)
        {
            var r = contacts[i];
            var field = $"Contacts[{i}]";
            var name = r.FullName?.Trim() ?? "";
            if (name.Length is 0 or > 200) throw ApiProblemException.Validation($"{field}.FullName", "The contact's full name is required (at most 200 characters).");
            var nameAr = string.IsNullOrWhiteSpace(r.FullNameAr) ? null : r.FullNameAr.Trim();
            if (nameAr is { Length: > 200 }) throw ApiProblemException.Validation($"{field}.FullNameAr", "The Arabic name must be at most 200 characters.");
            var title = string.IsNullOrWhiteSpace(r.JobTitle) ? null : r.JobTitle.Trim();
            if (title is { Length: > 100 }) throw ApiProblemException.Validation($"{field}.JobTitle", "The job title must be at most 100 characters.");
            var titleAr = string.IsNullOrWhiteSpace(r.JobTitleAr) ? null : r.JobTitleAr.Trim();
            if (titleAr is { Length: > 100 }) throw ApiProblemException.Validation($"{field}.JobTitleAr", "The Arabic job title must be at most 100 characters.");
            var phone = string.IsNullOrWhiteSpace(r.Phone) ? null : r.Phone.Trim();
            if (phone is { Length: > AddressRules.PhoneMaxLength } || !AddressRules.IsValidPhone(phone))
                throw ApiProblemException.Validation($"{field}.Phone", "Enter a Saudi phone number (01x xxx xxxx or +966 1x xxx xxxx) or an international number starting with +.");
            var mobile = string.IsNullOrWhiteSpace(r.Mobile) ? null : r.Mobile.Trim();
            if (mobile is { Length: > AddressRules.MobileMaxLength } || !AddressRules.IsValidMobile(mobile))
                throw ApiProblemException.Validation($"{field}.Mobile", "Enter a Saudi mobile number (05x xxx xxxx or +966 5x xxx xxxx) or an international number starting with +.");
            var email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim();
            if (email is { Length: > 200 } || (email is not null && !System.Net.Mail.MailAddress.TryCreate(email, out _)))
                throw ApiProblemException.Validation($"{field}.Email", "Enter a valid e-mail address of at most 200 characters.");

            var contact = r.Id is { } id ? e.Contacts.First(c => c.Id == id) : null;
            if (contact is null)
            {
                contact = new EmployerContact { Id = Guid.NewGuid(), EmployerId = e.Id };
                e.Contacts.Add(contact);
                db.EmployerContacts.Add(contact);
            }
            contact.FullName = name;
            contact.FullNameAr = nameAr;
            contact.JobTitle = title;
            contact.JobTitleAr = titleAr;
            contact.Phone = phone;
            contact.Mobile = mobile;
            contact.Email = email;
            AddressValidation.Apply(contact.Address, r.Address ?? AddressDto.Empty, $"{field}.Address");
            if (r.IsPrimary) primaryId = contact.Id;
            firstId ??= contact.Id;
        }

        var keep = contacts.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToHashSet();
        var added = e.Contacts.Where(c => db.Entry(c).State == EntityState.Added).Select(c => c.Id);
        keep.UnionWith(added);
        var removed = e.Contacts.Where(c => !keep.Contains(c.Id)).ToList();
        foreach (var c in removed) { e.Contacts.Remove(c); db.EmployerContacts.Remove(c); }
        return primaryId ?? firstId;   // nobody flagged: the first contact in the list is primary
    }
}
