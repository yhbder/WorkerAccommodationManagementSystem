using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Contracts;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>Maintenance requests with the same filters as the list endpoint, plus a reported-at date range.</summary>
public sealed class MaintenanceReportBuilder(AppDbContext db, BuildingScope scope, LookupService lookups) : IReportBuilder
{
    public string Name => "maintenance";
    public string Title => "Maintenance requests";
    public string Description => "Requests with building, room, category, priority, status, SLA and technician; filterable like the list.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("buildingCode", "string", false, "Limit to one building code."),
        new("status", "MaintenanceStatus", false, "New, Assigned, InProgress, OnHold, Completed or Cancelled."),
        new("overdue", "bool", false, "true = only open requests past their due time."),
        new("technicianId", "guid", false, "Only requests assigned to this technician."),
        new("from", "date", false, "Reported on or after this date (yyyy-MM-dd)."),
        new("to", "date", false, "Reported on or before this date (yyyy-MM-dd).")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Maintenance.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var code = r.Text("buildingCode");
        var status = r.Enum<MaintenanceStatus>("status");
        var overdue = r.Bool("overdue");
        var technicianId = r.Guid("technicianId");
        var from = r.Date("from");
        var to = r.Date("to");

        var q = db.MaintenanceRequests.AsNoTracking()
            .Include(x => x.Building).Include(x => x.Room).Include(x => x.Bed).Include(x => x.Technician).Include(x => x.Asset)
            .AsQueryable();
        if (!scope.All) q = q.Where(x => scope.Codes.Contains(x.Building.Code));
        if (code is not null)
        {
            if (!scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(x => x.Building.Code == code);
        }
        if (status is { } s) q = q.Where(x => x.Status == s);
        if (technicianId is { } t) q = q.Where(x => x.TechnicianId == t);
        if (overdue == true) q = q.Where(x => x.Status != MaintenanceStatus.Completed && x.Status != MaintenanceStatus.Cancelled && x.DueAt < r.Now);
        if (from is { } f) { var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(x => x.ReportedAt >= start); }
        if (to is { } tt) { var end = new DateTimeOffset(tt.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(x => x.ReportedAt < end); }

        var items = await q.OrderBy(x => x.Status).ThenBy(x => x.DueAt).ToListAsync(ct);

        var filters = new List<string>();
        if (code is not null) filters.Add($"building {code}");
        if (status is not null) filters.Add($"status {status}");
        if (overdue == true) filters.Add("overdue only");
        if (technicianId is not null) filters.Add("one technician");
        if (from is not null || to is not null) filters.Add($"reported {from:yyyy-MM-dd} – {to:yyyy-MM-dd}".Replace(" – ", from is null ? "until " : to is null ? " onwards" : " – ").Trim());

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = filters.Count == 0 ? "All requests in scope" : string.Join(", ", filters),
            FileStem = "maintenance" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        var categories = await lookups.NamesAsync(LookupKind.MaintenanceCategory, ct);
        var open = items.Count(x => x.IsOpen);
        doc.Facts.Add(new("Requests", items.Count.ToString()));
        doc.Facts.Add(new("Open", open.ToString()));
        doc.Facts.Add(new("Overdue", items.Count(x => Endpoints.Mapping.IsOverdue(x, r.Now)).ToString()));
        doc.Facts.Add(new("Completed", items.Count(x => x.Status == MaintenanceStatus.Completed).ToString()));
        doc.Facts.Add(new("Recorded cost", items.Sum(x => x.Cost ?? 0).ToString("#,##0.00")));

        var section = new ReportSection
        {
            Title = "Requests",
            Columns =
            [
                new("Number", Width: 1.1), new("Building", Width: 0.8), new("Room", Width: 0.6), new("Bed", Width: 0.5),
                new("Asset", Width: 0.9), new("Category", Width: 0.9), new("Priority", Width: 0.8), new("Status", Width: 0.9),
                new("Reported", Width: 1.2, Format: "yyyy-MM-dd HH:mm"), new("Due", Width: 1.2, Format: "yyyy-MM-dd HH:mm"), new("Overdue", ReportAlign.Center, 0.7),
                new("Technician", Width: 1.1), new("Cost", ReportAlign.Right, 0.8, "#,##0.00"), new("Description", Width: 2.6)
            ]
        };
        foreach (var x in items)
            section.Rows.Add([x.Number, x.Building.Code, x.Room?.Number, x.Bed?.Code, x.Asset?.Tag, categories.GetValueOrDefault(x.Category, x.Category), x.Priority, x.Status,
                x.ReportedAt, x.DueAt, Endpoints.Mapping.IsOverdue(x, r.Now) ? "Yes" : "", Names.OrNull(x.Technician?.FullName, x.Technician?.FullNameAr), x.Cost, x.Description]);
        doc.Sections.Add(section);

        // Where requests point at registered equipment, total the repair cost per asset.
        var byAsset = items.Where(x => x.Asset is not null).GroupBy(x => x.AssetId!.Value)
            .OrderByDescending(g => g.Sum(x => x.Cost ?? 0)).ThenBy(g => g.First().Asset!.Tag).ToList();
        if (byAsset.Count > 0)
        {
            var costs = new ReportSection
            {
                Title = "Repair cost by asset",
                Columns =
                [
                    new("Asset", Width: 1.1), new("Name", Width: 2.0), new("Building", Width: 0.8), new("Room", Width: 0.6),
                    new("Requests", ReportAlign.Right, 0.8), new("Open", ReportAlign.Right, 0.6), new("Repair cost", ReportAlign.Right, 1.0, "#,##0.00")
                ]
            };
            foreach (var g in byAsset)
                costs.Rows.Add([g.First().Asset!.Tag, Names.Of(g.First().Asset!.Name, g.First().Asset!.NameAr), g.First().Building.Code, g.First().Room?.Number, g.Count(), g.Count(x => x.IsOpen), g.Sum(x => x.Cost ?? 0)]);
            doc.Sections.Add(costs);
        }
        return doc;
    }
}
