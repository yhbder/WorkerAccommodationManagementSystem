using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts;
using Accommodation.Contracts.Dashboard;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Endpoints;

public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapDashboard(this IEndpointRouteBuilder app)
    {
        app.MapGet("api/dashboard/summary", SummaryAsync)
            .WithTags("Dashboard").RequireAuthorization("Dashboard.View")
            .WithSummary("The proposal's indicators. Operational capacity = total beds − under maintenance − out of service.");
        return app;
    }

    private static async Task<IResult> SummaryAsync(string? buildingCode, string? siteCode, Guid? employerId, AppDbContext db, BuildingScope scope, ContractService contracts, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var expiryWindow = (await contracts.SettingsAsync(ct)).ContractExpiryWarningDays;

        var buildings = scope.Apply(db.Buildings.AsNoTracking().Where(b => b.IsActive));
        if (!string.IsNullOrWhiteSpace(buildingCode))
        {
            if (!scope.Allows(buildingCode)) throw ApiProblemException.Forbidden("Building outside your scope");
            buildings = buildings.Where(b => b.Code == buildingCode);
        }
        if (!string.IsNullOrWhiteSpace(siteCode)) buildings = buildings.Where(b => b.Site.Code == siteCode);
        // Employer filter: occupied beds and expected check-outs count that employer's workers only; capacity figures stay per building.
        var byEmployer = employerId is not null;

        var perBuilding = await buildings.OrderBy(b => b.Code).Select(b => new
        {
            b.Id, b.Code, b.Name, b.NameAr,
            Rooms = b.Rooms.Count,
            Total = b.Rooms.SelectMany(r => r.Beds).Count(),
            Occupied = b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.Occupied && (!byEmployer || (x.Worker != null && x.Worker.EmployerId == employerId))),
            Available = b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.Available),
            Maintenance = b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.UnderMaintenance),
            OutOfService = b.Rooms.SelectMany(r => r.Beds).Count(x => x.Status == BedStatus.OutOfService),
            CheckingOut = b.Rooms.SelectMany(r => r.Beds).Count(x => x.Worker != null && x.Worker.ExpectedCheckOut != null
                                                                  && x.Worker.ExpectedCheckOut <= today.AddDays(30) && (!byEmployer || x.Worker.EmployerId == employerId))
        }).ToListAsync(ct);

        var ids = perBuilding.Select(b => b.Id).ToList();
        var open = db.MaintenanceRequests.AsNoTracking()
            .Where(r => ids.Contains(r.BuildingId) && r.Status != MaintenanceStatus.Completed && r.Status != MaintenanceStatus.Cancelled);
        var openCount = await open.CountAsync(ct);
        var overdue = await open.CountAsync(r => r.DueAt < now, ct);

        // Contracts are per employer (not per building); shown unfiltered when the whole estate is in scope.
        var wholeEstate = scope.All && string.IsNullOrWhiteSpace(buildingCode) && string.IsNullOrWhiteSpace(siteCode);
        var employers = db.Employers.AsNoTracking().Where(e => !byEmployer || e.Id == employerId);
        var contracted = wholeEstate ? await employers.SumAsync(e => e.ContractedBeds, ct) : 0;
        var nearingExpiry = wholeEstate
            ? await employers.CountAsync(e => e.ContractEnd != null && e.ContractEnd >= today && e.ContractEnd <= today.AddDays(expiryWindow), ct)
            : 0;

        var total = perBuilding.Sum(b => b.Total);
        var occupied = perBuilding.Sum(b => b.Occupied);
        var maintenance = perBuilding.Sum(b => b.Maintenance);
        var outOfService = perBuilding.Sum(b => b.OutOfService);
        var operational = total - maintenance - outOfService;

        return Results.Ok(new DashboardSummaryDto(
            TotalBuildings: perBuilding.Count,
            TotalRooms: perBuilding.Sum(b => b.Rooms),
            TotalBeds: total,
            OccupiedBeds: occupied,
            AvailableBeds: perBuilding.Sum(b => b.Available),
            ContractedBeds: contracted,
            BedsUnderMaintenance: maintenance,
            OccupancyRate: Rate(occupied, operational),
            ContractsNearingExpiry: nearingExpiry,
            WorkersExpectedToCheckOut: perBuilding.Sum(b => b.CheckingOut),
            OpenMaintenanceRequests: openCount,
            OverdueMaintenanceRequests: overdue,
            OperationalCapacity: operational,
            ContractualGap: wholeEstate ? contracted - occupied : 0,
            Buildings: perBuilding.Select(b => new BuildingOccupancyDto(b.Code, Names.Of(b.Name, b.NameAr), b.Total, b.Occupied,
                Rate(b.Occupied, b.Total - b.Maintenance - b.OutOfService))).ToList(),
            ContractExpiryWarningDays: expiryWindow));
    }

    private static decimal Rate(int occupied, int capacity) =>
        capacity <= 0 ? 0 : Math.Round(occupied * 100m / capacity, 1);
}
