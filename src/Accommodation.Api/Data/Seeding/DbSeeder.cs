using System.Security.Cryptography;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Endpoints;
using Accommodation.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Data.Seeding;

/// <summary>
/// Idempotent start-up seeding: permission catalog (Features.All × PermissionAction), system roles,
/// configured test users, and (optionally) a demo estate: 1 site, 2 buildings × 3 floors, 20 rooms,
/// 80 beds in all five states with workers, 10 maintenance requests.
/// </summary>
public sealed class DbSeeder(AppDbContext db, IOptions<SeedOptions> options, IPasswordHasher<AppUser> hasher, TimeProvider clock, ILogger<DbSeeder> log)
{
    private readonly SeedOptions _opt = options.Value;

    public const string AdministratorRole = "Administrator";
    public const string TechnicianRole = MaintenanceEndpoints.TechnicianRole;
    public const string InventoryClerkRole = "Inventory Clerk";
    public const string CampManagerRole = "Camp Manager";

    public async Task SeedAsync(CancellationToken ct = default)
    {
        await SeedPermissionsAsync(ct);
        await SeedRolesAsync(ct);
        if (_opt.DemoData && !await db.Sites.AnyAsync(ct)) await SeedEstateAsync(ct);
        await SeedUsersAsync(ct);
        if (_opt.DemoData && !await db.MaintenanceRequests.AnyAsync(ct)) await SeedMaintenanceAsync(ct);
        log.LogInformation("Seeding complete");
    }

    // ---- Permissions & roles --------------------------------------------------------------------
    private async Task SeedPermissionsAsync(CancellationToken ct)
    {
        var existing = await db.Permissions.Select(p => p.Name).ToHashSetAsync(ct);
        foreach (var feature in Features.All)
            foreach (var action in Enum.GetValues<PermissionAction>())
            {
                var name = Features.Permission(feature, action);
                if (existing.Add(name))
                    db.Permissions.Add(new Permission { Id = Guid.NewGuid(), Name = name, Feature = feature, Action = action.ToString() });
            }
        if (existing.Add(Features.WorkersViewSensitive))
            db.Permissions.Add(new Permission { Id = Guid.NewGuid(), Name = Features.WorkersViewSensitive, Feature = Features.Workers, Action = "ViewSensitive" });
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedRolesAsync(CancellationToken ct)
    {
        var permissions = await db.Permissions.ToDictionaryAsync(p => p.Name, ct);
        var roles = await db.Roles.ToDictionaryAsync(r => r.Name, ct);

        async Task EnsureRole(string name, string description, bool all, params string[] perms)
        {
            if (roles.TryGetValue(name, out var existing))
            {
                // System roles are kept in step with the catalog: new permissions are added, nothing is removed.
                if (!existing.IsSystem || existing.GrantsAllPermissions) return;
                var have = await db.RolePermissions.Where(rp => rp.RoleId == existing.Id).Select(rp => rp.PermissionId).ToHashSetAsync(ct);
                foreach (var p in perms.Distinct())
                    if (have.Add(permissions[p].Id))
                        db.RolePermissions.Add(new RolePermission { RoleId = existing.Id, PermissionId = permissions[p].Id });
                await db.SaveChangesAsync(ct);
                return;
            }
            var role = new Role { Id = Guid.NewGuid(), Name = name, Description = description, GrantsAllPermissions = all, IsSystem = true };
            foreach (var p in perms.Distinct())
                role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permissions[p].Id });
            db.Roles.Add(role);
            roles[name] = role;
            await db.SaveChangesAsync(ct);
        }

