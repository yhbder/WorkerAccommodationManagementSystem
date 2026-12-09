using System.Data;
using System.Security.Cryptography;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Endpoints;
using Accommodation.Contracts;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.Employers;
using Accommodation.Contracts.Import;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;
using static Accommodation.Api.Infrastructure.Import.ImportTemplates;

namespace Accommodation.Api.Infrastructure.Import;

/// <summary>
/// Loads a migration workbook into the database. Every run, dry or real, applies the rows to a serializable
/// transaction and saves, so the database's own constraints are checked too; a dry run then rolls back and a real
/// run commits only when every row is valid. The result lists each row's fate and reconciles counts per building
/// (per employer for contracts) against what already exists, which is what the trial migration signs off on.
/// </summary>
public sealed class ImportService(AppDbContext db, BuildingScope scope, IHttpContextAccessor accessor, ContractService contracts,
    LookupService lookups, AuditLog audit, TimeProvider clock, ILogger<ImportService> log)
{
    public const int MaxRows = 20_000;
    public const int MaxBytes = 10 * 1024 * 1024;
    private const string MigrationNote = "Migrated from Excel";

    private System.Security.Claims.ClaimsPrincipal User => accessor.HttpContext?.User ?? new();

    public async Task<ImportResult> ImportAsync(ImportDefinition def, byte[] bytes, bool dryRun, CancellationToken ct)
    {
        if (bytes.Length == 0) throw ApiProblemException.Validation("File", "The file is empty.");
        if (bytes.Length > MaxBytes) throw ApiProblemException.Validation("File", $"The file exceeds {MaxBytes / 1024 / 1024} MB.");
        var fileErrors = new List<string>();
        var sheets = Read(def, bytes, fileErrors);
        if (fileErrors.Count > 0) throw ApiProblemException.Validation("File", string.Join(" ", fileErrors));
        var total = sheets.Values.Sum(r => r.Count);
        if (total == 0) throw ApiProblemException.Validation("File", "The workbook has no data rows.");
        if (total > MaxRows) throw ApiProblemException.Validation("File", $"At most {MaxRows} rows per import; split the file.");

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var now = clock.GetUtcNow();
            var run = new Run(def, sheets, now);
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            try
            {
                switch (def.Dataset)
                {
                    case ImportDataset.Structure: await ImportStructureAsync(run, ct); break;
                    case ImportDataset.Employers: await ImportEmployersAsync(run, ct); break;
                    case ImportDataset.Workers: await ImportWorkersAsync(run, ct); break;
                    case ImportDataset.Assets: await ImportAssetsAsync(run, ct); break;
                    case ImportDataset.Maintenance: await ImportMaintenanceAsync(run, ct); break;
                }
                if (run.Errors == 0)
                {
                    try
                    {
                        await db.SaveChangesAsync(ct);
                        if (run.AfterSave is not null) { await run.AfterSave(); await db.SaveChangesAsync(ct); }
                    }
                    catch (DbUpdateException ex)
                    {
                        log.LogWarning(ex, "Import of {Dataset} rejected by the database", def.Dataset);
                        run.Add(def.Sheets[0].Name, 0, "(file)", ImportRowStatus.Error, $"The database rejected the import: {ex.InnerException?.Message ?? ex.Message}");
                    }
                }
                var committed = false;
                if (run.Errors == 0 && !dryRun)
                {
                    await audit.RecordAsync(AuditLog.DataImported, null,
                        new { dataset = def.Dataset.ToString(), rows = total, created = run.Created, updated = run.Updated, linked = run.Linked, skipped = run.Skipped },
                        entityType: "Import", entityId: def.Dataset.ToString(), ct: ct);
                    await tx.CommitAsync(ct);
                    committed = true;
                }
                else await tx.RollbackAsync(ct);
                return run.ToResult(dryRun, committed);
            }
            finally { db.ChangeTracker.Clear(); }
        });
    }

    // ---- Shared bookkeeping ----------------------------------------------------------------------

    private sealed class Run(ImportDefinition def, Dictionary<string, List<Row>> sheets, DateTimeOffset now)
    {
        public DateTimeOffset Now => now;
        public DateOnly Today => DateOnly.FromDateTime(now.UtcDateTime);
        public IReadOnlyList<Row> Rows(string sheet) => sheets[sheet];
        public List<ImportRowResult> Results { get; } = [];
        public Dictionary<string, Group> Groups { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Func<Task>? AfterSave { get; set; }
        public int Created, Updated, Linked, Skipped, Errors;

        public sealed class Group(string code, string? name)
        {
            public string Code => code;
            public string? Name { get; set; } = name;
            public int InFile, Created, Updated, Linked, Skipped, Errors, ExistingBefore, Added;
        }

        public Group GroupFor(string code, string? name = null)
        {
            if (!Groups.TryGetValue(code, out var g)) Groups[code] = g = new Group(code, name);
            g.Name ??= name;
            return g;
        }

        /// <summary>Records a row's fate; addsUnit says whether the row adds one to the group's unit count (a bed, a housed worker…).</summary>
        public void Add(string sheet, int row, string key, ImportRowStatus status, string? message, Group? group = null, bool addsUnit = false)
        {
            Results.Add(new ImportRowResult(sheet, row, key, status, message));
            switch (status)
            {
                case ImportRowStatus.Created: Created++; if (group is not null) group.Created++; break;
                case ImportRowStatus.Updated: Updated++; if (group is not null) group.Updated++; break;
                case ImportRowStatus.Linked: Linked++; if (group is not null) group.Linked++; break;
                case ImportRowStatus.Skipped: Skipped++; if (group is not null) group.Skipped++; break;
                case ImportRowStatus.Error: Errors++; if (group is not null) group.Errors++; break;
            }
            if (group is null) return;
            group.InFile++;
            if (addsUnit && status != ImportRowStatus.Error) group.Added++;
        }

        public void Error(Row r, string key, List<string> errors, Group? group = null) => Add(r.Sheet, r.Number, key, ImportRowStatus.Error, string.Join(" ", errors), group);

        public ImportResult ToResult(bool dryRun, bool committed) => new(def.Dataset, dryRun, committed, def.GroupLabel, def.UnitLabel,
            Results.Count(r => r.Row > 0), Created, Updated, Linked, Skipped, Errors,
            Results.OrderBy(r => r.Status == ImportRowStatus.Error ? 0 : 1).ThenBy(r => r.Sheet).ThenBy(r => r.Row).ToList(),
            Groups.Values.OrderBy(g => g.Code).Select(g => new ImportGroupCount(g.Code, g.Name, g.InFile, g.Created, g.Updated, g.Linked, g.Skipped, g.Errors,
                g.ExistingBefore, g.ExistingBefore + g.Added)).ToList());
    }

    private static bool Set<T>(ref T field, T value, ref bool changed)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; changed = true; return true;
    }

    private static string Key(params string?[] parts) => string.Join(" / ", parts.Where(p => !string.IsNullOrEmpty(p)));

    private static bool Is(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>"Beds", "Rooms" or "Specific rooms" (spaces and case ignored).</summary>
    private static bool TryParseUnit(string text, out ContractUnit unit)
    {
        switch (text.Replace(" ", "").ToLowerInvariant())
        {
            case "beds": case "bed": unit = ContractUnit.Beds; return true;
            case "rooms": case "room": case "roomcount": unit = ContractUnit.Rooms; return true;
            case "specificrooms": case "specificroom": case "namedrooms": unit = ContractUnit.SpecificRooms; return true;
            default: unit = ContractUnit.Beds; return false;
        }
    }

    // ---- Structure -------------------------------------------------------------------------------

    private async Task ImportStructureAsync(Run run, CancellationToken ct)
    {
        var rows = run.Rows("Structure");
        var roomTypes = await lookups.SetAsync(LookupKind.RoomType, ct);
        var buildingCodes = rows.Select(r => r.Text("Building code")).Where(c => c is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var sites = await db.Sites.ToListAsync(ct);
        var buildings = await db.Buildings.Include(b => b.Floors).Include(b => b.Rooms).ThenInclude(r => r.Beds)
            .Where(b => buildingCodes.Contains(b.Code)).ToListAsync(ct);
        foreach (var b in buildings) run.GroupFor(b.Code, b.Name).ExistingBefore = b.Rooms.Sum(r => r.Beds.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var createdRooms = new List<Room>();

        foreach (var r in rows)
        {
            var errors = new List<string>();
            var siteCode = r.Required("Site code", errors); r.Max("Site code", 20, errors);
            var siteName = r.Max("Site name", 200, errors);
            var siteNameAr = r.Max("Site name (Arabic)", 200, errors);
            var city = r.Max("City", 100, errors);
            var buildingCode = r.Required("Building code", errors); r.Max("Building code", 20, errors);
            var buildingName = r.Max("Building name", 200, errors);
            var buildingNameAr = r.Max("Building name (Arabic)", 200, errors);
            var floorNumber = r.Int("Floor number", errors);
            var floorName = r.Max("Floor name", 100, errors);
            var floorNameAr = r.Max("Floor name (Arabic)", 100, errors);
            var roomNumber = r.Required("Room number", errors); r.Max("Room number", 20, errors);
            var roomType = r.Lookup(roomTypes, "Room type", errors) ?? RoomType.Standard;
            var capacity = r.Int("Capacity", errors);
            var bedCode = r.Required("Bed code", errors); r.Max("Bed code", 10, errors);
            var bedStatus = r.Enum("Bed status", errors, BedStatus.Available, BedStatus.UnderMaintenance, BedStatus.OutOfService) ?? BedStatus.Available;
            if (floorNumber is null && r.Text("Floor number") is null) errors.Add("Floor number is required.");
            if (capacity is < 1 or > 50) errors.Add("Capacity must be between 1 and 50.");
            var key = Key(buildingCode, roomNumber, bedCode);
            var group = buildingCode.Length > 0 ? run.GroupFor(buildingCode, buildingName) : null;
            if (!seen.Add(key) && errors.Count == 0) errors.Add("This bed appears twice in the file.");
            if (errors.Count > 0) { run.Error(r, key, errors, group); continue; }

            var building = buildings.FirstOrDefault(b => Is(b.Code, buildingCode));
            if (building is null && !scope.All) { run.Error(r, key, ["Only a user with access to every building can create buildings."], group); continue; }
            if (building is not null && !scope.Allows(building.Code)) { run.Error(r, key, [$"Building {building.Code} is outside your scope."], group); continue; }

            var changed = false;
            var site = sites.FirstOrDefault(s => Is(s.Code, siteCode));
            if (site is null)
            {
                if (siteName is null) { run.Error(r, key, [$"Site {siteCode} is new, so Site name is required."], group); continue; }
                site = new Site { Id = Guid.NewGuid(), Code = siteCode, Name = siteName, NameAr = siteNameAr, City = city };
                sites.Add(site); db.Sites.Add(site); changed = true;
            }
            else if (siteNameAr is not null && site.NameAr != siteNameAr) { site.NameAr = siteNameAr; changed = true; }
            if (building is null)
            {
                if (buildingName is null) { run.Error(r, key, [$"Building {buildingCode} is new, so Building name is required."], group); continue; }
                building = new Building { Id = Guid.NewGuid(), SiteId = site.Id, Site = site, Code = buildingCode, Name = buildingName, NameAr = buildingNameAr, IsActive = true };
                buildings.Add(building); db.Buildings.Add(building); changed = true;
                group!.Name = building.Name;
            }
            else if (buildingName is not null) { var n = building.Name; if (Set(ref n, buildingName, ref changed)) building.Name = n; }
            if (buildingNameAr is not null && building.NameAr != buildingNameAr) { building.NameAr = buildingNameAr; changed = true; }

            var floor = building.Floors.FirstOrDefault(f => f.Number == floorNumber!.Value);
            if (floor is null)
            {
                floor = new Floor { Id = Guid.NewGuid(), BuildingId = building.Id, Building = building, Number = floorNumber!.Value, Name = floorName ?? $"Floor {floorNumber}", NameAr = floorNameAr };
                building.Floors.Add(floor); db.Floors.Add(floor); changed = true;
            }
            else if (floorName is not null) { var n = floor.Name; if (Set(ref n, floorName, ref changed)) floor.Name = n; }
            if (floorNameAr is not null && floor.NameAr != floorNameAr) { floor.NameAr = floorNameAr; changed = true; }

            var room = building.Rooms.FirstOrDefault(x => Is(x.Number, roomNumber));
            if (room is null)
            {
                room = new Room
                {
                    Id = Guid.NewGuid(), FloorId = floor.Id, Floor = floor, BuildingId = building.Id, Building = building, Number = roomNumber,
                    Type = roomType, Capacity = capacity ?? 0, QrToken = $"{building.Code}-{roomNumber}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4))}"
                };
                building.Rooms.Add(room); floor.Rooms.Add(room); db.Rooms.Add(room); createdRooms.Add(room); changed = true;
            }
            else
            {
                if (room.FloorId != floor.Id)
                {
                    var current = building.Floors.FirstOrDefault(f => f.Id == room.FloorId)?.Number;
                    run.Error(r, key, [$"Room {roomNumber} already exists on floor {current}; the file puts it on floor {floorNumber}."], group);
                    continue;
                }
                if (r.Text("Room type") is not null && room.Type != roomType) { room.Type = roomType; changed = true; }
                if (capacity is { } cap && room.Capacity != cap) { room.Capacity = cap; changed = true; }
            }

            var bed = room.Beds.FirstOrDefault(b => Is(b.Code, bedCode));
            if (bed is null)
            {
                bed = new Bed { Id = Guid.NewGuid(), RoomId = room.Id, Room = room, Code = bedCode, Status = bedStatus, StatusChangedAt = run.Now };
                room.Beds.Add(bed); db.Beds.Add(bed);
                run.Add(r.Sheet, r.Number, key, ImportRowStatus.Created, null, group, addsUnit: true);
                continue;
            }
            string? note = null;
            if (bed.Status is BedStatus.Occupied or BedStatus.Reserved) note = $"Bed is {bed.Status}; its state is kept.";
            else if (r.Text("Bed status") is not null && bed.Status != bedStatus) { bed.Status = bedStatus; bed.StatusChangedAt = run.Now; changed = true; }
            run.Add(r.Sheet, r.Number, key, changed ? ImportRowStatus.Updated : ImportRowStatus.Skipped, note ?? (changed ? null : "Already exists unchanged."), group);
        }
        foreach (var room in createdRooms.Where(x => x.Capacity == 0)) room.Capacity = Math.Max(1, room.Beds.Count);
    }

    // ---- Employers and contracts -----------------------------------------------------------------

    private async Task ImportEmployersAsync(Run run, CancellationToken ct)
    {
        var employers = await db.Employers.ToListAsync(ct);
        var allContracts = await db.EmployerContracts.Include(c => c.Buildings).Include(c => c.Rooms).ToListAsync(ct);
        var buildings = await db.Buildings.AsNoTracking().ToDictionaryAsync(b => b.Code, b => b.Id, StringComparer.OrdinalIgnoreCase, ct);
        foreach (var e in employers) run.GroupFor(e.Code, e.Name).ExistingBefore = allContracts.Count(c => c.EmployerId == e.Id);
        var touched = new HashSet<Guid>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in run.Rows("Employers"))
        {
            var errors = new List<string>();
            var code = r.Required("Employer code", errors); r.Max("Employer code", 20, errors);
            var name = r.Required("Employer name", errors); r.Max("Employer name", 200, errors);
            var nameAr = r.Max("Employer name (Arabic)", 200, errors);
            if (!seen.Add(code) && errors.Count == 0) errors.Add("This employer appears twice in the file.");
            var group = code.Length > 0 ? run.GroupFor(code, name) : null;
            if (errors.Count > 0) { run.Error(r, code, errors, group); continue; }

            var employer = employers.FirstOrDefault(e => Is(e.Code, code));
            if (employer is null)
            {
                employer = new Employer { Id = Guid.NewGuid(), Code = code, Name = name, NameAr = nameAr };
                employers.Add(employer); db.Employers.Add(employer);
                run.Add(r.Sheet, r.Number, code, ImportRowStatus.Created, null, group);
                continue;
            }
            var changed = employer.Name != name;
            employer.Name = name;
            if (nameAr is not null && employer.NameAr != nameAr) { employer.NameAr = nameAr; changed = true; }
            group!.Name = name;
            run.Add(r.Sheet, r.Number, code, changed ? ImportRowStatus.Updated : ImportRowStatus.Skipped, changed ? null : "Already exists unchanged.", group);
        }

        seen.Clear();
        // Rooms named by "building code/room number" for contracts by specific rooms; a room claimed by one row of
        // this file is not free for a later row either.
        Dictionary<string, Room>? roomsByRef = null;
        var claimed = new Dictionary<Guid, string>();
        foreach (var r in run.Rows("Contracts"))
        {
            var errors = new List<string>();
            var code = r.Required("Employer code", errors);
            var number = r.Required("Contract number", errors); r.Max("Contract number", 50, errors);
            var start = r.Date("Start date", errors);
            var end = r.Date("End date", errors);
            var unit = ContractUnit.Beds;
            if (r.Text("Unit") is { } unitText && !TryParseUnit(unitText, out unit)) errors.Add("Unit must be Beds, Rooms or Specific rooms.");
            var beds = r.Int("Contracted beds", errors);
            var roomCount = r.Int("Contracted rooms", errors);
            var bedsPerRoom = r.Int("Beds per room", errors);
            var roomRefs = (r.Text("Rooms") ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var buildingCodes = (r.Text("Buildings") ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var active = r.Bool("Active", errors) ?? true;
            var notes = r.Max("Notes", 2000, errors);
            if (start is null && r.Text("Start date") is null) errors.Add("Start date is required.");
            if (end is null && r.Text("End date") is null) errors.Add("End date is required.");
            if (start is not null && end is not null && end < start) errors.Add("The end date must not be before the start date.");
            var rooms = new List<Room>();
            switch (unit)
            {
                case ContractUnit.Beds:
                    if (beds is null && r.Text("Contracted beds") is null) errors.Add("Contracted beds is required.");
                    if (beds is < 0 or > 100_000) errors.Add("Contracted beds must be between 0 and 100000.");
                    break;
                case ContractUnit.Rooms:
                    if (roomCount is null or < 1 or > 100_000) errors.Add("Contracted rooms must be between 1 and 100000 for a contract by rooms.");
                    if (bedsPerRoom is null or < 1 or > 50) errors.Add("Beds per room must be between 1 and 50 for a contract by rooms.");
                    break;
                case ContractUnit.SpecificRooms:
                    if (roomRefs.Length == 0) errors.Add("Rooms is required for a contract by specific rooms (building code/room number, comma separated).");
                    roomsByRef ??= (await db.Rooms.Include(x => x.Building).ToListAsync(ct)).ToDictionary(x => $"{x.Building.Code}/{x.Number}", StringComparer.OrdinalIgnoreCase);
                    foreach (var reference in roomRefs)
                    {
                        if (!roomsByRef.TryGetValue(reference.Replace(" ", ""), out var room)) { errors.Add($"Unknown room {reference} (expected building code/room number, e.g. B1/101)."); continue; }
                        if (rooms.Any(x => x.Id == room.Id)) continue;
                        if (claimed.TryGetValue(room.Id, out var byRow) && !Is(byRow, number)) errors.Add($"Room {reference} is already listed by contract {byRow} in this file.");
                        rooms.Add(room);
                    }
                    if (errors.Count == 0 && start is not null && end is not null)
                    {
                        var existingId = allContracts.FirstOrDefault(c => Is(c.Number, number))?.Id ?? Guid.Empty;
                        foreach (var (roomId, other) in await contracts.RoomConflictsAsync(rooms.Select(x => x.Id).ToList(), existingId, start.Value, end.Value, ct))
                        {
                            var room = rooms.First(x => x.Id == roomId);
                            errors.Add($"Room {room.Building.Code}/{room.Number} is already contracted to {other.Employer.Name} under {other.Number} until {other.EndDate:yyyy-MM-dd}.");
                        }
                    }
                    break;
            }
            var unknown = buildingCodes.Where(b => !buildings.ContainsKey(b)).ToList();
            if (unknown.Count > 0) errors.Add($"Unknown building code(s): {string.Join(", ", unknown)}.");
            if (!seen.Add(number) && errors.Count == 0) errors.Add("This contract number appears twice in the file.");
            var employer = employers.FirstOrDefault(e => Is(e.Code, code));
            if (employer is null && code.Length > 0) errors.Add($"Employer {code} does not exist (add it to the Employers sheet).");
            var group = employer is null ? (code.Length > 0 ? run.GroupFor(code) : null) : run.GroupFor(employer.Code, employer.Name);
            if (errors.Count > 0) { run.Error(r, number, errors, group); continue; }
            foreach (var room in rooms) claimed[room.Id] = number;

            touched.Add(employer!.Id);
            var contract = allContracts.FirstOrDefault(c => Is(c.Number, number));
            var ids = buildingCodes.Select(b => buildings[b]).Concat(rooms.Select(x => x.BuildingId)).Distinct().ToList();
            var roomIds = rooms.Select(x => x.Id).ToList();
            if (contract is null)
            {
                contract = new EmployerContract
                {
                    Id = Guid.NewGuid(), EmployerId = employer.Id, Employer = employer, Number = number, StartDate = start!.Value, EndDate = end!.Value, IsActive = active, Notes = notes,
                    Unit = unit, ContractedBeds = unit == ContractUnit.Beds ? beds!.Value : 0, ContractedRooms = unit == ContractUnit.Rooms ? roomCount!.Value : 0, BedsPerRoom = unit == ContractUnit.Rooms ? bedsPerRoom : null
                };
                foreach (var id in ids) contract.Buildings.Add(new ContractBuilding { ContractId = contract.Id, BuildingId = id });
                foreach (var id in roomIds) contract.Rooms.Add(new ContractRoom { ContractId = contract.Id, RoomId = id });
                await contracts.RecomputeContractedBedsAsync(contract, ct);
                allContracts.Add(contract); db.EmployerContracts.Add(contract);
                run.Add(r.Sheet, r.Number, number, ImportRowStatus.Created, null, group, addsUnit: true);
                continue;
            }
            var changed = false;
            if (contract.EmployerId != employer.Id) { touched.Add(contract.EmployerId); contract.EmployerId = employer.Id; contract.Employer = employer; changed = true; }
            if (contract.StartDate != start!.Value) { contract.StartDate = start.Value; changed = true; }
            if (contract.EndDate != end!.Value) { contract.EndDate = end.Value; changed = true; }
            if (contract.Unit != unit) { contract.Unit = unit; changed = true; }
            if (unit == ContractUnit.Beds && contract.ContractedBeds != beds!.Value) { contract.ContractedBeds = beds.Value; changed = true; }
            if (unit == ContractUnit.Rooms && (contract.ContractedRooms != roomCount!.Value || contract.BedsPerRoom != bedsPerRoom)) { contract.ContractedRooms = roomCount.Value; contract.BedsPerRoom = bedsPerRoom; changed = true; }
            if (!contract.Rooms.Select(x => x.RoomId).OrderBy(x => x).SequenceEqual(roomIds.OrderBy(x => x)))
            {
                contract.Rooms.RemoveAll(x => !roomIds.Contains(x.RoomId));
                foreach (var id in roomIds.Where(id => contract.Rooms.All(x => x.RoomId != id))) contract.Rooms.Add(new ContractRoom { ContractId = contract.Id, RoomId = id });
                changed = true;
            }
            if (unit != ContractUnit.Beds) { var before = contract.ContractedBeds; await contracts.RecomputeContractedBedsAsync(contract, ct); changed |= before != contract.ContractedBeds; }
            if (contract.IsActive != active) { contract.IsActive = active; changed = true; }
            if (notes is not null && contract.Notes != notes) { contract.Notes = notes; changed = true; }
            if (r.Text("Buildings") is not null && !contract.Buildings.Select(b => b.BuildingId).OrderBy(x => x).SequenceEqual(ids.OrderBy(x => x)))
            {
                contract.Buildings.RemoveAll(b => !ids.Contains(b.BuildingId));
                foreach (var id in ids.Where(id => contract.Buildings.All(b => b.BuildingId != id))) contract.Buildings.Add(new ContractBuilding { ContractId = contract.Id, BuildingId = id });
                changed = true;
            }
            run.Add(r.Sheet, r.Number, number, changed ? ImportRowStatus.Updated : ImportRowStatus.Skipped, changed ? null : "Already exists unchanged.", group);
        }

        // The employer rows cache their contracts in force; recompute from the saved contracts before committing.
        run.AfterSave = async () =>
        {
            foreach (var e in employers.Where(e => touched.Contains(e.Id))) await contracts.RefreshEmployerSummaryAsync(e, run.Today, ct);
        };
    }

    // ---- Workers ---------------------------------------------------------------------------------

    private async Task ImportWorkersAsync(Run run, CancellationToken ct)
    {
        var rows = run.Rows("Workers");
        var nationalities = await lookups.SetAsync(LookupKind.Nationality, ct);
        var workerCategories = await lookups.SetAsync(LookupKind.WorkerCategory, ct);
        var employers = await db.Employers.AsNoTracking().ToDictionaryAsync(e => e.Code, e => e, StringComparer.OrdinalIgnoreCase, ct);
        var employeeNumbers = rows.Select(r => r.Text("Employee number")).Where(n => n is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var nationalIds = rows.Select(r => r.Text("National ID")).Where(n => n is not null).Distinct().ToList();
        var existing = await db.Workers.Where(w => employeeNumbers.Contains(w.EmployeeNumber)).ToListAsync(ct);
        var idOwners = (await db.Workers.AsNoTracking().Where(w => nationalIds.Contains(w.NationalId))
            .Select(w => new { w.EmployeeNumber, w.NationalId }).ToListAsync(ct))
            .ToDictionary(w => w.NationalId, w => w.EmployeeNumber);
        var buildingCodes = rows.Select(r => r.Text("Building code")).Where(c => c is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var buildings = await db.Buildings.Include(b => b.Rooms).ThenInclude(r => r.Beds).ThenInclude(b => b.Worker)
            .Include(b => b.Rooms).ThenInclude(r => r.Beds).ThenInclude(b => b.ReservedForWorker)
            .Where(b => buildingCodes.Contains(b.Code)).ToListAsync(ct);
        var existingIds = existing.Select(w => w.Id).ToList();
        var currentBeds = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).Where(b => b.WorkerId != null && existingIds.Contains(b.WorkerId!.Value))
            .ToDictionaryAsync(b => b.WorkerId!.Value, b => b, ct);
        foreach (var b in buildings) run.GroupFor(b.Code, b.Name).ExistingBefore = b.Rooms.Sum(r => r.Beds.Count(x => x.WorkerId != null));
        Run.Group? noBed = null;

        var capacity = new Dictionary<Guid, (ContractService.Capacity Cap, int Pending)>();
        var movementNumbers = await NextNumbersAsync("MV", db.Movements.Select(m => m.Number), rows.Count(r => r.Text("Building code") is not null), run.Now, ct);
        var seenNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenIds = new HashSet<string>();

        foreach (var r in rows)
        {
            var errors = new List<string>();
            var number = r.Required("Employee number", errors); r.Max("Employee number", 30, errors);
            var name = r.Required("Full name", errors); r.Max("Full name", 200, errors);
            var nameAr = r.Max("Full name (Arabic)", 200, errors);
            var employerCode = r.Required("Employer code", errors);
            var nationality = r.Lookup(nationalities, "Nationality", errors);
            var nationalId = r.Required("National ID", errors); r.Max("National ID", 30, errors);
            var phone = r.Max("Phone", 30, errors);
            var expectedOut = r.Date("Expected check-out", errors);
            var idExpiry = r.Date("National ID expiry", errors);
            var category = r.Lookup(workerCategories, "Category", errors);
            var shift = r.Enum<WorkShift>("Shift", errors);
            var buildingCode = r.Text("Building code");
            var roomNumber = r.Text("Room number");
            var bedCode = r.Text("Bed code");
            if (nationalId.Length is > 0 and < 5) errors.Add("National ID must be at least 5 characters.");
            if (!seenNumbers.Add(number) && number.Length > 0) errors.Add("This employee number appears twice in the file.");
            if (!seenIds.Add(nationalId) && nationalId.Length > 0) errors.Add("This national ID appears twice in the file.");
            else if (idOwners.TryGetValue(nationalId, out var ownerNumber) && !Is(ownerNumber, number))
                errors.Add($"National ID already belongs to employee {ownerNumber}.");
            if (!employers.TryGetValue(employerCode, out var employer) && employerCode.Length > 0) errors.Add($"Employer {employerCode} does not exist.");
            var hasBed = buildingCode is not null || roomNumber is not null || bedCode is not null;
            if (hasBed && (buildingCode is null || roomNumber is null || bedCode is null)) errors.Add("Building code, Room number and Bed code must all be filled to record a bed.");
            var group = buildingCode is null ? (noBed ??= run.GroupFor("—", "No bed in file")) : run.GroupFor(buildingCode);
            if (errors.Count > 0) { run.Error(r, number, errors, group); continue; }

            Bed? bed = null;
            if (hasBed)
            {
                var building = buildings.FirstOrDefault(b => Is(b.Code, buildingCode));
                if (building is null) { run.Error(r, number, [$"Building {buildingCode} does not exist."], group); continue; }
                group.Name ??= building.Name;
                if (!scope.Allows(building.Code)) { run.Error(r, number, [$"Building {building.Code} is outside your scope."], group); continue; }
                var room = building.Rooms.FirstOrDefault(x => Is(x.Number, roomNumber));
                bed = room?.Beds.FirstOrDefault(b => Is(b.Code, bedCode));
                if (bed is null) { run.Error(r, number, [$"Bed {Key(buildingCode, roomNumber, bedCode)} does not exist."], group); continue; }
                bed.Room = room!; room!.Building = building;
            }

            var worker = existing.FirstOrDefault(w => Is(w.EmployeeNumber, number));
            var isNew = worker is null;
            var current = worker is null ? null : currentBeds.GetValueOrDefault(worker.Id);
            string? note = null;
            var housed = false;
            Action? house = null;

            if (bed is not null)
            {
                if (current is not null && current.Id != bed.Id) note = $"Already occupies {MovementService.Location(current)}; the bed in the file was not applied (use a transfer).";
                else if (current is not null) note = "Already occupies this bed.";
                else
                {
                    string? blocked = null;
                    if (bed.WorkerId is not null || bed.Status == BedStatus.Occupied) blocked = $"Bed {MovementService.Location(bed)} is occupied by {bed.Worker?.FullName ?? "another worker"}.";
                    else if (bed.Status is BedStatus.UnderMaintenance or BedStatus.OutOfService) blocked = $"Bed {MovementService.Location(bed)} is {bed.Status}.";
                    else if (bed.Status == BedStatus.Reserved && bed.ReservedForWorkerId is not null && worker is not null && bed.ReservedForWorkerId != worker.Id)
                        blocked = $"Bed {MovementService.Location(bed)} is reserved for {bed.ReservedForWorker?.FullName ?? "another worker"}.";
                    else if (bed.Status == BedStatus.Reserved && bed.ReservedForWorkerId is not null && worker is null)
                        blocked = $"Bed {MovementService.Location(bed)} is reserved for {bed.ReservedForWorker?.FullName ?? "another worker"}.";
                    if (blocked is null)
                    {
                        // Contract limit: the row takes one of the employer's contracted beds, like a check-in would.
                        var consumesReservation = worker is not null && bed.ReservedForWorkerId == worker.Id;
                        if (!capacity.TryGetValue(employer!.Id, out var c)) capacity[employer.Id] = c = (await contracts.CapacityAsync(employer.Id, run.Today, ct), 0);
                        if (!consumesReservation && c.Cap.Free - c.Pending <= 0)
                            blocked = $"{employer.Name} has {c.Cap.Contracted} contracted bed(s) in force, {c.Cap.Occupied} occupied and {c.Cap.Reserved} reserved: no bed left for this row. Import or extend the employer's contract first.";
                        else if (!consumesReservation) capacity[employer.Id] = (c.Cap, c.Pending + 1);
                    }
                    if (blocked is not null) { run.Error(r, number, [blocked], group); continue; }
                    housed = true;
                    var target = bed;
                    house = () =>
                    {
                        target.Status = BedStatus.Occupied; target.WorkerId = worker!.Id; target.Worker = worker; target.ReservedForWorkerId = null; target.ReservedForWorker = null; target.ReservedUntil = null; target.StatusChangedAt = run.Now;
                        worker.CheckedInAt = run.Now;
                        currentBeds[worker.Id] = target;
                        db.Movements.Add(new Movement
                        {
                            Id = Guid.NewGuid(), Number = movementNumbers(), Type = MovementType.CheckIn, Status = MovementStatus.Executed, WorkerId = worker.Id, Worker = worker,
                            ToBedId = target.Id, ToLocation = MovementService.Location(target), Reason = MigrationNote, RequiresApproval = false,
                            RequestedByUserId = User.UserId(), RequestedByName = User.DisplayName(), RequestedAt = run.Now,
                            ExecutedAt = run.Now, ExecutedByUserId = User.UserId(), ExecutedByName = User.DisplayName()
                        });
                    };
                }
            }

            if (worker is null)
            {
                worker = new Worker { Id = Guid.NewGuid(), EmployerId = employer!.Id, EmployeeNumber = number, FullName = name, FullNameAr = nameAr, Nationality = nationality, NationalId = nationalId, Phone = phone, ExpectedCheckOut = expectedOut, NationalIdExpiry = idExpiry, Category = category, Shift = shift, IsActive = true };
                existing.Add(worker); db.Workers.Add(worker);
                idOwners[nationalId] = number;
            }
            else
            {
                worker.EmployerId = employer!.Id;
                worker.FullName = name; worker.NationalId = nationalId; worker.IsActive = true;
                if (nameAr is not null) worker.FullNameAr = nameAr;
                if (nationality is not null) worker.Nationality = nationality;
                if (phone is not null) worker.Phone = phone;
                if (expectedOut is not null) worker.ExpectedCheckOut = expectedOut;
                if (idExpiry is not null) worker.NationalIdExpiry = idExpiry;
                if (category is not null) worker.Category = category;
                if (shift is not null) worker.Shift = shift;
            }
            house?.Invoke();
            run.Add(r.Sheet, r.Number, number, isNew ? ImportRowStatus.Created : ImportRowStatus.Linked, note ?? (isNew ? null : "Existing worker; master data refreshed."), group, addsUnit: housed);
        }
    }

    // ---- Assets ----------------------------------------------------------------------------------

    private async Task ImportAssetsAsync(Run run, CancellationToken ct)
    {
        var rows = run.Rows("Assets");
        var manufacturers = await lookups.SetAsync(LookupKind.AssetManufacturer, ct);
        var models = await lookups.SetAsync(LookupKind.AssetModel, ct);
        var tags = rows.Select(r => r.Text("Tag")).Where(t => t is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var buildingCodes = rows.Select(r => r.Text("Building code")).Where(c => c is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var buildings = await db.Buildings.AsNoTracking().Include(b => b.Rooms).ThenInclude(r => r.Beds).Where(b => buildingCodes.Contains(b.Code)).ToListAsync(ct);
        var assets = await db.Assets.Where(a => tags.Contains(a.Tag)).ToListAsync(ct);
        var counts = await db.Assets.Where(a => buildingCodes.Contains(a.Building.Code)).GroupBy(a => a.Building.Code).Select(g => new { Code = g.Key, Count = g.Count() }).ToListAsync(ct);
        foreach (var b in buildings) run.GroupFor(b.Code, b.Name).ExistingBefore = counts.FirstOrDefault(c => c.Code == b.Code)?.Count ?? 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in rows)
        {
            var errors = new List<string>();
            var tag = r.Required("Tag", errors); r.Max("Tag", 50, errors);
            var name = r.Required("Name", errors); r.Max("Name", 200, errors);
            var nameAr = r.Max("Name (Arabic)", 200, errors);
            var category = r.Enum<AssetCategory>("Category", errors);
            var status = r.Enum<AssetStatus>("Status", errors) ?? AssetStatus.InService;
            var buildingCode = r.Required("Building code", errors);
            var roomNumber = r.Text("Room number");
            var bedCode = r.Text("Bed code");
            var serial = r.Max("Serial number", 100, errors);
            var manufacturer = r.Lookup(manufacturers, "Manufacturer", errors);
            var model = r.Lookup(models, "Model", errors, parentCode: manufacturer);
            if (model is not null && manufacturer is null) errors.Add("Model needs a manufacturer.");
            var purchaseDate = r.Date("Purchase date", errors);
            var cost = r.Decimal("Purchase cost", errors);
            var warrantyEnd = r.Date("Warranty end", errors);
            var notes = r.Max("Notes", 2000, errors);
            if (category is null && r.Text("Category") is null) errors.Add("Category is required.");
            if (cost is < 0) errors.Add("Purchase cost cannot be negative.");
            if (purchaseDate is not null && warrantyEnd is not null && warrantyEnd < purchaseDate) errors.Add("The warranty cannot end before the purchase date.");
            if (!seen.Add(tag) && tag.Length > 0) errors.Add("This tag appears twice in the file.");
            var group = buildingCode.Length > 0 ? run.GroupFor(buildingCode) : null;
            var building = buildings.FirstOrDefault(b => Is(b.Code, buildingCode));
            if (building is null && buildingCode.Length > 0) errors.Add($"Building {buildingCode} does not exist.");
            else if (building is not null && !scope.Allows(building.Code)) errors.Add($"Building {building.Code} is outside your scope.");
            Room? room = null; Bed? bed = null;
            if (building is not null && roomNumber is not null)
            {
                room = building.Rooms.FirstOrDefault(x => Is(x.Number, roomNumber));
                if (room is null) errors.Add($"Room {roomNumber} does not exist in {building.Code}.");
            }
            if (building is not null && bedCode is not null)
            {
                if (room is null) errors.Add("Room number is required when a bed code is given.");
                else { bed = room.Beds.FirstOrDefault(b => Is(b.Code, bedCode)); if (bed is null) errors.Add($"Bed {bedCode} does not exist in room {roomNumber}."); }
            }
            if (errors.Count > 0) { run.Error(r, tag, errors, group); continue; }
            group!.Name ??= building!.Name;

            var asset = assets.FirstOrDefault(a => Is(a.Tag, tag));
            if (asset is null)
            {
                asset = new Asset
                {
                    Id = Guid.NewGuid(), Tag = tag, Name = name, NameAr = nameAr, Category = category!.Value, Status = status, BuildingId = building!.Id, RoomId = room?.Id, BedId = bed?.Id,
                    SerialNumber = serial, Manufacturer = manufacturer, Model = model, PurchaseDate = purchaseDate, PurchaseCost = cost, WarrantyEnd = warrantyEnd, Notes = notes
                };
                assets.Add(asset); db.Assets.Add(asset);
                run.Add(r.Sheet, r.Number, tag, ImportRowStatus.Created, null, group, addsUnit: true);
                continue;
            }
            var changed = false;
            if (asset.Name != name) { asset.Name = name; changed = true; }
            if (nameAr is not null && asset.NameAr != nameAr) { asset.NameAr = nameAr; changed = true; }
            if (asset.Category != category!.Value) { asset.Category = category.Value; changed = true; }
            if (r.Text("Status") is not null && asset.Status != AssetStatus.UnderMaintenance && asset.Status != status) { asset.Status = status; changed = true; }
            if (asset.BuildingId != building!.Id) { group.Added++; asset.BuildingId = building.Id; changed = true; }
            if (asset.RoomId != room?.Id) { asset.RoomId = room?.Id; changed = true; }
            if (asset.BedId != bed?.Id) { asset.BedId = bed?.Id; changed = true; }
            if (serial is not null && asset.SerialNumber != serial) { asset.SerialNumber = serial; changed = true; }
            if (manufacturer is not null && asset.Manufacturer != manufacturer) { asset.Manufacturer = manufacturer; changed = true; }
            if (model is not null && asset.Model != model) { asset.Model = model; changed = true; }
            if (purchaseDate is not null && asset.PurchaseDate != purchaseDate) { asset.PurchaseDate = purchaseDate; changed = true; }
            if (cost is not null && asset.PurchaseCost != cost) { asset.PurchaseCost = cost; changed = true; }
            if (warrantyEnd is not null && asset.WarrantyEnd != warrantyEnd) { asset.WarrantyEnd = warrantyEnd; changed = true; }
            if (notes is not null && asset.Notes != notes) { asset.Notes = notes; changed = true; }
            run.Add(r.Sheet, r.Number, tag, changed ? ImportRowStatus.Updated : ImportRowStatus.Skipped, changed ? null : "Already exists unchanged.", group);
        }
    }

    // ---- Open maintenance requests ---------------------------------------------------------------

    private async Task ImportMaintenanceAsync(Run run, CancellationToken ct)
    {
        var rows = run.Rows("Requests");
        var maintenanceCategories = await lookups.SetAsync(LookupKind.MaintenanceCategory, ct);
        var buildingCodes = rows.Select(r => r.Text("Building code")).Where(c => c is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var buildings = await db.Buildings.Include(b => b.Rooms).ThenInclude(r => r.Beds).Where(b => buildingCodes.Contains(b.Code)).ToListAsync(ct);
        var tags = rows.Select(r => r.Text("Asset tag")).Where(t => t is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var assets = await db.Assets.Where(a => tags.Contains(a.Tag)).ToListAsync(ct);
        var techNumbers = rows.Select(r => r.Text("Technician employee number")).Where(t => t is not null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var technicians = await db.Users.AsNoTracking().Where(u => techNumbers.Contains(u.EmployeeNumber) && u.IsActive).ToListAsync(ct);
        var buildingIds = buildings.Select(b => b.Id).ToList();
        var open = await db.MaintenanceRequests.AsNoTracking().Where(m => buildingIds.Contains(m.BuildingId) && m.Status != MaintenanceStatus.Completed && m.Status != MaintenanceStatus.Cancelled)
            .Select(m => new { m.BuildingId, m.RoomId, m.Description }).ToListAsync(ct);
        foreach (var b in buildings) run.GroupFor(b.Code, b.Name).ExistingBefore = open.Count(o => o.BuildingId == b.Id);
        var numbers = await NextNumbersAsync("MR", db.MaintenanceRequests.Select(m => m.Number), rows.Count, run.Now, ct);
        var userId = User.UserId();
        var userName = User.DisplayName();
        var inFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in rows)
        {
            var errors = new List<string>();
            var buildingCode = r.Required("Building code", errors);
            var roomNumber = r.Text("Room number");
            var bedCode = r.Text("Bed code");
            var assetTag = r.Text("Asset tag");
            var category = r.Lookup(maintenanceCategories, "Category", errors);
            var priority = r.Enum<MaintenancePriority>("Priority", errors) ?? MaintenancePriority.Normal;
            var status = r.Enum("Status", errors, MaintenanceStatus.New, MaintenanceStatus.Assigned, MaintenanceStatus.InProgress, MaintenanceStatus.OnHold) ?? MaintenanceStatus.New;
            var description = r.Required("Description", errors); r.Max("Description", 2000, errors);
            var reportedAt = r.DateTime("Reported at", errors) ?? run.Now;
            var reportedBy = r.Max("Reported by", 200, errors);
            var techNumber = r.Text("Technician employee number");
            var dueAt = r.DateTime("Due at", errors);
            var affectsBed = r.Bool("Affects bed availability", errors) ?? false;
            var legacy = r.Max("Legacy reference", 100, errors);
            if (category is null && r.Text("Category") is null) errors.Add("Category is required.");
            if (reportedAt > run.Now.AddDays(1)) errors.Add("Reported at is in the future.");
            var building = buildings.FirstOrDefault(b => Is(b.Code, buildingCode));
            var group = buildingCode.Length > 0 ? run.GroupFor(buildingCode) : null;
            if (building is null && buildingCode.Length > 0) errors.Add($"Building {buildingCode} does not exist.");
            else if (building is not null && !scope.Allows(building.Code)) errors.Add($"Building {building.Code} is outside your scope.");
            Room? room = null; Bed? bed = null; Asset? asset = null; AppUser? technician = null;
            if (building is not null && roomNumber is not null)
            {
                room = building.Rooms.FirstOrDefault(x => Is(x.Number, roomNumber));
                if (room is null) errors.Add($"Room {roomNumber} does not exist in {building.Code}.");
            }
            if (building is not null && bedCode is not null)
            {
                if (room is null) errors.Add("Room number is required when a bed code is given.");
                else { bed = room.Beds.FirstOrDefault(b => Is(b.Code, bedCode)); if (bed is null) errors.Add($"Bed {bedCode} does not exist in room {roomNumber}."); }
            }
            if (assetTag is not null)
            {
                asset = assets.FirstOrDefault(a => Is(a.Tag, assetTag));
                if (asset is null) errors.Add($"Asset {assetTag} is not registered (import assets first).");
                else if (building is not null && asset.BuildingId != building.Id) errors.Add($"Asset {assetTag} is not in building {building.Code}.");
                else if (asset.Status == AssetStatus.Disposed) errors.Add($"Asset {assetTag} is disposed.");
            }
            if (techNumber is not null)
            {
                technician = technicians.FirstOrDefault(t => Is(t.EmployeeNumber, techNumber));
                if (technician is null) errors.Add($"No active user has employee number {techNumber}.");
            }
            if (status is MaintenanceStatus.Assigned or MaintenanceStatus.InProgress && technician is null && errors.Count == 0) errors.Add($"Status {status} needs a Technician employee number.");
            var key = Key(buildingCode, roomNumber, legacy ?? (description.Length > 30 ? description[..30] + "…" : description));
            if (errors.Count > 0) { run.Error(r, key, errors, group); continue; }
            group!.Name ??= building!.Name;

            var dupKey = $"{building!.Id}|{room?.Id}|{description.Trim().ToLowerInvariant()}";
            if (open.Any(o => o.BuildingId == building.Id && o.RoomId == room?.Id && Is(o.Description.Trim(), description.Trim())) || !inFile.Add(dupKey))
            {
                run.Add(r.Sheet, r.Number, key, ImportRowStatus.Skipped, "An open request with the same room and description already exists.", group);
                continue;
            }

            var mr = MaintenanceEndpoints.NewRequest(building, room, bed, category!, priority, description, affectsBed, userId, userName, reportedAt,
                MaintenanceEvents.New(reportedAt, userId, userName, MaintenanceStatus.New, legacy is null ? MigrationNote : $"{MigrationNote} (legacy reference {legacy})", null));
            mr.Number = numbers();
            if (reportedBy is not null) { mr.ReportedByName = reportedBy; mr.ReportedByUserId = null; }
            if (dueAt is not null) mr.DueAt = dueAt;
            if (asset is not null) MaintenanceEndpoints.HoldAsset(mr, asset, userId, userName, reportedAt);
            if (technician is not null)
            {
                mr.TechnicianId = technician.Id;
                mr.Status = status == MaintenanceStatus.New ? MaintenanceStatus.Assigned : status;
                mr.Events.Add(MaintenanceEvents.Assigned(reportedAt, userId, userName, technician.FullName, mr.Status));
            }
            else if (status == MaintenanceStatus.OnHold)
            {
                mr.Status = status;
                mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = reportedAt, ByUserId = userId, ByName = userName, Status = status, Text = "On hold at migration" });
            }
            db.MaintenanceRequests.Add(mr);
            run.Add(r.Sheet, r.Number, mr.Number, ImportRowStatus.Created, null, group, addsUnit: true);
        }
    }

    /// <summary>"{prefix}-yyyy-nnnn" continuing after the year's highest number, handed out in memory inside the transaction.</summary>
    /// <summary>
    /// Reserves up to <paramref name="count"/> numbers from the prefix's counter (<see cref="NumberSequences"/>), the
    /// same source the live check-in and maintenance paths use, so an import never hands out a number a concurrent
    /// request is about to take. The reservation is made on a connection of its own and committed at once: the
    /// import's serializable transaction may run for a minute, and holding the counter that long would make every
    /// check-in and new request wait for it. Numbers reserved for rows that end up not housing anyone, or by a run
    /// that rolls back (errors, dry run), are left unused.
    /// </summary>
    private async Task<Func<string>> NextNumbersAsync(string prefix, IQueryable<string> numbers, int count, DateTimeOffset now, CancellationToken ct)
    {
        var p = $"{prefix}-{now.Year}-";
        if (count == 0) return () => throw new InvalidOperationException("No numbers were reserved for this import.");
        var next = await NumberSequences.NextDetachedAsync(db, p, count,
            async c => NumberSequences.Tail(await numbers.Where(n => n.StartsWith(p)).MaxAsync(n => (string?)n, c), p), ct);
        return () => $"{p}{next++:0000}";
    }
}
