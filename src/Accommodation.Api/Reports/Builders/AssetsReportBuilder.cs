using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Endpoints;
using Accommodation.Contracts.Assets;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>The asset register with location, state, purchase and warranty data, and the repair history per asset.</summary>
public sealed class AssetsReportBuilder(AppDbContext db, BuildingScope scope, TimeProvider clock, LookupService lookups) : IReportBuilder
{
    public string Name => "assets";
    public string Title => "Asset register";
    public string Description => "Equipment per building and room with status, purchase cost, warranty and the cost of corrective maintenance done on it.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("buildingCode", "string", false, "Limit to one building code."),
        new("category", "AssetCategory", false, "Furniture, Appliance, Electrical, Plumbing, HVAC, Safety or Other."),
        new("status", "AssetStatus", false, "InService, UnderMaintenance, OutOfService or Disposed."),
        new("includeDisposed", "bool", false, "true = include disposed assets (ignored when a status is given).")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Assets.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var code = r.Text("buildingCode");
        var category = r.Enum<AssetCategory>("category");
        var status = r.Enum<AssetStatus>("status");
        var includeDisposed = r.Bool("includeDisposed") == true;

        var q = db.Assets.AsNoTracking().Include(a => a.Building).Include(a => a.Room).Include(a => a.Bed).AsQueryable();
        if (!scope.All) q = q.Where(a => scope.Codes.Contains(a.Building.Code));
        if (code is not null)
        {
            if (!scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(a => a.Building.Code == code);
        }
        if (category is { } c) q = q.Where(a => a.Category == c);
        if (status is { } s) q = q.Where(a => a.Status == s);
        else if (!includeDisposed) q = q.Where(a => a.Status != AssetStatus.Disposed);

        // Sorted here, not in SQL: the sort over the joined rows cost a 74 MB memory grant per report (4 MB used).
        var items = (await q.ToListAsync(ct))
            .OrderBy(a => a.Building.Code, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Room?.Number ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Tag, StringComparer.OrdinalIgnoreCase).ToList();
        var dtos = await AssetEndpoints.ToDtosAsync(items, db, clock, ct);

        var filters = new List<string>();
        if (code is not null) filters.Add($"building {code}");
        if (category is not null) filters.Add($"category {category}");
        if (status is not null) filters.Add($"status {status}");
        else if (includeDisposed) filters.Add("including disposed");

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = filters.Count == 0 ? "All assets in scope" : string.Join(", ", filters),
            FileStem = "assets" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        doc.Facts.Add(new("Assets", dtos.Count.ToString()));
        doc.Facts.Add(new("In service", dtos.Count(a => a.Status == AssetStatus.InService).ToString()));
        doc.Facts.Add(new("Under maintenance", dtos.Count(a => a.Status == AssetStatus.UnderMaintenance).ToString()));
        doc.Facts.Add(new("Out of service", dtos.Count(a => a.Status == AssetStatus.OutOfService).ToString()));
        doc.Facts.Add(new("Under warranty", dtos.Count(a => a.UnderWarranty).ToString()));
        doc.Facts.Add(new("Purchase value", dtos.Sum(a => a.PurchaseCost ?? 0).ToString("#,##0.00")));
        doc.Facts.Add(new("Repair cost to date", dtos.Sum(a => a.RepairCost).ToString("#,##0.00")));

        var section = new ReportSection
        {
            Title = "Assets",
            Columns =
            [
                new("Tag", Width: 1.1), new("Name", Width: 1.8), new("Category", Width: 0.8), new("Building", Width: 0.7), new("Room", Width: 0.6), new("Bed", Width: 0.5),
                new("Status", Width: 1.0), new("Serial", Width: 1.1), new("Make / model", Width: 1.3),
                new("Purchased", Width: 0.9, Format: "yyyy-MM-dd"), new("Purchase cost", ReportAlign.Right, 0.9, "#,##0.00"), new("Warranty end", Width: 0.9, Format: "yyyy-MM-dd"),
                new("Requests", ReportAlign.Right, 0.7), new("Open", ReportAlign.Right, 0.5), new("Repair cost", ReportAlign.Right, 0.9, "#,##0.00")
            ]
        };
        var makes = await lookups.NamesAsync(LookupKind.AssetManufacturer, ct);
        var models = await lookups.NamesAsync(LookupKind.AssetModel, ct);
        foreach (var a in dtos)
            section.Rows.Add([a.Tag, a.DisplayName, a.Category, a.BuildingCode, a.RoomNumber, a.BedCode, a.Status, a.SerialNumber,
                string.Join(" ", new[] { a.Manufacturer is null ? null : makes.GetValueOrDefault(a.Manufacturer, a.Manufacturer), a.Model is null ? null : models.GetValueOrDefault(a.Model, a.Model) }.Where(x => x is not null)), a.PurchaseDate, a.PurchaseCost, a.WarrantyEnd,
                a.TotalRequests, a.OpenRequests, a.RepairCost]);
        doc.Sections.Add(section);
        return doc;
    }
}
