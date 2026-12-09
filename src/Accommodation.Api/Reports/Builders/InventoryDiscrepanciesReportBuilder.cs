using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>Submitted inventory counts and every bed whose observed state differed from the expected one.</summary>
public sealed class InventoryDiscrepanciesReportBuilder(AppDbContext db, BuildingScope scope) : IReportBuilder
{
    public string Name => "inventory-discrepancies";
    public string Title => "Inventory discrepancies";
    public string Description => "Inventory reports in a period (or one report) with their discrepancy lines.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("reportId", "guid", false, "One inventory report; other filters are ignored."),
        new("buildingCode", "string", false, "Limit to one building code."),
        new("from", "date", false, "Counted on or after this date (yyyy-MM-dd)."),
        new("to", "date", false, "Counted on or before this date (yyyy-MM-dd)."),
        new("unresolvedOnly", "bool", false, "true = only reports that still have unresolved discrepancies.")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Inventory.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var reportId = r.Guid("reportId");
        var code = r.Text("buildingCode");
        var from = r.Date("from");
        var to = r.Date("to");
        var unresolvedOnly = r.Bool("unresolvedOnly") == true;

        var q = db.InventoryReports.AsNoTracking().Include(x => x.Building).Include(x => x.Room).AsQueryable();
        if (!scope.All) q = q.Where(x => scope.Codes.Contains(x.Building.Code));
        if (reportId is { } id)
        {
            q = q.Where(x => x.Id == id);
        }
        else
        {
            if (code is not null)
            {
                if (!scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");
                q = q.Where(x => x.Building.Code == code);
            }
            if (from is { } f) { var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(x => x.CountedAt >= start); }
            if (to is { } t) { var end = new DateTimeOffset(t.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(x => x.CountedAt < end); }
            if (unresolvedOnly) q = q.Where(x => !x.Resolved);
        }

        var reports = await q.OrderByDescending(x => x.CountedAt).Take(1000).ToListAsync(ct);
        if (reportId is not null && reports.Count == 0) throw ApiProblemException.NotFound("Inventory report not found");

        var ids = reports.Select(x => x.Id).ToList();
        var lines = await db.InventoryReportLines.AsNoTracking().Include(l => l.MaintenanceRequest)
            .Where(l => ids.Contains(l.ReportId) && (l.Discrepancy != DiscrepancyKind.None || l.ExpectedStatus != l.ObservedStatus))
            .Join(db.Beds.Include(b => b.Room), l => l.BedId, b => b.Id, (l, b) => new { Line = l, Bed = b })
            .ToListAsync(ct);
        var byReport = reports.ToDictionary(x => x.Id);

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = reportId is not null ? "Single inventory report" : code is null ? "All buildings in scope" : $"Building {code}",
            FileStem = "inventory-discrepancies" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        doc.Facts.Add(new("Inventory reports", reports.Count.ToString()));
        doc.Facts.Add(new("Beds counted", reports.Sum(x => x.BedsCounted).ToString()));
        doc.Facts.Add(new("Discrepancies", reports.Sum(x => x.Discrepancies).ToString()));
        doc.Facts.Add(new("Unresolved reports", reports.Count(x => !x.Resolved).ToString()));

        var summary = new ReportSection
        {
            Title = "Inventory reports",
            Columns =
            [
                new("Counted at", Width: 1.3, Format: "yyyy-MM-dd HH:mm"), new("Building", Width: 0.8), new("Room", Width: 0.7), new("Counted by", Width: 1.4),
                new("Beds", ReportAlign.Right, 0.6), new("Discrepancies", ReportAlign.Right, 1), new("Resolved", ReportAlign.Center, 0.8), new("Note", Width: 2.4)
            ]
        };
        foreach (var x in reports)
            summary.Rows.Add([x.CountedAt, x.Building.Code, x.Room?.Number ?? "whole building", x.CountedByName, x.BedsCounted, x.Discrepancies, x.Resolved ? "Yes" : "No", x.ResolutionNote ?? x.Note]);
        doc.Sections.Add(summary);

        var detail = new ReportSection
        {
            Title = "Discrepancy lines",
            Columns =
            [
                new("Counted at", Width: 1.3, Format: "yyyy-MM-dd HH:mm"), new("Building", Width: 0.8), new("Room", Width: 0.7), new("Bed", Width: 0.5),
                new("Expected", Width: 1.1), new("Observed", Width: 1.1), new("Discrepancy", Width: 1.8), new("Observed worker", Width: 1.1), new("Note", Width: 2),
                // How the office closed the line: the action, who took it and when, the request it opened, and the resolution note.
                new("Resolution", Width: 1.1), new("Resolved by", Width: 1.2), new("Resolved at", Width: 1.3, Format: "yyyy-MM-dd HH:mm"), new("Request", Width: 1.0), new("Resolution note", Width: 2)
            ]
        };
        foreach (var x in lines.OrderByDescending(x => byReport[x.Line.ReportId].CountedAt).ThenBy(x => x.Bed.Room.Number).ThenBy(x => x.Bed.Code))
        {
            var rep = byReport[x.Line.ReportId];
            detail.Rows.Add([rep.CountedAt, rep.Building.Code, x.Bed.Room.Number, x.Bed.Code, x.Line.ExpectedStatus, x.Line.ObservedStatus,
                x.Line.Discrepancy, x.Line.ObservedWorkerEmployeeNumber, x.Line.Note,
                x.Line.Resolved ? (object?)x.Line.ResolutionAction ?? "Resolved" : "Open", x.Line.ResolvedByName, x.Line.ResolvedAt, x.Line.MaintenanceRequest?.Number, x.Line.ResolutionNote]);
        }
        doc.Sections.Add(detail);
        return doc;
    }
}
