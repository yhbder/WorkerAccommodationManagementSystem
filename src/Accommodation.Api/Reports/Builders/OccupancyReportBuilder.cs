using Accommodation.Api.Infrastructure;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>Bed occupancy per building and per floor. Operational capacity = beds − under maintenance − out of service.</summary>
public sealed class OccupancyReportBuilder(AppDbContext db, BuildingScope scope) : IReportBuilder
{
    public string Name => "occupancy";
    public string Title => "Bed occupancy";
    public string Description => "Beds by state per building and floor, with operational capacity and occupancy rate.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("buildingCode", "string", false, "Limit to one building code.")
    ];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var code = r.Text("buildingCode");
        var buildings = scope.Apply(db.Buildings.AsNoTracking().Where(b => b.IsActive));
        if (code is not null)
        {
            if (!scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");
            buildings = buildings.Where(b => b.Code == code);
        }

        var rows = await buildings.OrderBy(b => b.Code).Select(b => new
        {
            b.Code, b.Name, b.NameAr,
            Rooms = b.Rooms.Count,
            Beds = b.Rooms.SelectMany(x => x.Beds).Count(),
            Occupied = b.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.Occupied),
            Available = b.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.Available),
            Reserved = b.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.Reserved),
            Maintenance = b.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.UnderMaintenance),
            OutOfService = b.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.OutOfService)
        }).ToListAsync(ct);

        var codes = rows.Select(x => x.Code).ToList();
        var floors = await db.Floors.AsNoTracking().Where(f => codes.Contains(f.Building.Code))
            .OrderBy(f => f.Building.Code).ThenBy(f => f.Number)
            .Select(f => new
            {
                Building = f.Building.Code, f.Number, f.Name, f.NameAr,
                Rooms = f.Rooms.Count,
                Beds = f.Rooms.SelectMany(x => x.Beds).Count(),
                Occupied = f.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.Occupied),
                Maintenance = f.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.UnderMaintenance),
                OutOfService = f.Rooms.SelectMany(x => x.Beds).Count(x => x.Status == BedStatus.OutOfService)
            }).ToListAsync(ct);

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = code is null ? "All buildings in scope" : $"Building {code}",
            FileStem = code is null ? "occupancy" : $"occupancy-{code}",
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };

        var totalBeds = rows.Sum(x => x.Beds);
        var totalOcc = rows.Sum(x => x.Occupied);
        var operational = totalBeds - rows.Sum(x => x.Maintenance) - rows.Sum(x => x.OutOfService);
        doc.Facts.Add(new("Buildings", rows.Count.ToString()));
        doc.Facts.Add(new("Total beds", totalBeds.ToString()));
        doc.Facts.Add(new("Occupied", totalOcc.ToString()));
        doc.Facts.Add(new("Operational capacity", operational.ToString()));
        doc.Facts.Add(new("Occupancy rate", $"{Rate(totalOcc, operational):0.0} %"));

        var byBuilding = new ReportSection
        {
            Title = "By building",
            Columns =
            [
                new("Code", Width: 0.8), new("Building", Width: 2), new("Rooms", ReportAlign.Right, 0.7), new("Beds", ReportAlign.Right, 0.7),
                new("Occupied", ReportAlign.Right, 0.9), new("Available", ReportAlign.Right, 0.9), new("Reserved", ReportAlign.Right, 0.9),
                new("Maintenance", ReportAlign.Right, 1), new("Out of service", ReportAlign.Right, 1.1),
                new("Operational", ReportAlign.Right, 1), new("Occupancy %", ReportAlign.Right, 1, "0.0")
            ]
        };
        foreach (var b in rows)
        {
            var op = b.Beds - b.Maintenance - b.OutOfService;
            byBuilding.Rows.Add([b.Code, Names.Of(b.Name, b.NameAr), b.Rooms, b.Beds, b.Occupied, b.Available, b.Reserved, b.Maintenance, b.OutOfService, op, Rate(b.Occupied, op)]);
        }
        byBuilding.Footer = ["Total", "", rows.Sum(x => x.Rooms), totalBeds, totalOcc, rows.Sum(x => x.Available), rows.Sum(x => x.Reserved),
            rows.Sum(x => x.Maintenance), rows.Sum(x => x.OutOfService), operational, Rate(totalOcc, operational)];
        doc.Sections.Add(byBuilding);

        var byFloor = new ReportSection
        {
            Title = "By floor",
            Columns =
            [
                new("Building", Width: 0.9), new("Floor", ReportAlign.Right, 0.6), new("Name", Width: 1.6), new("Rooms", ReportAlign.Right, 0.7),
                new("Beds", ReportAlign.Right, 0.7), new("Occupied", ReportAlign.Right, 0.9), new("Operational", ReportAlign.Right, 1), new("Occupancy %", ReportAlign.Right, 1, "0.0")
            ]
        };
        foreach (var f in floors)
        {
            var op = f.Beds - f.Maintenance - f.OutOfService;
            byFloor.Rows.Add([f.Building, f.Number, Names.Of(f.Name, f.NameAr), f.Rooms, f.Beds, f.Occupied, op, Rate(f.Occupied, op)]);
        }
        doc.Sections.Add(byFloor);
        return doc;
    }

    private static decimal Rate(int occupied, int capacity) => capacity <= 0 ? 0 : Math.Round(occupied * 100m / capacity, 1);
}