        await EnsureRole(AdministratorRole, "Full access to every feature and building", all: true);
        await EnsureRole(TechnicianRole, "Field maintenance: handles requests, reads the bed inventory", false,
            P(Features.Dashboard, PermissionAction.View),
            P(Features.Maintenance, PermissionAction.View), P(Features.Maintenance, PermissionAction.Edit),
            P(Features.Inventory, PermissionAction.View),
            P(Features.Beds, PermissionAction.View),
            P(Features.Assets, PermissionAction.View),
            P(Features.Reports, PermissionAction.View), P(Features.Reports, PermissionAction.Export));
        await EnsureRole(InventoryClerkRole, "Counts beds room by room and reports discrepancies", false,
            P(Features.Dashboard, PermissionAction.View),
            P(Features.Inventory, PermissionAction.View), P(Features.Inventory, PermissionAction.Edit), P(Features.Inventory, PermissionAction.Export),
            P(Features.Beds, PermissionAction.View), P(Features.Beds, PermissionAction.Edit),
            P(Features.Workers, PermissionAction.View),
            P(Features.Maintenance, PermissionAction.View), P(Features.Maintenance, PermissionAction.Edit),
            P(Features.Reports, PermissionAction.View), P(Features.Reports, PermissionAction.Export));
        await EnsureRole(CampManagerRole, "Runs the camp: sees everything, edits operations, exports reports", false,
            Features.All.Where(f => f is not (Features.Users or Features.Roles or Features.Settings))
                .SelectMany(f => new[] { P(f, PermissionAction.View), P(f, PermissionAction.Edit), P(f, PermissionAction.Export) })
                .Append(Features.WorkersViewSensitive).ToArray());

