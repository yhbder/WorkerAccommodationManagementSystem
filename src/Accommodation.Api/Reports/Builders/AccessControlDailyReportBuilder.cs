using Accommodation.Api.Infrastructure;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.AccessControl;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>
/// The security desk's daily list: every grant and revoke raised on a day, per building, with what still waits.
/// In manual mode this is how access gets applied; in API mode it is the audit of what the platform was told.
/// </summary>
public sealed class AccessControlDailyReportBuilder(AppDbContext db, BuildingScope scope) : IReportBuilder
{
    public string Name => "access-control-daily";
    public string Title => "Daily access grants and revokes";
    public string Description => "Access-control commands raised on a day (default today) per building: grants and revokes with their status, for the security desk to apply and confirm.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("date", "date", false, "The day the commands were raised (yyyy-MM-dd, default today)."),
        new("buildingCode", "string", false, "Limit to one building code."),
        new("openOnly", "bool", false, "true = only commands still pending or failed.")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["AccessControl.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var day = r.Date("date") ?? DateOnly.FromDateTime(r.Now.UtcDateTime);
        var code = r.Text("buildingCode");
        var openOnly = r.Bool("openOnly") == true;
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = start.AddDays(1);

        var q = db.AccessCommands.AsNoTracking().Include(c => c.Worker).Include(c => c.AccessGroup).ThenInclude(g => g.Building).Include(c => c.Movement)
            .Where(c => c.CreatedAt >= start && c.CreatedAt < end);
        if (!scope.All) q = q.Where(c => c.AccessGroup.Building == null || scope.Codes.Contains(c.AccessGroup.Building.Code));
        if (code is not null)
        {
            if (!scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");
            q = q.Where(c => c.AccessGroup.Building != null && c.AccessGroup.Building.Code == code);
        }
        if (openOnly) q = q.Where(c => c.Status == AccessCommandStatus.Pending || c.Status == AccessCommandStatus.Failed);
        var items = await q.OrderBy(c => c.AccessGroup.Building == null ? "" : c.AccessGroup.Building.Code).ThenBy(c => c.Type).ThenBy(c => c.CreatedAt).ToListAsync(ct);
        var settings = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct);

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = $"{day:yyyy-MM-dd}{(code is null ? "" : $", building {code}")}{(openOnly ? ", open only" : "")} — mode: {settings?.AccessControlMode ?? AccessControlMode.Manual}",
            FileStem = $"access-control-daily-{day:yyyyMMdd}" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        doc.Facts.Add(new("Commands", items.Count.ToString()));
        doc.Facts.Add(new("Grants", items.Count(c => c.Type == AccessCommandType.Grant).ToString()));
        doc.Facts.Add(new("Revokes", items.Count(c => c.Type == AccessCommandType.Revoke).ToString()));
        doc.Facts.Add(new("Still to do", items.Count(c => c.IsOpen).ToString()));
        doc.Facts.Add(new("Done by hand", items.Count(c => c.Status == AccessCommandStatus.ManuallyCompleted).ToString()));
        doc.Facts.Add(new("Confirmed by platform", items.Count(c => c.Status == AccessCommandStatus.Confirmed).ToString()));

        foreach (var kind in new[] { AccessCommandType.Grant, AccessCommandType.Revoke })
        {
            var section = new ReportSection
            {
                Title = kind == AccessCommandType.Grant ? "Grants" : "Revokes",
                Columns =
                [
                    new("Building", Width: 0.7), new("Group", Width: 1.0), new("Employee no.", Width: 0.9), new("Worker", Width: 1.6),
                    new("Trigger", Width: 0.9), new("Movement", Width: 1.0), new("Raised", Width: 1.2, Format: "yyyy-MM-dd HH:mm"),
                    new("Status", Width: 1.1), new("Completed", Width: 1.2, Format: "yyyy-MM-dd HH:mm"), new("By", Width: 1.1), new("Note / error", Width: 2.0)
                ]
            };
            foreach (var c in items.Where(c => c.Type == kind))
                section.Rows.Add([c.AccessGroup.Building?.Code, c.AccessGroup.Code, c.Worker.EmployeeNumber, Names.Of(c.Worker.FullName, c.Worker.FullNameAr), c.Trigger, c.Movement?.Number,
                    c.CreatedAt, c.Status, c.CompletedAt, c.CompletedByName, c.CompletionNote ?? c.LastError]);
            doc.Sections.Add(section);
        }
        return doc;
    }
}
