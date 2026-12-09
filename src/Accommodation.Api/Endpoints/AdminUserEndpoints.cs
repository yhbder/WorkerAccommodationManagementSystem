using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// User administration for the office web app. Permissions: Users.View / Users.Edit. Building scope is
/// enforced on both sides: a scoped administrator only sees users inside their buildings and can only grant
/// buildings they hold themselves; "all buildings" and the Administrator role need the matching claim.
/// </summary>
public static class AdminUserEndpoints
{
    private const string View = "Users.View";
    private const string Edit = "Users.Edit";
    private const int MinPasswordLength = 8;

    public static IEndpointRouteBuilder MapAdminUsers(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/admin/users").WithTags("Admin: users");
        g.MapGet("", ListAsync).RequireAuthorization(View)
            .WithSummary("Paged users; filters: search (name, e-mail, employee number), role, isActive, skip/take.");
        g.MapGet("{id:guid}", GetAsync).RequireAuthorization(View);
        g.MapPost("", CreateAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Create a user with an initial password, roles and building access.");
        g.MapPut("{id:guid}", UpdateAsync).RequireAuthorization(Edit)
            .WithSummary("Update profile fields (e-mail, name, phone, MFA, validity).");
        g.MapPut("{id:guid}/roles", SetRolesAsync).RequireAuthorization(Edit)
            .WithSummary("Replace the user's roles. Granting the Administrator role needs the \"*\" permission.");
        g.MapPut("{id:guid}/buildings", SetBuildingsAsync).RequireAuthorization(Edit)
            .WithSummary("Replace building access. Codes must be inside the caller's own scope.");
        g.MapPut("{id:guid}/active", SetActiveAsync).RequireAuthorization(Edit)
            .WithSummary("Activate or deactivate. Deactivating revokes every refresh token; you cannot deactivate yourself.");
        g.MapPut("{id:guid}/password", SetPasswordAsync).RequireAuthorization(Edit)
            .WithSummary("Set a new password (min 8 characters) and revoke the user's refresh tokens.");
        return app;
    }

    // ---- queries ------------------------------------------------------------------------------------
    private static IQueryable<AppUser> Scoped(AppDbContext db, BuildingScope scope)
    {
        var q = db.Users.AsNoTracking()
            .Include(u => u.Roles).ThenInclude(r => r.Role)
            .Include(u => u.Buildings).ThenInclude(b => b.Building)
            .AsSplitQuery();
        // A scoped administrator never sees estate-wide users, only people inside (or without) buildings they hold.
        return scope.All
            ? q
            : q.Where(u => !u.AllBuildings && (u.Buildings.Count == 0 || u.Buildings.Any(b => scope.Codes.Contains(b.Building.Code))));
    }

    private static async Task<IResult> ListAsync(string? search, string? role, bool? isActive, int? skip, int? take,
        AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var q = Scoped(db, scope);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(u => u.FullName.Contains(s) || (u.FullNameAr != null && u.FullNameAr.Contains(s)) || u.Email.Contains(s) || u.EmployeeNumber.Contains(s));
        }
        if (!string.IsNullOrWhiteSpace(role)) q = q.Where(u => u.Roles.Any(r => r.Role.Name == role));
        if (isActive is { } active) q = q.Where(u => u.IsActive == active);

        var pageSkip = Math.Max(0, skip ?? 0);
        var pageTake = Math.Clamp(take ?? 50, 1, 200);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(u => u.FullName).Skip(pageSkip).Take(pageTake).ToListAsync(ct);
        return Results.Ok(new PagedResult<UserDto>(items.Select(ToDto).ToList(), total, pageSkip, pageTake));
    }

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var user = await Scoped(db, scope).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null)
        {
            if (await db.Users.AnyAsync(u => u.Id == id, ct)) throw ApiProblemException.Forbidden("User outside your scope");
            throw ApiProblemException.NotFound("User not found");
        }
        return Results.Ok(ToDto(user));
    }

    // ---- commands -----------------------------------------------------------------------------------
    private static async Task<IResult> CreateAsync(CreateUserRequest request, HttpContext http, AppDbContext db, BuildingScope scope,
        IPasswordHasher<AppUser> hasher, TimeProvider clock, NotificationService notifications, CancellationToken ct)
    {
        var employee = Required(request.EmployeeNumber, nameof(request.EmployeeNumber), 30);
        var email = Required(request.Email, nameof(request.Email), 200).ToLowerInvariant();
        var name = Required(request.FullName, nameof(request.FullName), 200);
        if (!email.Contains('@')) throw ApiProblemException.Validation(nameof(request.Email), "Enter a valid e-mail address.");
        ValidatePassword(request.Password, nameof(request.Password));

        if (await db.Users.AnyAsync(u => u.EmployeeNumber == employee, ct))
            throw ApiProblemException.Conflict("Employee number already in use");
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw ApiProblemException.Conflict("E-mail already in use");

        var roles = await ResolveRolesAsync(request.Roles, http, db, ct);
        var buildings = await ResolveBuildingsAsync(request.AllBuildings, request.Buildings, scope, db, ct);

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            EmployeeNumber = employee,
            Email = email,
            FullName = name,
            FullNameAr = Names.Clean(request.FullNameAr, nameof(request.FullNameAr)),
            Phone = Trim(request.Phone, 30),
            IsActive = true,
            MfaRequired = request.MfaRequired,
            AllBuildings = request.AllBuildings,
            ValidUntil = request.ValidUntil,
            CreatedAt = clock.GetUtcNow()
        };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        foreach (var r in roles) user.Roles.Add(new UserRole { UserId = user.Id, RoleId = r.Id, Role = r });
        foreach (var b in buildings) user.Buildings.Add(new UserBuilding { UserId = user.Id, BuildingId = b.Id, Building = b });
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        await notifications.UserAccountCreatedAsync(user, roles, http.User.DisplayName(), http.User.UserId(), ct);
        return Results.Created($"/api/admin/users/{user.Id}", ToDto(user));
    }

    private static async Task<IResult> UpdateAsync(Guid id, UpdateUserRequest request, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var user = await LoadForEditAsync(id, db, scope, ct);
        var email = Required(request.Email, nameof(request.Email), 200).ToLowerInvariant();
        if (!email.Contains('@')) throw ApiProblemException.Validation(nameof(request.Email), "Enter a valid e-mail address.");
        if (email != user.Email && await db.Users.AnyAsync(u => u.Email == email && u.Id != id, ct))
            throw ApiProblemException.Conflict("E-mail already in use");

        user.Email = email;
        user.FullName = Required(request.FullName, nameof(request.FullName), 200);
        user.FullNameAr = Names.Clean(request.FullNameAr, nameof(request.FullNameAr));
        user.Phone = Trim(request.Phone, 30);
        user.MfaRequired = request.MfaRequired;
        user.ValidUntil = request.ValidUntil;
        user.EmailNotifications = request.EmailNotifications;
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(user));
    }

    private static async Task<IResult> SetRolesAsync(Guid id, SetUserRolesRequest request, HttpContext http, AppDbContext db, BuildingScope scope, AuditLog audit, CancellationToken ct)
    {
        var user = await LoadForEditAsync(id, db, scope, ct);
        var roles = await ResolveRolesAsync(request.Roles, http, db, ct);

        if (user.Id == http.User.UserId() && user.Roles.Any(r => r.Role.GrantsAllPermissions) && !roles.Any(r => r.GrantsAllPermissions))
            throw ApiProblemException.Conflict("You cannot remove your own administrator role");

        var before = user.Roles.Select(r => r.Role.Name).OrderBy(n => n).ToList();
        var wanted = roles.Select(r => r.Id).ToHashSet();
        db.UserRoles.RemoveRange(user.Roles.Where(r => !wanted.Contains(r.RoleId)));
        foreach (var r in roles.Where(r => user.Roles.All(x => x.RoleId != r.Id)))
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = r.Id });
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(AuditLog.RolesChanged, user.Id, new { before, after = roles.Select(r => r.Name).OrderBy(n => n).ToList() }, ct: ct);
        return Results.Ok(ToDto(await ReloadAsync(id, db, ct)));
    }

    private static async Task<IResult> SetBuildingsAsync(Guid id, SetUserBuildingsRequest request, AppDbContext db, BuildingScope scope, AuditLog audit, CancellationToken ct)
    {
        var user = await LoadForEditAsync(id, db, scope, ct);
        var buildings = await ResolveBuildingsAsync(request.AllBuildings, request.Buildings, scope, db, ct);

        var before = new { allBuildings = user.AllBuildings, buildings = user.Buildings.Select(b => b.Building.Code).OrderBy(c => c).ToList() };
        user.AllBuildings = request.AllBuildings;
        var wanted = buildings.Select(b => b.Id).ToHashSet();
        db.UserBuildings.RemoveRange(user.Buildings.Where(b => !wanted.Contains(b.BuildingId)));
        foreach (var b in buildings.Where(b => user.Buildings.All(x => x.BuildingId != b.Id)))
            db.UserBuildings.Add(new UserBuilding { UserId = user.Id, BuildingId = b.Id });
        await db.SaveChangesAsync(ct);
        await audit.RecordAsync(AuditLog.BuildingAccessChanged, user.Id, new { before, after = new { allBuildings = request.AllBuildings, buildings = buildings.Select(b => b.Code).OrderBy(c => c).ToList() } }, ct: ct);
        return Results.Ok(ToDto(await ReloadAsync(id, db, ct)));
    }

    private static async Task<IResult> SetActiveAsync(Guid id, SetUserActiveRequest request, HttpContext http, AppDbContext db, BuildingScope scope,
        TimeProvider clock, CancellationToken ct)
    {
        var user = await LoadForEditAsync(id, db, scope, ct);
        if (!request.IsActive && user.Id == http.User.UserId())
            throw ApiProblemException.Conflict("You cannot deactivate your own account");

        user.IsActive = request.IsActive;
        if (!request.IsActive) await RevokeTokensAsync(user.Id, db, clock, ct);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(user));
    }

    private static async Task<IResult> SetPasswordAsync(Guid id, SetPasswordRequest request, HttpContext http, AppDbContext db, BuildingScope scope,
        IPasswordHasher<AppUser> hasher, TimeProvider clock, NotificationService notifications, CancellationToken ct)
    {
        var user = await LoadForEditAsync(id, db, scope, ct);
        ValidatePassword(request.NewPassword, nameof(request.NewPassword));
        user.PasswordHash = hasher.HashPassword(user, request.NewPassword);
        user.FailedLoginAttempts = 0; user.LockedUntil = null;      // an administrator reset also unlocks the account
        await RevokeTokensAsync(user.Id, db, clock, ct);
        await db.SaveChangesAsync(ct);
        await notifications.PasswordChangedAsync(user, http.User.DisplayName(), ct);
        return Results.NoContent();
    }

    // ---- helpers ------------------------------------------------------------------------------------
    private static async Task<AppUser> LoadForEditAsync(Guid id, AppDbContext db, BuildingScope scope, CancellationToken ct)
    {
        var user = await db.Users
            .Include(u => u.Roles).ThenInclude(r => r.Role)
            .Include(u => u.Buildings).ThenInclude(b => b.Building)
            .AsSplitQuery()
            .FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw ApiProblemException.NotFound("User not found");
        if (!scope.All && (user.AllBuildings || user.Buildings.Any(b => !scope.Allows(b.Building.Code))))
            throw ApiProblemException.Forbidden("User outside your scope", "The user has access to buildings you do not hold.");
        return user;
    }

    private static Task<AppUser> ReloadAsync(Guid id, AppDbContext db, CancellationToken ct) =>
        db.Users.AsNoTracking()
            .Include(u => u.Roles).ThenInclude(r => r.Role)
            .Include(u => u.Buildings).ThenInclude(b => b.Building)
            .AsSplitQuery()
            .FirstAsync(u => u.Id == id, ct);

    private static async Task<List<Role>> ResolveRolesAsync(IReadOnlyList<string>? names, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var wanted = (names ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();
        var roles = await db.Roles.Where(r => wanted.Contains(r.Name)).ToListAsync(ct);
        var missing = wanted.Except(roles.Select(r => r.Name)).ToList();
        if (missing.Count > 0)
            throw ApiProblemException.Validation("roles", $"Unknown role(s): {string.Join(", ", missing)}.");
        if (roles.Any(r => r.GrantsAllPermissions) && !http.User.HasClaim(AppClaimTypes.Permission, AppClaimTypes.Wildcard))
            throw ApiProblemException.Forbidden("Administrator role", "Only an administrator can grant the Administrator role.");
        return roles;
    }

    private static async Task<List<Building>> ResolveBuildingsAsync(bool all, IReadOnlyList<string>? codes, BuildingScope scope, AppDbContext db, CancellationToken ct)
    {
        if (all)
        {
            if (!scope.All) throw ApiProblemException.Forbidden("All buildings", "Only a user with access to all buildings can grant it.");
            return [];
        }
        var wanted = (codes ?? []).Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var buildings = await db.Buildings.Where(b => wanted.Contains(b.Code)).ToListAsync(ct);
        var missing = wanted.Except(buildings.Select(b => b.Code), StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count > 0)
            throw ApiProblemException.Validation("buildings", $"Unknown building(s): {string.Join(", ", missing)}.");
        var outside = buildings.Where(b => !scope.Allows(b.Code)).Select(b => b.Code).ToList();
        if (outside.Count > 0)
            throw ApiProblemException.Forbidden("Building outside your scope", $"You cannot grant {string.Join(", ", outside)}.");
        return buildings;
    }

    private static async Task RevokeTokensAsync(Guid userId, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    private static void ValidatePassword(string? password, string field)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinPasswordLength)
            throw ApiProblemException.Validation(field, $"The password must be at least {MinPasswordLength} characters.");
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

    public static UserDto ToDto(AppUser u) => new(
        u.Id, u.EmployeeNumber, u.Email, u.FullName, u.Phone, u.IsActive, u.MfaRequired, u.AllBuildings,
        u.Roles.Select(r => r.Role.Name).OrderBy(n => n).ToList(),
        u.Buildings.Select(b => b.Building.Code).OrderBy(c => c).ToList(),
        u.ValidUntil, u.CreatedAt, u.LastLoginAt, u.EmailNotifications, u.FullNameAr);
}