        static string P(string feature, PermissionAction action) => Features.Permission(feature, action);
    }

    // ---- Users ---------------------------------------------------------------------------------
    private async Task SeedUsersAsync(CancellationToken ct)
    {
        if (_opt.Users.Count == 0) return;
        var roles = await db.Roles.ToDictionaryAsync(r => r.Name, ct);
        var buildings = await db.Buildings.ToDictionaryAsync(b => b.Code, StringComparer.OrdinalIgnoreCase, ct);
        var now = clock.GetUtcNow();

        foreach (var s in _opt.Users)
        {
            if (string.IsNullOrWhiteSpace(s.EmployeeNumber) || string.IsNullOrWhiteSpace(s.Email) || string.IsNullOrWhiteSpace(s.Password))
            {
                log.LogWarning("Seed user {Email} skipped: employee number, e-mail and password are required. Set the password with: dotnet user-secrets set \"Seed:Users:{Index}:Password\" <value>", s.Email, _opt.Users.IndexOf(s));
                continue;
            }
            if (await db.Users.AnyAsync(u => u.Email == s.Email || u.EmployeeNumber == s.EmployeeNumber, ct)) continue;

            var user = new AppUser
            {
                Id = Guid.NewGuid(),
                EmployeeNumber = s.EmployeeNumber,
                Email = s.Email,
                FullName = string.IsNullOrWhiteSpace(s.FullName) ? s.EmployeeNumber : s.FullName,
                IsActive = true,
                MfaRequired = s.MfaRequired,
                AllBuildings = s.AllBuildings,
                CreatedAt = now
            };
            user.PasswordHash = hasher.HashPassword(user, s.Password.Trim());
            foreach (var r in s.Roles)
            {
                if (roles.TryGetValue(r, out var role)) user.Roles.Add(new UserRole { UserId = user.Id, RoleId = role.Id });
                else log.LogWarning("Seed user {Email}: role {Role} does not exist", s.Email, r);
            }
            if (!s.AllBuildings)
                foreach (var code in s.Buildings)
                {
                    if (buildings.TryGetValue(code, out var b)) user.Buildings.Add(new UserBuilding { UserId = user.Id, BuildingId = b.Id });
                    else log.LogWarning("Seed user {Email}: building {Code} does not exist", s.Email, code);
                }
            db.Users.Add(user);
            log.LogInformation("Seeded user {Employee} ({Roles})", s.EmployeeNumber, string.Join(", ", s.Roles));
        }
        await db.SaveChangesAsync(ct);
    }

    // ---- Demo estate ----------------------------------------------------------------------------
    private static readonly string[] FirstNames =
        ["Ahmed", "Mohammed", "Rashid", "Imran", "Suresh", "Kumar", "Ravi", "Arif", "Bilal", "Faisal", "Hasan", "Javed", "Kamal", "Nasir", "Omar", "Qasim", "Rafiq", "Salim", "Tariq", "Usman", "Waseem", "Yusuf", "Zahid", "Anil", "Dinesh"];
    private static readonly string[] LastNames =
        ["Khan", "Ali", "Hussain", "Rahman", "Patel", "Sharma", "Singh", "Iqbal", "Ahmad", "Malik", "Shah", "Siddiqui", "Das", "Nair", "Pillai", "Mondal", "Abbas", "Rauf", "Hameed", "Saeed"];
    private static readonly string[] Nationalities = ["Indian", "Pakistani", "Bangladeshi", "Nepali", "Egyptian", "Filipino", "Sri Lankan"];

    private async Task SeedEstateAsync(CancellationToken ct)
    {
        var rng = new Random(2026);
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var site = new Site { Id = Guid.NewGuid(), Code = "MAIN", Name = "CPC Main Workers' Camp", City = "Riyadh" };
        db.Sites.Add(site);

        var employers = new[]
        {
            new Employer { Id = Guid.NewGuid(), Code = "ALR", Name = "Al Rajhi Contracting", ContractedBeds = 40, ContractStart = today.AddMonths(-10), ContractEnd = today.AddMonths(14) },
            new Employer { Id = Guid.NewGuid(), Code = "DLT", Name = "Delta Facilities", ContractedBeds = 24, ContractStart = today.AddMonths(-11), ContractEnd = today.AddDays(45) },
            new Employer { Id = Guid.NewGuid(), Code = "GLF", Name = "Gulf Build Services", ContractedBeds = 16, ContractStart = today.AddMonths(-3), ContractEnd = today.AddMonths(21) }
        };
        db.Employers.AddRange(employers);

        var workerSeq = 10001;
        var buildings = new (string Code, string Name)[] { ("B1", "Al Noor Building"), ("B2", "Al Salam Building") };
        int[][] roomsPerFloor = [[4, 3, 3], [4, 3, 3]];   // 10 rooms per building → 20 rooms, 4 beds each → 80 beds

        for (var bi = 0; bi < buildings.Length; bi++)
        {
            var building = new Building { Id = Guid.NewGuid(), SiteId = site.Id, Code = buildings[bi].Code, Name = buildings[bi].Name };
            db.Buildings.Add(building);

            for (var fi = 0; fi < 3; fi++)
            {
                var floorNo = fi + 1;
                var floor = new Floor { Id = Guid.NewGuid(), BuildingId = building.Id, Number = floorNo, Name = fi == 0 ? "Ground floor" : $"Floor {floorNo}" };
                db.Floors.Add(floor);

                for (var ri = 0; ri < roomsPerFloor[bi][fi]; ri++)
                {
                    var number = $"{floorNo}{ri + 1:00}";
                    var room = new Room
                    {
                        Id = Guid.NewGuid(), FloorId = floor.Id, BuildingId = building.Id, Number = number,
                        Type = ri == 0 && fi == 0 ? RoomType.Supervisor : RoomType.Standard,
                        Capacity = 4,
                        QrToken = $"{building.Code}-{number}-{Convert.ToHexString(RandomNumberGenerator.GetBytes(4))}"
                    };
                    db.Rooms.Add(room);

                    for (var b = 0; b < room.Capacity; b++)
                    {
                        var bed = new Bed { Id = Guid.NewGuid(), RoomId = room.Id, Code = ((char)('A' + b)).ToString(), Status = PickStatus(rng), StatusChangedAt = now.AddDays(-rng.Next(1, 120)) };
                        if (bed.Status == BedStatus.Occupied)
                        {
                            var employer = employers[rng.Next(employers.Length)];
                            var worker = new Worker
                            {
                                Id = Guid.NewGuid(),
                                EmployerId = employer.Id,
                                EmployeeNumber = $"W{workerSeq++}",
                                FullName = $"{FirstNames[rng.Next(FirstNames.Length)]} {LastNames[rng.Next(LastNames.Length)]}",
                                Nationality = Nationalities[rng.Next(Nationalities.Length)],
                                NationalId = $"2{rng.Next(100_000_000, 999_999_999)}",
                                Phone = $"05{rng.Next(10_000_000, 99_999_999)}",
                                CheckedInAt = now.AddDays(-rng.Next(5, 400)),
                                ExpectedCheckOut = rng.Next(100) < 12 ? today.AddDays(rng.Next(1, 30)) : today.AddMonths(rng.Next(2, 18))
                            };
                            db.Workers.Add(worker);
                            bed.WorkerId = worker.Id;
                        }
                        db.Beds.Add(bed);
                    }
                }
            }
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Seeded demo estate: {Buildings} buildings, {Rooms} rooms, {Beds} beds, {Workers} workers",
            await db.Buildings.CountAsync(ct), await db.Rooms.CountAsync(ct), await db.Beds.CountAsync(ct), await db.Workers.CountAsync(ct));

        static BedStatus PickStatus(Random rng) => rng.Next(100) switch
        {
            < 62 => BedStatus.Occupied,
            < 84 => BedStatus.Available,
            < 90 => BedStatus.Reserved,
            < 96 => BedStatus.UnderMaintenance,
            _ => BedStatus.OutOfService
        };
    }

    private async Task SeedMaintenanceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rng = new Random(7);
        var technicians = await db.Users.Where(u => u.Roles.Any(r => r.Role.Name == TechnicianRole)).OrderBy(u => u.EmployeeNumber).ToListAsync(ct);
        var reporter = await db.Users.FirstOrDefaultAsync(u => u.Roles.Any(r => r.Role.Name == InventoryClerkRole), ct) ?? technicians.FirstOrDefault();
        var beds = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).OrderBy(b => b.Room.Building.Code).ThenBy(b => b.Room.Number).ThenBy(b => b.Code).ToListAsync(ct);
        if (beds.Count == 0) return;

        var underMaintenance = beds.Where(b => b.Status == BedStatus.UnderMaintenance).Take(4).ToList();
        var others = beds.Where(b => b.Status != BedStatus.UnderMaintenance).ToList();

        var specs = new (MaintenanceCategory Cat, MaintenancePriority Pri, MaintenanceStatus Status, int AgeHours, string Text, bool AffectsBed)[]
        {
            (MaintenanceCategory.Electrical, MaintenancePriority.Urgent, MaintenanceStatus.New, 2, "Sparks from the wall socket next to bed; breaker trips when the kettle is used.", false),
            (MaintenanceCategory.Plumbing, MaintenancePriority.High, MaintenanceStatus.Assigned, 30, "Bathroom drain blocked, water standing on the floor.", false),
            (MaintenanceCategory.HVAC, MaintenancePriority.High, MaintenanceStatus.InProgress, 20, "Split AC unit not cooling; filter cleaned by residents without effect.", false),
            (MaintenanceCategory.Furniture, MaintenancePriority.Normal, MaintenanceStatus.New, 100, "Bed frame cracked at the weld, mattress sagging.", true),
            (MaintenanceCategory.Furniture, MaintenancePriority.Normal, MaintenanceStatus.Assigned, 60, "Locker door hinge broken; worker cannot secure belongings.", false),
            (MaintenanceCategory.Civil, MaintenancePriority.Low, MaintenanceStatus.OnHold, 240, "Paint peeling and damp patch on the ceiling under the roof tank.", false),
            (MaintenanceCategory.Cleaning, MaintenancePriority.Normal, MaintenanceStatus.Completed, 120, "Deep clean requested after pest control treatment.", false),
            (MaintenanceCategory.Electrical, MaintenancePriority.Normal, MaintenanceStatus.Completed, 200, "Corridor light flickering and two tubes dead.", false),
            (MaintenanceCategory.Plumbing, MaintenancePriority.Urgent, MaintenanceStatus.InProgress, 6, "Water heater leaking from the pressure valve.", true),
            (MaintenanceCategory.Other, MaintenancePriority.Low, MaintenanceStatus.Cancelled, 300, "Request for additional shoe rack - duplicate of an earlier ticket.", false)
        };

        var seq = 1;
        var umIndex = 0;
        foreach (var s in specs)
        {
            var bed = s.AffectsBed && umIndex < underMaintenance.Count ? underMaintenance[umIndex++] : others[rng.Next(others.Count)];
            var reportedAt = now.AddHours(-s.AgeHours);
            var tech = s.Status is MaintenanceStatus.New or MaintenanceStatus.Cancelled ? null : technicians.Count == 0 ? null : technicians[rng.Next(technicians.Count)];
            var byName = reporter?.FullName ?? "Seeder";

            var mr = new MaintenanceRequest
            {
                Id = Guid.NewGuid(),
                Number = $"MR-{now.Year}-{seq++:0000}",
                BuildingId = bed.Room.BuildingId,
                RoomId = bed.RoomId,
                BedId = s.AffectsBed || s.Cat == MaintenanceCategory.Furniture ? bed.Id : null,
                Category = s.Cat,
                Priority = s.Pri,
                Status = s.Status,
                Description = s.Text,
                ReportedByUserId = reporter?.Id,
                ReportedByName = byName,
                ReportedAt = reportedAt,
                DueAt = reportedAt + MaintenanceEndpoints.SlaFor(s.Pri),
                TechnicianId = tech?.Id,
                AffectsBedAvailability = s.AffectsBed,
                Cost = s.Status == MaintenanceStatus.Completed ? Math.Round((decimal)(rng.Next(50, 900)), 2) : null,
                CompletedAt = s.Status is MaintenanceStatus.Completed or MaintenanceStatus.Cancelled ? reportedAt.AddHours(rng.Next(4, 48)) : null
            };
            mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = reportedAt, ByUserId = reporter?.Id, ByName = byName, Status = MaintenanceStatus.New, Text = "Request created" });
            if (tech is not null)
            {
                var at = reportedAt.AddHours(1);
                mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = at, ByUserId = reporter?.Id, ByName = byName, Status = MaintenanceStatus.Assigned, Text = $"Assigned to {tech.FullName}" });
                if (s.Status is MaintenanceStatus.InProgress or MaintenanceStatus.OnHold or MaintenanceStatus.Completed)
                    mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = at.AddHours(2), ByUserId = tech.Id, ByName = tech.FullName, Status = MaintenanceStatus.InProgress, Text = "Work started" });
                if (s.Status == MaintenanceStatus.OnHold)
                    mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = at.AddHours(5), ByUserId = tech.Id, ByName = tech.FullName, Status = MaintenanceStatus.OnHold, Text = "Waiting for spare parts" });
                if (s.Status == MaintenanceStatus.Completed)
                    mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = mr.CompletedAt!.Value, ByUserId = tech.Id, ByName = tech.FullName, Status = MaintenanceStatus.Completed, Text = "Work completed and checked" });
            }
            if (s.Status == MaintenanceStatus.Cancelled)
                mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = mr.CompletedAt!.Value, ByUserId = reporter?.Id, ByName = byName, Status = MaintenanceStatus.Cancelled, Text = "Duplicate request" });
            db.MaintenanceRequests.Add(mr);
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Seeded {Count} demo maintenance requests", specs.Length);
    }
}
