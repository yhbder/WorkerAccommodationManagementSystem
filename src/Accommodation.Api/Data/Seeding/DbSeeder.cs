using System.Security.Cryptography;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Endpoints;
using Accommodation.Contracts;
using Accommodation.Contracts.Assets;
using Accommodation.Contracts.AccessControl;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Setup;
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
        await SeedSettingsAsync(ct);
        await SeedNotificationEventsAsync(ct);
        await SeedLookupsAsync(ct);
        if (_opt.DemoData && !await db.Sites.AnyAsync(ct)) await SeedEstateAsync(ct);
        if (_opt.DemoData && !await db.Assets.AnyAsync(ct)) await SeedAssetsAsync(ct);
        if (!await db.AccessGroups.AnyAsync(ct)) await SeedAccessGroupsAsync(ct);
        if (_opt.DemoData && !await db.EmployerContracts.AnyAsync(ct)) await SeedContractsAsync(ct);
        await SeedUsersAsync(ct);
        if (_opt.DemoData && !await db.MaintenanceRequests.AnyAsync(ct)) await SeedMaintenanceAsync(ct);
        if (_opt.DemoData && !await db.PreventivePlans.AnyAsync(ct)) await SeedPreventiveAsync(ct);
        if (_opt.DemoData && !await db.Movements.AnyAsync(ct)) await SeedMovementsAsync(ct);
        log.LogInformation("Seeding complete");
    }

    // ---- Setup reference lists -------------------------------------------------------------------
    /// <summary>
    /// The lists under Setup. Built-in codes (the ones the API gives behaviour to) are always present; the
    /// nationality list is seeded once when empty; demo makes and models come with the demo assets. Values that
    /// existing rows already use (a nationality typed before the lists existed, an imported make) are adopted as
    /// items so nothing on a worker or asset falls outside its list after an upgrade.
    /// </summary>
    private async Task SeedLookupsAsync(CancellationToken ct)
    {
        var existing = await db.LookupItems.ToListAsync(ct);
        bool Has(LookupKind kind, string code) => existing.Any(x => x.Kind == kind && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
        LookupItem Add(LookupKind kind, string code, string name, string? nameAr, int order, bool builtIn = false, LookupItem? parent = null)
        {
            var item = new LookupItem { Id = Guid.NewGuid(), Kind = kind, Code = code, Name = name, NameAr = nameAr, SortOrder = order, IsActive = true, IsBuiltIn = builtIn, ParentId = parent?.Id };
            db.LookupItems.Add(item);
            existing.Add(item);
            return item;
        }

        (string Code, string Name, string NameAr)[] roomTypes =
        [
            (RoomType.Standard, "Standard", "عادية"), (RoomType.Supervisor, "Supervisor", "مشرف"),
            (RoomType.Family, "Family", "عائلية"), (RoomType.Isolation, "Isolation", "عزل")
        ];
        (string Code, string Name, string NameAr)[] workerCategories =
        [
            (WorkerCategory.Labour, "Labour", "عامل"), (WorkerCategory.Skilled, "Skilled", "فني"), (WorkerCategory.Supervisor, "Supervisor", "مشرف"),
            (WorkerCategory.Driver, "Driver", "سائق"), (WorkerCategory.Staff, "Staff", "موظف"), (WorkerCategory.Other, "Other", "أخرى")
        ];
        (string Code, string Name, string NameAr)[] maintenanceCategories =
        [
            (MaintenanceCategory.Electrical, "Electrical", "كهرباء"), (MaintenanceCategory.Plumbing, "Plumbing", "سباكة"),
            (MaintenanceCategory.HVAC, "Air conditioning", "تكييف"), (MaintenanceCategory.Furniture, "Furniture", "أثاث"),
            (MaintenanceCategory.Civil, "Civil works", "أعمال مدنية"), (MaintenanceCategory.Cleaning, "Cleaning", "نظافة"),
            (MaintenanceCategory.Other, "Other", "أخرى")
        ];
        foreach (var (kind, list) in new[] { (LookupKind.RoomType, roomTypes), (LookupKind.WorkerCategory, workerCategories), (LookupKind.MaintenanceCategory, maintenanceCategories) })
            for (var i = 0; i < list.Length; i++)
                if (!Has(kind, list[i].Code)) Add(kind, list[i].Code, list[i].Name, list[i].NameAr, (i + 1) * 10, builtIn: true);

        if (!existing.Any(x => x.Kind == LookupKind.Nationality))
        {
            (string Name, string NameAr)[] nationalities =
            [
                ("Saudi", "سعودي"), ("Indian", "هندي"), ("Pakistani", "باكستاني"), ("Bangladeshi", "بنغلاديشي"), ("Nepali", "نيبالي"),
                ("Sri Lankan", "سريلانكي"), ("Filipino", "فلبيني"), ("Indonesian", "إندونيسي"), ("Egyptian", "مصري"), ("Sudanese", "سوداني"),
                ("Yemeni", "يمني"), ("Syrian", "سوري"), ("Jordanian", "أردني"), ("Lebanese", "لبناني"), ("Palestinian", "فلسطيني"),
                ("Iraqi", "عراقي"), ("Afghan", "أفغاني"), ("Ethiopian", "إثيوبي"), ("Eritrean", "إريتري"), ("Somali", "صومالي"),
                ("Kenyan", "كيني"), ("Ugandan", "أوغندي"), ("Nigerian", "نيجيري"), ("Ghanaian", "غاني"), ("Moroccan", "مغربي"),
                ("Tunisian", "تونسي"), ("Algerian", "جزائري"), ("Turkish", "تركي"), ("Chinese", "صيني"), ("Vietnamese", "فيتنامي"),
                ("Thai", "تايلندي"), ("Myanmar", "ميانماري"), ("Malaysian", "ماليزي"), ("British", "بريطاني"), ("American", "أمريكي"),
                ("Other", "أخرى")
            ];
            for (var i = 0; i < nationalities.Length; i++)
                Add(LookupKind.Nationality, nationalities[i].Name, nationalities[i].Name, nationalities[i].NameAr, (i + 1) * 10);
        }

        if (_opt.DemoData && !existing.Any(x => x.Kind == LookupKind.AssetManufacturer))
        {
            (string Maker, string[] Models)[] makes =
            [
                ("Gree", ["GWC18"]), ("LG", ["S4-W18"]), ("Ariston", ["PRO1 R 80"]), ("Naffco", ["ABC-6"]),
                ("Samsung", ["WA13"]), ("Hitachi", ["R-V540"]), ("Schneider", ["Acti9"]), ("Carrier", ["51KWA"])
            ];
            for (var i = 0; i < makes.Length; i++)
            {
                var maker = Add(LookupKind.AssetManufacturer, makes[i].Maker, makes[i].Maker, null, (i + 1) * 10);
                for (var m = 0; m < makes[i].Models.Length; m++)
                    Add(LookupKind.AssetModel, makes[i].Models[m], makes[i].Models[m], null, (m + 1) * 10, parent: maker);
            }
        }

        // Adopt values the data already uses (an upgrade of a database that predates the lists, or hand-typed text).
        foreach (var n in await db.Workers.Where(w => w.Nationality != null).Select(w => w.Nationality!).Distinct().ToListAsync(ct))
            if (!Has(LookupKind.Nationality, n)) Add(LookupKind.Nationality, n, n, null, 1000);
        foreach (var c in await db.Workers.Where(w => w.Category != null).Select(w => w.Category!).Distinct().ToListAsync(ct))
            if (!Has(LookupKind.WorkerCategory, c)) Add(LookupKind.WorkerCategory, c, c, null, 1000);
        foreach (var t in await db.Rooms.Select(r => r.Type).Distinct().ToListAsync(ct))
            if (!Has(LookupKind.RoomType, t)) Add(LookupKind.RoomType, t, t, null, 1000);
        foreach (var c in await db.MaintenanceRequests.Select(m => m.Category).Union(db.PreventivePlans.Select(p => p.Category)).Distinct().ToListAsync(ct))
            if (!Has(LookupKind.MaintenanceCategory, c)) Add(LookupKind.MaintenanceCategory, c, c, null, 1000);
        foreach (var m in await db.Assets.Where(a => a.Manufacturer != null).Select(a => a.Manufacturer!).Distinct().ToListAsync(ct))
            if (!Has(LookupKind.AssetManufacturer, m)) Add(LookupKind.AssetManufacturer, m, m, null, 1000);
        foreach (var pair in await db.Assets.Where(a => a.Model != null).Select(a => new { a.Manufacturer, a.Model }).Distinct().ToListAsync(ct))
        {
            if (Has(LookupKind.AssetModel, pair.Model!)) continue;
            var maker = pair.Manufacturer is null ? null : existing.FirstOrDefault(x => x.Kind == LookupKind.AssetManufacturer && string.Equals(x.Code, pair.Manufacturer, StringComparison.OrdinalIgnoreCase));
            if (maker is null) continue;               // a model without a make stays free text on the asset until the office fixes it
            Add(LookupKind.AssetModel, pair.Model!, pair.Model!, null, 1000, parent: maker);
        }
        await db.SaveChangesAsync(ct);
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

        async Task EnsureRole(string name, string nameAr, string description, bool all, params string[] perms)
        {
            if (roles.TryGetValue(name, out var existing))
            {
                // System roles are kept in step with the catalog: new permissions are added, nothing is removed; an Arabic
                // display name is filled in where the office has not entered one.
                if (existing.IsSystem && existing.NameAr is null) { existing.NameAr = nameAr; await db.SaveChangesAsync(ct); }
                if (!existing.IsSystem || existing.GrantsAllPermissions) return;
                var have = await db.RolePermissions.Where(rp => rp.RoleId == existing.Id).Select(rp => rp.PermissionId).ToHashSetAsync(ct);
                foreach (var p in perms.Distinct())
                    if (have.Add(permissions[p].Id))
                        db.RolePermissions.Add(new RolePermission { RoleId = existing.Id, PermissionId = permissions[p].Id });
                await db.SaveChangesAsync(ct);
                return;
            }
            var role = new Role { Id = Guid.NewGuid(), Name = name, NameAr = nameAr, Description = description, GrantsAllPermissions = all, IsSystem = true };
            foreach (var p in perms.Distinct())
                role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permissions[p].Id });
            db.Roles.Add(role);
            roles[name] = role;
            await db.SaveChangesAsync(ct);
        }

        await EnsureRole(AdministratorRole, "مدير النظام", "Full access to every feature and building", all: true);
        await EnsureRole(TechnicianRole, "فني صيانة", "Field maintenance: handles requests, reads the bed inventory", false,
            P(Features.Dashboard, PermissionAction.View),
            P(Features.Maintenance, PermissionAction.View), P(Features.Maintenance, PermissionAction.Edit),
            P(Features.Inventory, PermissionAction.View),
            P(Features.Beds, PermissionAction.View),
            P(Features.Assets, PermissionAction.View),
            P(Features.Reports, PermissionAction.View), P(Features.Reports, PermissionAction.Export));
        await EnsureRole(InventoryClerkRole, "موظف الجرد", "Counts beds room by room and reports discrepancies", false,
            P(Features.Dashboard, PermissionAction.View),
            P(Features.Inventory, PermissionAction.View), P(Features.Inventory, PermissionAction.Edit), P(Features.Inventory, PermissionAction.Export),
            P(Features.Beds, PermissionAction.View), P(Features.Beds, PermissionAction.Edit),
            P(Features.Workers, PermissionAction.View),
            P(Features.Maintenance, PermissionAction.View), P(Features.Maintenance, PermissionAction.Edit),
            P(Features.Reports, PermissionAction.View), P(Features.Reports, PermissionAction.Export),
            P(Features.Inquiries, PermissionAction.View), P(Features.Inquiries, PermissionAction.Export));
        await EnsureRole(CampManagerRole, "مدير المجمع", "Runs the camp: sees everything, edits operations, exports reports", false,
            Features.All.Where(f => f is not (Features.Users or Features.Roles or Features.Settings or Features.EmailSetup or Features.NotificationSetup))
                .SelectMany(f => new[] { P(f, PermissionAction.View), P(f, PermissionAction.Edit), P(f, PermissionAction.Export) })
                .Append(Features.WorkersViewSensitive).ToArray());

        static string P(string feature, PermissionAction action) => Features.Permission(feature, action);
    }

    // ---- Notification events -----------------------------------------------------------------------
    /// <summary>One row per catalogue event with the shipped defaults; rows the office already edited are left alone.</summary>
    private async Task SeedNotificationEventsAsync(CancellationToken ct)
    {
        var existing = await db.NotificationEventSettings.Select(s => s.EventKey).ToHashSetAsync(ct);
        foreach (var def in NotificationCatalog.All)
            if (existing.Add(def.Key))
                db.NotificationEventSettings.Add(NotificationService.Defaults(def));
        await db.SaveChangesAsync(ct);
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
                FullNameAr = string.IsNullOrWhiteSpace(s.FullNameAr) ? null : s.FullNameAr.Trim(),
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
    /// <summary>The same names in Arabic letters, index for index, so a demo worker gets both forms.</summary>
    private static readonly string[] FirstNamesAr =
        ["أحمد", "محمد", "راشد", "عمران", "سوريش", "كومار", "رافي", "عارف", "بلال", "فيصل", "حسن", "جاويد", "كمال", "ناصر", "عمر", "قاسم", "رفيق", "سليم", "طارق", "عثمان", "وسيم", "يوسف", "زاهد", "أنيل", "دينيش"];
    private static readonly string[] LastNamesAr =
        ["خان", "علي", "حسين", "رحمن", "باتيل", "شارما", "سينغ", "إقبال", "أحمد", "مالك", "شاه", "صديقي", "داس", "ناير", "بيلاي", "موندال", "عباس", "رؤوف", "حميد", "سعيد"];
    private static readonly string[] Nationalities = ["Indian", "Pakistani", "Bangladeshi", "Nepali", "Egyptian", "Filipino", "Sri Lankan"];

    private async Task SeedEstateAsync(CancellationToken ct)
    {
        var rng = new Random(2026);
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var site = new Site { Id = Guid.NewGuid(), Code = "MAIN", Name = "CPC Main Workers' Camp", NameAr = "مجمع سكن العمال الرئيسي", City = "Riyadh" };
        db.Sites.Add(site);

        var employers = new[]
        {
            new Employer { Id = Guid.NewGuid(), Code = "ALR", Name = "Al Rajhi Contracting", NameAr = "الراجحي للمقاولات", ContractedBeds = 40, ContractStart = today.AddMonths(-10), ContractEnd = today.AddMonths(14) },
            new Employer { Id = Guid.NewGuid(), Code = "DLT", Name = "Delta Facilities", NameAr = "دلتا للمرافق", ContractedBeds = 24, ContractStart = today.AddMonths(-11), ContractEnd = today.AddDays(45) },
            new Employer { Id = Guid.NewGuid(), Code = "GLF", Name = "Gulf Build Services", NameAr = "خدمات البناء الخليجية", ContractedBeds = 16, ContractStart = today.AddMonths(-3), ContractEnd = today.AddMonths(21) }
        };
        db.Employers.AddRange(employers);

        var workerSeq = 10001;
        var buildings = new (string Code, string Name, string NameAr)[] { ("B1", "Al Noor Building", "مبنى النور"), ("B2", "Al Salam Building", "مبنى السلام") };
        int[][] roomsPerFloor = [[4, 3, 3], [4, 3, 3]];   // 10 rooms per building → 20 rooms, 4 beds each → 80 beds

        for (var bi = 0; bi < buildings.Length; bi++)
        {
            var building = new Building { Id = Guid.NewGuid(), SiteId = site.Id, Code = buildings[bi].Code, Name = buildings[bi].Name, NameAr = buildings[bi].NameAr };
            db.Buildings.Add(building);

            for (var fi = 0; fi < 3; fi++)
            {
                var floorNo = fi + 1;
                var floor = new Floor { Id = Guid.NewGuid(), BuildingId = building.Id, Number = floorNo, Name = fi == 0 ? "Ground floor" : $"Floor {floorNo}", NameAr = fi == 0 ? "الطابق الأرضي" : $"الطابق {floorNo}" };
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
                            var employer = PickEmployer(rng, employers);
                            var first = rng.Next(FirstNames.Length);
                            var last = rng.Next(LastNames.Length);
                            var worker = new Worker
                            {
                                Id = Guid.NewGuid(),
                                EmployerId = employer.Id,
                                EmployeeNumber = $"W{workerSeq++}",
                                FullName = $"{FirstNames[first]} {LastNames[last]}",
                                FullNameAr = $"{FirstNamesAr[first]} {LastNamesAr[last]}",
                                Nationality = Nationalities[rng.Next(Nationalities.Length)],
                                NationalId = $"2{rng.Next(100_000_000, 999_999_999)}",
                                Phone = $"05{rng.Next(10_000_000, 99_999_999)}",
                                CheckedInAt = now.AddDays(-rng.Next(5, 400)),
                                ExpectedCheckOut = rng.Next(100) < 12 ? today.AddDays(rng.Next(1, 30)) : today.AddMonths(rng.Next(2, 18)),
                                NationalIdExpiry = rng.Next(100) < 10 ? today.AddDays(rng.Next(-20, 25)) : today.AddMonths(rng.Next(3, 30)),
                                Category = rng.Next(100) switch { < 60 => WorkerCategory.Labour, < 80 => WorkerCategory.Skilled, < 88 => WorkerCategory.Driver, < 95 => WorkerCategory.Supervisor, _ => WorkerCategory.Staff },
                                Shift = rng.Next(100) < 70 ? WorkShift.Day : rng.Next(2) == 0 ? WorkShift.Night : WorkShift.Rotating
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

    /// <summary>
    /// A realistic register for the demo estate: a split AC per room, a water heater and a fire extinguisher per
    /// floor (kept in the floor's first room), and a washing machine, fridge and distribution board per building.
    /// A few are out of service or disposed so every state shows up in the UI.
    /// </summary>
    private async Task SeedAssetsAsync(CancellationToken ct)
    {
        var rng = new Random(13);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var rooms = await db.Rooms.Include(r => r.Building).Include(r => r.Floor).OrderBy(r => r.Building.Code).ThenBy(r => r.Number).ToListAsync(ct);
        if (rooms.Count == 0) return;

        var assets = new List<Asset>();
        Asset Add(string tag, string name, string? nameAr, AssetCategory category, Room? room, Building building, string? maker, string? model, decimal cost, int warrantyYears)
        {
            var bought = today.AddDays(-rng.Next(60, 5 * 365));
            var a = new Asset
            {
                Id = Guid.NewGuid(), Tag = tag, Name = name, NameAr = nameAr, Category = category, BuildingId = building.Id, RoomId = room?.Id,
                Manufacturer = maker, Model = model, SerialNumber = $"{(maker ?? "SN")[..2].ToUpperInvariant()}{rng.Next(100_000_000, 999_999_999)}",
                PurchaseDate = bought, PurchaseCost = Math.Round(cost * (decimal)(0.85 + rng.NextDouble() * 0.3), 2), WarrantyEnd = bought.AddYears(warrantyYears),
                Status = AssetStatus.InService
            };
            assets.Add(a);
            return a;
        }

        foreach (var room in rooms)
            Add($"{room.Building.Code}-AC-{room.Number}", $"Split AC unit, room {room.Number}", $"وحدة تكييف سبليت، غرفة {room.Number}", AssetCategory.HVAC, room, room.Building,
                rng.Next(2) == 0 ? "Gree" : "LG", rng.Next(2) == 0 ? "GWC18" : "S4-W18", 1900m, 2);

        foreach (var floorRooms in rooms.GroupBy(r => r.FloorId))
        {
            var first = floorRooms.OrderBy(r => r.Number).First();
            Add($"{first.Building.Code}-WH-F{first.Floor.Number}", $"Water heater, {first.Floor.Name.ToLowerInvariant()}", $"سخان مياه، {first.Floor.NameAr ?? first.Floor.Name}", AssetCategory.Plumbing, first, first.Building, "Ariston", "PRO1 R 80", 650m, 3);
            Add($"{first.Building.Code}-FE-F{first.Floor.Number}", $"Fire extinguisher 6 kg, {first.Floor.Name.ToLowerInvariant()}", $"طفاية حريق 6 كجم، {first.Floor.NameAr ?? first.Floor.Name}", AssetCategory.Safety, first, first.Building, "Naffco", "ABC-6", 180m, 5);
        }

        foreach (var building in rooms.Select(r => r.Building).DistinctBy(b => b.Id))
        {
            var ground = rooms.First(r => r.BuildingId == building.Id);
            Add($"{building.Code}-WM-01", "Washing machine, laundry", "غسالة ملابس، المغسلة", AssetCategory.Appliance, ground, building, "Samsung", "WA13", 1400m, 2);
            Add($"{building.Code}-RF-01", "Refrigerator, common kitchen", "ثلاجة، المطبخ المشترك", AssetCategory.Appliance, ground, building, "Hitachi", "R-V540", 2100m, 2);
            Add($"{building.Code}-DB-01", "Main distribution board", "لوحة التوزيع الرئيسية", AssetCategory.Electrical, null, building, "Schneider", "Acti9", 5200m, 5);
        }

        // One AC unit per building is out of service, and one old unit in B1 was disposed of.
        foreach (var b in assets.Where(a => a.Category == AssetCategory.HVAC).GroupBy(a => a.BuildingId))
            b.Last().Status = AssetStatus.OutOfService;
        var disposed = Add("B1-AC-OLD1", "Window AC unit (replaced)", "وحدة تكييف شباك (مستبدلة)", AssetCategory.HVAC, null, rooms[0].Building, "Carrier", "51KWA", 900m, 1);
        disposed.Status = AssetStatus.Disposed;
        disposed.Notes = "Replaced by the split units in 2024; scrapped.";

        db.Assets.AddRange(assets);
        await db.SaveChangesAsync(ct);
        log.LogInformation("Seeded {Count} demo assets", assets.Count);
    }

    private async Task SeedMaintenanceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rng = new Random(7);
        var technicians = await db.Users.Where(u => u.Roles.Any(r => r.Role.Name == TechnicianRole)).OrderBy(u => u.EmployeeNumber).ToListAsync(ct);
        var reporter = await db.Users.FirstOrDefaultAsync(u => u.Roles.Any(r => r.Role.Name == InventoryClerkRole), ct) ?? technicians.FirstOrDefault();
        var beds = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).OrderBy(b => b.Room.Building.Code).ThenBy(b => b.Room.Number).ThenBy(b => b.Code).ToListAsync(ct);
        if (beds.Count == 0) return;

        var assets = await db.Assets.Include(a => a.Room).ToListAsync(ct);
        var underMaintenance = beds.Where(b => b.Status == BedStatus.UnderMaintenance).Take(4).ToList();
        var others = beds.Where(b => b.Status != BedStatus.UnderMaintenance).ToList();

        var specs = new (string Cat, MaintenancePriority Pri, MaintenanceStatus Status, int AgeHours, string Text, bool AffectsBed)[]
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
            mr.Events.Add(MaintenanceEvents.Created(reportedAt, reporter?.Id, byName));
            if (tech is not null)
            {
                var at = reportedAt.AddHours(1);
                mr.Events.Add(MaintenanceEvents.Assigned(at, reporter?.Id, byName, tech.FullName, MaintenanceStatus.Assigned));
                if (s.Status is MaintenanceStatus.InProgress or MaintenanceStatus.OnHold or MaintenanceStatus.Completed)
                    mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = at.AddHours(2), ByUserId = tech.Id, ByName = tech.FullName, Status = MaintenanceStatus.InProgress, Text = "Work started" });
                if (s.Status == MaintenanceStatus.OnHold)
                    mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = at.AddHours(5), ByUserId = tech.Id, ByName = tech.FullName, Status = MaintenanceStatus.OnHold, Text = "Waiting for spare parts" });
                if (s.Status == MaintenanceStatus.Completed)
                    mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = mr.CompletedAt!.Value, ByUserId = tech.Id, ByName = tech.FullName, Status = MaintenanceStatus.Completed, Text = "Work completed and checked" });
            }
            if (s.Status == MaintenanceStatus.Cancelled)
                mr.Events.Add(new MaintenanceEvent { Id = Guid.NewGuid(), At = mr.CompletedAt!.Value, ByUserId = reporter?.Id, ByName = byName, Status = MaintenanceStatus.Cancelled, Text = "Duplicate request" });
            // Faults on equipment point at the asset, which is held under maintenance while the request is open.
            var asset = s.Cat switch
            {
                MaintenanceCategory.HVAC => assets.FirstOrDefault(a => a.Category == AssetCategory.HVAC && a.RoomId == bed.RoomId),
                MaintenanceCategory.Plumbing when s.Text.Contains("heater") => assets.FirstOrDefault(a => a.Category == AssetCategory.Plumbing && a.Room != null && a.Room.FloorId == bed.Room.FloorId),
                _ => null
            };
            if (asset is not null)
            {
                mr.AssetId = asset.Id;
                if (mr.IsOpen && asset.Status == AssetStatus.InService) asset.Status = AssetStatus.UnderMaintenance;
            }
            db.MaintenanceRequests.Add(mr);
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Seeded {Count} demo maintenance requests", specs.Length);
    }

    /// <summary>
    /// Five preventive plans per building, each with one or two closed visits behind it and one open visit
    /// (some overdue, one in progress) so the technicians' "Mine" tab has work on day one.
    /// </summary>
    private async Task SeedPreventiveAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var rng = new Random(11);
        var technicians = await db.Users.Include(u => u.Buildings)
            .Where(u => u.IsActive && u.Roles.Any(r => r.Role.Name == TechnicianRole)).OrderBy(u => u.EmployeeNumber).ToListAsync(ct);
        var planner = await db.Users.FirstOrDefaultAsync(u => u.Roles.Any(r => r.Role.Name == CampManagerRole), ct) ?? technicians.FirstOrDefault();
        var buildings = await db.Buildings.Include(b => b.Rooms).OrderBy(b => b.Code).ToListAsync(ct);
        if (buildings.Count == 0) return;

        var specs = new (string Title, string Description, string Cat, PreventiveFrequency Freq, int Interval, string[] Checklist, bool RoomScoped, string? Asset)[]
        {
            ("Split AC filter cleaning", "Monthly clean of every split unit's filters and drain line.", MaintenanceCategory.HVAC, PreventiveFrequency.Monthly, 1,
                ["Remove and wash filters", "Flush the drain line", "Check cooling and thermostat", "Clean the outdoor coil"], false, null),
            ("Roof water tank and pump check", "Weekly check of the roof tank, float valve and booster pump.", MaintenanceCategory.Plumbing, PreventiveFrequency.Weekly, 1,
                ["Tank level and float valve", "Pump pressure and noise", "Leaks on the riser", "Chlorine residual test"], false, null),
            ("Distribution board inspection", "Quarterly inspection of the ground-floor distribution board.", MaintenanceCategory.Electrical, PreventiveFrequency.Quarterly, 1,
                ["Thermal scan of breakers", "Tighten terminals", "Test RCD trip", "Check circuit labels"], false, "DB-{0}-GF"),
            ("Fire extinguishers and emergency lights", "Six-monthly check of extinguishers, emergency lights and exit signs.", MaintenanceCategory.Other, PreventiveFrequency.SemiAnnual, 1,
                ["Pressure gauges in the green", "Seals and pins intact", "Emergency light 30-minute test", "Exit signs lit"], false, null),
            ("Shared bathroom deep clean", "Deep clean and descaling of the shared bathroom on the ground floor.", MaintenanceCategory.Cleaning, PreventiveFrequency.Weekly, 2,
                ["Descale showers and taps", "Disinfect floors and walls", "Check extractor fan", "Restock consumables"], true, null)
        };
        // Due-day offsets from today per building: negative = overdue. One visit per building is in progress.
        int[][] dueOffsets = [[-5, 0, 12, -2, 1], [-3, 2, 20, -1, 0]];
        int[] inProgressIndex = [3, 0];

        var plans = 0;
        var occurrences = 0;
        for (var bi = 0; bi < buildings.Count; bi++)
        {
            var building = buildings[bi];
            var eligible = technicians.Where(t => t.AllBuildings || t.Buildings.Any(ub => ub.BuildingId == building.Id)).ToList();
            if (eligible.Count == 0) eligible = technicians;
            var rooms = building.Rooms.OrderBy(r => r.Number).ToList();
            var offsets = dueOffsets[Math.Min(bi, dueOffsets.Length - 1)];
            var inProgress = inProgressIndex[Math.Min(bi, inProgressIndex.Length - 1)];

            for (var si = 0; si < specs.Length; si++)
            {
                var s = specs[si];
                var tech = eligible.Count == 0 ? null : eligible[(si + bi) % eligible.Count];
                var dueDate = today.AddDays(offsets[si % offsets.Length]);
                var due = Infrastructure.PreventiveScheduling.FirstDue(dueDate);
                var previousDue = StepBack(StepBack(due, s.Freq, s.Interval), s.Freq, s.Interval);   // two cycles of history

                var plan = new PreventivePlan
                {
                    Id = Guid.NewGuid(),
                    Title = s.Title,
                    Description = s.Description,
                    Category = s.Cat,
                    BuildingId = building.Id,
                    RoomId = s.RoomScoped && rooms.Count > 0 ? rooms[0].Id : null,
                    AssetTag = s.Asset is null ? null : string.Format(s.Asset, building.Code),
                    Frequency = s.Freq,
                    Interval = s.Interval,
                    StartDate = DateOnly.FromDateTime(previousDue.UtcDateTime),
                    NextDueAt = due,
                    TechnicianId = tech?.Id,
                    Checklist = [.. s.Checklist],
                    IsActive = true,
                    CreatedAt = previousDue.AddDays(-3),
                    CreatedByUserId = planner?.Id
                };
                db.PreventivePlans.Add(plan);
                plans++;

                // History: two closed visits (the older one skipped for the bathroom plan), then the open one.
                var historyDue = previousDue;
                for (var h = 0; h < 2; h++)
                {
                    var closed = Infrastructure.PreventiveScheduling.NewOccurrence(plan, historyDue);
                    var skipped = s.RoomScoped && h == 0;
                    closed.Status = skipped ? PreventiveOccurrenceStatus.Skipped : PreventiveOccurrenceStatus.Completed;
                    closed.StartedAt = skipped ? null : historyDue.AddHours(rng.Next(0, 6));
                    closed.CompletedAt = (closed.StartedAt ?? historyDue).AddMinutes(rng.Next(30, 180));
                    closed.CompletedByUserId = tech?.Id;
                    closed.CompletedByName = tech?.FullName ?? "Seeder";
                    closed.Notes = skipped ? "Block closed for repainting; rescheduled." : h == 1 && si == 0 ? "Two filters replaced, drain line was partly blocked." : null;
                    if (!skipped) closed.Checklist = closed.Checklist.Select(c => c with { Done = true }).ToList();
                    db.PreventiveOccurrences.Add(closed);
                    occurrences++;
                    historyDue = Infrastructure.PreventiveScheduling.Next(historyDue, s.Freq, s.Interval);
                }

                var open = Infrastructure.PreventiveScheduling.NewOccurrence(plan, due);
                if (si == inProgress)
                {
                    open.Status = PreventiveOccurrenceStatus.InProgress;
                    open.StartedAt = now.AddMinutes(-50);
                    open.Checklist = open.Checklist.Select((c, i) => c with { Done = i < 2 }).ToList();
                }
                db.PreventiveOccurrences.Add(open);
                occurrences++;
            }
        }
        await db.SaveChangesAsync(ct);
        log.LogInformation("Seeded {Plans} demo preventive plans with {Occurrences} occurrences", plans, occurrences);

        static DateTimeOffset StepBack(DateTimeOffset from, PreventiveFrequency f, int interval)
        {
            var n = Math.Max(1, interval);
            return f switch
            {
                PreventiveFrequency.Daily => from.AddDays(-n),
                PreventiveFrequency.Weekly => from.AddDays(-7 * n),
                PreventiveFrequency.Monthly => from.AddMonths(-n),
                PreventiveFrequency.Quarterly => from.AddMonths(-3 * n),
                PreventiveFrequency.SemiAnnual => from.AddMonths(-6 * n),
                _ => from.AddYears(-n)
            };
        }
    }

    // ---- Settings, contracts and movements --------------------------------------------------------
    /// <summary>One door group per building plus a shared restricted area; codes are what the platform is keyed on.</summary>
    private async Task SeedAccessGroupsAsync(CancellationToken ct)
    {
        var buildings = await db.Buildings.OrderBy(b => b.Code).ToListAsync(ct);
        foreach (var b in buildings)
            db.AccessGroups.Add(new AccessGroup { Id = Guid.NewGuid(), Code = $"ACC-{b.Code}", Name = $"{b.Name} doors", NameAr = b.NameAr is null ? null : $"أبواب {b.NameAr}", BuildingId = b.Id });
        db.AccessGroups.Add(new AccessGroup { Id = Guid.NewGuid(), Code = "ACC-PLANT", Name = "Plant rooms and roof (restricted)", NameAr = "غرف المعدات والسطح (منطقة محظورة)", IsRestricted = true });
        await db.SaveChangesAsync(ct);
        log.LogInformation("Seeded {Count} access groups", buildings.Count + 1);
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        if (await db.SystemSettings.AnyAsync(s => s.Id == SystemSettings.SingletonId, ct)) return;
        db.SystemSettings.Add(new SystemSettings());
        await db.SaveChangesAsync(ct);
    }

    /// <summary>One contract per demo employer, matching the summary figures seeded on the employer row.</summary>
    private async Task SeedContractsAsync(CancellationToken ct)
    {
        var employers = await db.Employers.OrderBy(e => e.Code).ToListAsync(ct);
        var buildings = await db.Buildings.ToDictionaryAsync(b => b.Code, ct);
        var allocation = new Dictionary<string, string[]> { ["ALR"] = ["B1", "B2"], ["DLT"] = ["B1"], ["GLF"] = ["B2"] };
        var seq = 1;
        foreach (var e in employers)
        {
            if (e.ContractStart is null || e.ContractEnd is null) continue;
            var c = new EmployerContract
            {
                Id = Guid.NewGuid(), EmployerId = e.Id, Number = $"CT-{e.ContractStart.Value.Year}-{seq++:000}",
                StartDate = e.ContractStart.Value, EndDate = e.ContractEnd.Value, ContractedBeds = e.ContractedBeds, IsActive = true,
                Notes = "Demo contract"
            };
            foreach (var code in allocation.GetValueOrDefault(e.Code, []))
                if (buildings.TryGetValue(code, out var b)) c.Buildings.Add(new ContractBuilding { ContractId = c.Id, BuildingId = b.Id });
            db.EmployerContracts.Add(c);
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>History for the seeded occupants (an executed check-in each), one live reservation and one transfer awaiting approval.</summary>
    private async Task SeedMovementsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var beds = await db.Beds.Include(b => b.Room).ThenInclude(r => r.Building).Include(b => b.Worker)
            .OrderBy(b => b.Room.Building.Code).ThenBy(b => b.Room.Number).ThenBy(b => b.Code).ToListAsync(ct);
        if (beds.Count == 0) return;
        var seq = 1;
        string Next() => $"MV-{now.Year}-{seq++:0000}";
        var movements = new List<Movement>();

        foreach (var bed in beds.Where(b => b.Worker is not null).OrderBy(b => b.Worker!.CheckedInAt))
        {
            var at = bed.Worker!.CheckedInAt ?? now.AddDays(-30);
            movements.Add(new Movement
            {
                Id = Guid.NewGuid(), Number = Next(), Type = MovementType.CheckIn, Status = MovementStatus.Executed,
                WorkerId = bed.Worker.Id, ToBedId = bed.Id, ToLocation = MovementService.Location(bed), Reason = "Initial check-in (migrated)",
                RequestedByName = "system", RequestedAt = at, ExecutedAt = at, ExecutedByName = "system", KeyHandedOver = true, CardHandedOver = true
            });
        }

        var manager = await db.Users.FirstOrDefaultAsync(u => u.Roles.Any(r => r.Role.Name == CampManagerRole), ct)
                      ?? await db.Users.OrderBy(u => u.EmployeeNumber).FirstOrDefaultAsync(ct);
        var requesterId = manager?.Id ?? Guid.Empty;
        var requesterName = manager?.FullName ?? "system";

        // A worker who is expected but has not arrived: a bed in B1 is held for 48 hours.
        var employer = await db.Employers.OrderBy(e => e.Code).FirstAsync(ct);
        var arriving = new Worker
        {
            Id = Guid.NewGuid(), EmployerId = employer.Id, EmployeeNumber = "W19001", FullName = "Nadeem Akhtar", FullNameAr = "نديم أختر", Nationality = "Pakistani",
            NationalId = "2555019001", Phone = "0555019001", ExpectedCheckOut = DateOnly.FromDateTime(now.UtcDateTime).AddMonths(12)
        };
        db.Workers.Add(arriving);
        var hold = beds.FirstOrDefault(b => b.Status == BedStatus.Available && b.Room.Building.Code == "B1");
        if (hold is not null)
        {
            hold.Status = BedStatus.Reserved; hold.ReservedForWorkerId = arriving.Id; hold.ReservedUntil = now.AddHours(48); hold.StatusChangedAt = now;
            movements.Add(new Movement
            {
                Id = Guid.NewGuid(), Number = Next(), Type = MovementType.Reservation, Status = MovementStatus.Executed,
                WorkerId = arriving.Id, ToBedId = hold.Id, ToLocation = MovementService.Location(hold), Reason = "Arriving on the next flight",
                RequestedByUserId = requesterId, RequestedByName = requesterName, RequestedAt = now.AddHours(-2),
                ExecutedAt = now.AddHours(-2), ExecutedByUserId = manager?.Id, ExecutedByName = requesterName, ReservedUntil = now.AddHours(48)
            });
        }

        // A transfer waiting for approval: an occupant of B1 moving to a free bed in B2.
        var mover = beds.FirstOrDefault(b => b.Worker is not null && b.Room.Building.Code == "B1");
        var free = beds.FirstOrDefault(b => b.Status == BedStatus.Available && b.Room.Building.Code == "B2" && b.Id != hold?.Id);
        if (mover is not null && free is not null)
            movements.Add(new Movement
            {
                Id = Guid.NewGuid(), Number = Next(), Type = MovementType.Transfer, Status = MovementStatus.Requested, RequiresApproval = true,
                WorkerId = mover.Worker!.Id, FromBedId = mover.Id, FromLocation = MovementService.Location(mover),
                ToBedId = free.Id, ToLocation = MovementService.Location(free), Reason = "Closer to the new work site",
                RequestedByUserId = requesterId, RequestedByName = requesterName, RequestedAt = now.AddHours(-1)
            });

        db.Movements.AddRange(movements);
        await db.SaveChangesAsync(ct);
        log.LogInformation("Seeded {Count} movement(s)", movements.Count);
    }

    /// <summary>Spreads the demo occupants over the employers in proportion to their contracted beds, so nobody starts over contract.</summary>
    private static Employer PickEmployer(Random rng, Employer[] employers)
    {
        var n = rng.Next(employers.Sum(e => e.ContractedBeds));
        foreach (var e in employers)
        {
            if (n < e.ContractedBeds) return e;
            n -= e.ContractedBeds;
        }
        return employers[^1];
    }
}
