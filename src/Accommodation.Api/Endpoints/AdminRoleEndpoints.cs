using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Admin;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

/// <summary>
/// Roles and the permission matrix (Features.All x PermissionAction, plus Workers.ViewSensitive).
/// Permissions: Roles.View / Roles.Edit / Roles.Delete. Changes apply to a user at their next token
/// (sign-in or refresh), the same way role changes do.
/// </summary>
public static class AdminRoleEndpoints
{
    private const string View = "Roles.View";
    private const string Edit = "Roles.Edit";
    private const string Delete = "Roles.Delete";

    public static IEndpointRouteBuilder MapAdminRoles(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("api/admin").WithTags("Admin: roles");
        g.MapGet("permissions", PermissionsAsync).RequireAuthorization(View)
            .WithSummary("The permission catalog seeded from Features.All x PermissionAction.");
        g.MapGet("roles", ListAsync).RequireAuthorization(View);
        g.MapGet("roles/{id:guid}", GetAsync).RequireAuthorization(View);
        g.MapPost("roles", CreateAsync).RequireAuthorization(Edit).WithIdempotency()
            .WithSummary("Create a custom role with a set of permission names.");
        g.MapPut("roles/{id:guid}", UpdateAsync).RequireAuthorization(Edit)
            .WithSummary("Rename/describe a role and replace its permissions. System roles keep their name; Administrator is read-only.");
        g.MapDelete("roles/{id:guid}", DeleteAsync).RequireAuthorization(Delete)
            .WithSummary("Delete a custom role that no user holds (409 otherwise).");
        return app;
    }

    private static async Task<IResult> PermissionsAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Permissions.AsNoTracking()
            .OrderBy(p => p.Feature).ThenBy(p => p.Action)
            .Select(p => new PermissionDto(p.Name, p.Feature, p.Action))
            .ToListAsync(ct));

    private static IQueryable<Role> Query(AppDbContext db) =>
        db.Roles.AsNoTracking().Include(r => r.Permissions).ThenInclude(p => p.Permission).Include(r => r.Users).AsSplitQuery();

    private static async Task<IResult> ListAsync(AppDbContext db, CancellationToken ct) =>
        Results.Ok((await Query(db).OrderBy(r => r.Name).ToListAsync(ct)).Select(ToDto).ToList());

    private static async Task<IResult> GetAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        var role = await Query(db).FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw ApiProblemException.NotFound("Role not found");
        return Results.Ok(ToDto(role));
    }

    private static async Task<IResult> CreateAsync(SaveRoleRequest request, AppDbContext db, CancellationToken ct)
    {
        var name = RequiredName(request.Name);
        if (await db.Roles.AnyAsync(r => r.Name == name, ct)) throw ApiProblemException.Conflict("Role name already in use");
        var permissions = await ResolvePermissionsAsync(request.Permissions, db, ct);

        var role = new Role { Id = Guid.NewGuid(), Name = name, NameAr = Names.Clean(request.NameAr, "nameAr", 100), Description = Describe(request.Description), IsSystem = false };
        foreach (var p in permissions) role.Permissions.Add(new RolePermission { RoleId = role.Id, PermissionId = p.Id, Permission = p });
        db.Roles.Add(role);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/admin/roles/{role.Id}", ToDto(role));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveRoleRequest request, AppDbContext db, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.Permissions).FirstOrDefaultAsync(r => r.Id == id, ct)
                   ?? throw ApiProblemException.NotFound("Role not found");
        if (role.GrantsAllPermissions)
            throw ApiProblemException.Conflict("Administrator role is read-only", "It grants every permission and cannot be edited.");

        var name = RequiredName(request.Name);
        if (role.IsSystem && name != role.Name)
            throw ApiProblemException.Conflict("System roles cannot be renamed", "The clients key behaviour on these role names.");
        if (name != role.Name && await db.Roles.AnyAsync(r => r.Name == name && r.Id != id, ct))
            throw ApiProblemException.Conflict("Role name already in use");

        var permissions = await ResolvePermissionsAsync(request.Permissions, db, ct);
        role.Name = name;
        role.Description = Describe(request.Description);
        role.NameAr = Names.Clean(request.NameAr, "nameAr", 100);
        var wanted = permissions.Select(p => p.Id).ToHashSet();
        db.RolePermissions.RemoveRange(role.Permissions.Where(p => !wanted.Contains(p.PermissionId)));
        foreach (var p in permissions.Where(p => role.Permissions.All(x => x.PermissionId != p.Id)))
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = p.Id });
        await db.SaveChangesAsync(ct);

        return Results.Ok(ToDto(await Query(db).FirstAsync(r => r.Id == id, ct)));
    }

    private static async Task<IResult> DeleteAsync(Guid id, AppDbContext db, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.Users).FirstOrDefaultAsync(r => r.Id == id, ct)
                   ?? throw ApiProblemException.NotFound("Role not found");
        if (role.IsSystem) throw ApiProblemException.Conflict("System roles cannot be deleted");
        if (role.Users.Count > 0)
            throw ApiProblemException.Conflict("Role is in use", $"{role.Users.Count} user(s) hold this role. Remove it from them first.");
        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<List<Permission>> ResolvePermissionsAsync(IReadOnlyList<string>? names, AppDbContext db, CancellationToken ct)
    {
        var wanted = (names ?? []).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct().ToList();
        var permissions = await db.Permissions.Where(p => wanted.Contains(p.Name)).ToListAsync(ct);
        var missing = wanted.Except(permissions.Select(p => p.Name)).ToList();
        if (missing.Count > 0)
            throw ApiProblemException.Validation("permissions", $"Unknown permission(s): {string.Join(", ", missing)}.");
        return permissions;
    }

    private static string RequiredName(string? name)
    {
        var n = name?.Trim();
        if (string.IsNullOrEmpty(n)) throw ApiProblemException.Validation("name", "Name is required.");
        if (n.Length > 100) throw ApiProblemException.Validation("name", "Name must be at most 100 characters.");
        return n;
    }

    private static string? Describe(string? d)
    {
        var v = d?.Trim();
        return string.IsNullOrEmpty(v) ? null : v.Length > 500 ? v[..500] : v;
    }

    public static RoleDto ToDto(Role r) => new(
        r.Id, r.Name, r.Description, r.GrantsAllPermissions, r.IsSystem,
        r.Permissions.Select(p => p.Permission.Name).OrderBy(n => n).ToList(),
        r.Users.Count, r.NameAr);
}
