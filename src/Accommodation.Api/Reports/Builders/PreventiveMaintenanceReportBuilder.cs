using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Endpoints;
using Accommodation.Contracts.Maintenance;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>
/// Preventive maintenance: the plans in scope with their next due dates, then every visit in the selected
/// due-date window with its outcome, checklist progress and any corrective request it raised.
/// Same filters as the occurrences list endpoint.
/// </summary>
public sealed class PreventiveMaintenanceReportBuilder(AppDbContext db, BuildingScope scope, LookupService lookups) : IReportBuilder
{
    public string Name => "preventive-maintenance";
    public string Title => "Preventive maintenance";
    public string Description => "Plans with next due date, and scheduled visits with status, overdue flag, checklist progress, technician and raised requests.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("buildingCode", "string", false, "Limit to one building code."),
        new("status", "PreventiveOccurrenceStatus", false, "Scheduled, InProgress, Completed or Skipped."),
        new("overdue", "bool", false, "true = only open visits past their due time."),
        new("technicianId", "guid", false, "Only visits assigned to this technician."),
        new("from", "date", false, "Visits due on or after this date (yyyy-MM-dd)."),
        new("to", "date", false, "Visits due on or before this date (yyyy-MM-dd).")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Maintenance.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var code = r.Text("buildingCode");
        var status = r.Enum<PreventiveOccurrenceStatus>("status");
        var overdue = r.Bool("overdue");
        var technicianId = r.Guid("technicianId");
        var from = r.Date("from");
        var to = r.Date("to");

        if (code is not null && !scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");

        var plans = db.PreventivePlans.AsNoTracking()
            .Include(p => p.Building).Include(p => p.Room).Include(p => p.Technician)
            .AsQueryable();
        if (!scope.All) plans = plans.Where(p => scope.Codes.Contains(p.Building.Code));
        if (code is not null) plans = plans.Where(p => p.Building.Code == code);
        if (technicianId is { } planTech) plans = plans.Where(p => p.TechnicianId == planTech);

        var planRows = await plans.OrderBy(p => p.Building.Code).ThenBy(p => p.NextDueAt).ThenBy(p => p.Title)
            .Select(p => new
            {
                Plan = p,
                Open = p.Occurrences.Count(o => o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress),
                Completed = p.Occurrences.Count(o => o.Status == PreventiveOccurrenceStatus.Completed)
            })
            .ToListAsync(ct);

        var visits = db.PreventiveOccurrences.AsNoTracking()
            .Include(o => o.Plan).ThenInclude(p => p.Building)
            .Include(o => o.Plan).ThenInclude(p => p.Room)
            .Include(o => o.Technician)
            .Include(o => o.MaintenanceRequest)
            .AsQueryable();
        if (!scope.All) visits = visits.Where(o => scope.Codes.Contains(o.Plan.Building.Code));
        if (code is not null) visits = visits.Where(o => o.Plan.Building.Code == code);
        if (status is { } s) visits = visits.Where(o => o.Status == s);
        if (technicianId is { } t) visits = visits.Where(o => o.TechnicianId == t);
        if (overdue == true)
            visits = visits.Where(o => (o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress) && o.DueAt < r.Now);
        if (from is { } f) { var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); visits = visits.Where(o => o.DueAt >= start); }
        if (to is { } tt) { var end = new DateTimeOffset(tt.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); visits = visits.Where(o => o.DueAt < end); }

        var items = await visits.OrderBy(o => o.Status).ThenBy(o => o.DueAt).ToListAsync(ct);

