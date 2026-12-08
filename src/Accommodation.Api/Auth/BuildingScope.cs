using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Auth;

/// <summary>
/// Building-level data scope. Every query that returns building-bound data goes through
/// <see cref="Apply"/>; every single-record access goes through <see cref="EnsureAsync"/>.
/// The scope comes from the token's "building" claims ("*" = everything).
/// </summary>
public sealed class BuildingScope(IHttpContextAccessor accessor, AppDbContext db)
{
    private System.Security.Claims.ClaimsPrincipal? _actingAs;
    private System.Security.Claims.ClaimsPrincipal User => _actingAs ?? accessor.HttpContext?.User ?? new();

    /// <summary>Scopes work done outside a request (scheduled reports) to the given user; null returns to the request's user.</summary>
    public void ActAs(System.Security.Claims.ClaimsPrincipal? user) => _actingAs = user;

    public bool All => User.HasAllBuildings();
    public IReadOnlyList<string> Codes => User.Buildings();

    public IQueryable<Building> Apply(IQueryable<Building> query) =>
        All ? query : query.Where(b => Codes.Contains(b.Code));

    public bool Allows(string buildingCode) => User.InBuilding(buildingCode);

    /// <summary>Returns the building if the caller may see it; null when it does not exist or is out of scope.</summary>
    public async Task<Building?> FindAsync(Guid buildingId, CancellationToken ct)
    {
        var building = await db.Buildings.FirstOrDefaultAsync(b => b.Id == buildingId, ct);
        return building is null || !Allows(building.Code) ? null : building;
    }

    /// <summary>Throws a 403 problem when the building exists but is outside the caller's scope.</summary>
    public async Task<Building> EnsureAsync(Guid buildingId, CancellationToken ct)
    {
        // Tracked on purpose: endpoints hang this instance on the entity they return, and an untracked instance
        // reached from a tracked one is saved as a modified row (every column) by any later SaveChanges.
        var building = await db.Buildings.FirstOrDefaultAsync(b => b.Id == buildingId, ct)
                       ?? throw new ApiProblemException(StatusCodes.Status404NotFound, "Building not found");
        if (!Allows(building.Code))
            throw new ApiProblemException(StatusCodes.Status403Forbidden, "Building outside your scope",
                $"Building {building.Code} is not assigned to you.");
        return building;
    }
}