        var filters = new List<string>();
        if (code is not null) filters.Add($"building {code}");
        if (status is not null) filters.Add($"status {status}");
        if (overdue == true) filters.Add("overdue only");
        if (technicianId is not null) filters.Add("one technician");
        if (from is not null || to is not null)
            filters.Add(from is null ? $"due until {to:yyyy-MM-dd}" : to is null ? $"due from {from:yyyy-MM-dd}" : $"due {from:yyyy-MM-dd} – {to:yyyy-MM-dd}");

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = filters.Count == 0 ? "All plans and visits in scope" : string.Join(", ", filters),
            FileStem = "preventive-maintenance" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };

        var open = items.Count(o => o.IsOpen);
        var overdueCount = items.Count(o => PreventiveMaintenanceEndpoints.IsOverdue(o, r.Now));
        var completed = items.Where(o => o.Status == PreventiveOccurrenceStatus.Completed).ToList();
        var onTime = completed.Count(o => o.CompletedAt is { } done && done <= o.DueAt.AddDays(1));   // same day as due counts as on time
        doc.Facts.Add(new("Active plans", planRows.Count(x => x.Plan.IsActive).ToString()));
        doc.Facts.Add(new("Visits", items.Count.ToString()));
        doc.Facts.Add(new("Open", open.ToString()));
        doc.Facts.Add(new("Overdue", overdueCount.ToString()));
        doc.Facts.Add(new("Completed", completed.Count.ToString()));
        doc.Facts.Add(new("Skipped", items.Count(o => o.Status == PreventiveOccurrenceStatus.Skipped).ToString()));
        doc.Facts.Add(new("Completed on time", completed.Count == 0 ? "–" : $"{onTime * 100 / completed.Count} %"));

        var categories = await lookups.NamesAsync(LookupKind.MaintenanceCategory, ct);
        var planSection = new ReportSection
        {
            Title = "Plans",
            Columns =
            [
                new("Plan", Width: 2.2), new("Building", Width: 0.8), new("Room / asset", Width: 1.0), new("Category", Width: 0.9),
                new("Frequency", Width: 1.0), new("Next due", Width: 1.2, Format: "yyyy-MM-dd"), new("Technician", Width: 1.1),
                new("Active", ReportAlign.Center, 0.6), new("Open", ReportAlign.Right, 0.5), new("Completed", ReportAlign.Right, 0.8)
            ]
        };
        foreach (var x in planRows)
            planSection.Rows.Add([x.Plan.Title, x.Plan.Building.Code, x.Plan.Room?.Number ?? x.Plan.AssetTag, categories.GetValueOrDefault(x.Plan.Category, x.Plan.Category),
                FrequencyText(x.Plan.Frequency, x.Plan.Interval), x.Plan.NextDueAt, Names.OrNull(x.Plan.Technician?.FullName, x.Plan.Technician?.FullNameAr),
                x.Plan.IsActive ? "Yes" : "No", x.Open, x.Completed]);
        doc.Sections.Add(planSection);

        var visitSection = new ReportSection
        {
            Title = "Visits",
            Columns =
            [
                new("Plan", Width: 2.0), new("Building", Width: 0.8), new("Room / asset", Width: 1.0), new("Category", Width: 0.9),
                new("Due", Width: 1.2, Format: "yyyy-MM-dd HH:mm"), new("Status", Width: 0.9), new("Overdue", ReportAlign.Center, 0.7),
                new("Technician", Width: 1.1), new("Completed", Width: 1.2, Format: "yyyy-MM-dd HH:mm"), new("By", Width: 1.0),
                new("Checklist", ReportAlign.Center, 0.7), new("Request", Width: 1.0), new("Notes", Width: 2.4)
            ]
        };
        foreach (var o in items)
            visitSection.Rows.Add([o.Plan.Title, o.Plan.Building.Code, o.Plan.Room?.Number ?? o.Plan.AssetTag, categories.GetValueOrDefault(o.Plan.Category, o.Plan.Category),
                o.DueAt, o.Status, PreventiveMaintenanceEndpoints.IsOverdue(o, r.Now) ? "Yes" : "", Names.OrNull(o.Technician?.FullName, o.Technician?.FullNameAr),
                o.CompletedAt, o.CompletedByName, o.Checklist.Count == 0 ? "" : $"{o.Checklist.Count(c => c.Done)}/{o.Checklist.Count}",
                o.MaintenanceRequest?.Number, o.Notes]);
        doc.Sections.Add(visitSection);
        return doc;
    }

    private static string FrequencyText(PreventiveFrequency f, int interval)
    {
        var name = f switch
        {
            PreventiveFrequency.Daily => "Daily",
            PreventiveFrequency.Weekly => "Weekly",
            PreventiveFrequency.Monthly => "Monthly",
            PreventiveFrequency.Quarterly => "Quarterly",
            PreventiveFrequency.SemiAnnual => "Every 6 months",
            PreventiveFrequency.Annual => "Yearly",
            _ => f.ToString()
        };
        return interval > 1 ? $"{name} × {interval}" : name;
    }
}
