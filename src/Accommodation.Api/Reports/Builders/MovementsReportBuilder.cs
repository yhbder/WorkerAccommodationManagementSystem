using Accommodation.Api.Infrastructure;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Movements;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>Accommodation movements in a period: who moved where, who asked, who approved and when it was executed.</summary>
public sealed class MovementsReportBuilder(AppDbContext db, BuildingScope scope) : IReportBuilder
{
    public string Name => "movements";
    public string Title => "Movements";
    public string Description => "Reservations, check-ins, transfers, check-outs and move-outs with their request, approval and execution trail.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("from", "date", false, "Movements requested on or after this date (yyyy-MM-dd)."),
        new("to", "date", false, "Movements requested on or before this date (yyyy-MM-dd)."),
        new("buildingCode", "string", false, "Only movements touching this building."),
        new("type", "MovementType", false, "Reservation, CheckIn, Transfer, CheckOut or MoveOut."),
        new("status", "MovementStatus", false, "Requested, Approved, Rejected, Executed, Cancelled or Expired."),
        new("employerCode", "string", false, "Only workers of this employer.")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Movements.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var from = r.Date("from");
        var to = r.Date("to");
        var code = r.Text("buildingCode");
        var type = r.Enum<MovementType>("type");
        var status = r.Enum<MovementStatus>("status");
        var employer = r.Text("employerCode");
        if (code is not null && !scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");

        var q = Query(db, scope);
        if (code is not null) q = q.Where(m => (m.FromBed != null && m.FromBed.Room.Building.Code == code) || (m.ToBed != null && m.ToBed.Room.Building.Code == code));
        if (type is { } t) q = q.Where(m => m.Type == t);
        if (status is { } s) q = q.Where(m => m.Status == s);
        if (employer is not null) q = q.Where(m => m.Worker.Employer.Code == employer);
        if (from is { } f) { var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(m => m.RequestedAt >= start); }
        if (to is { } e) { var end = new DateTimeOffset(e.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); q = q.Where(m => m.RequestedAt < end); }
        // Sorted here, not in SQL: a sort over these wide joined rows made SQL Server reserve a 334 MB memory grant
        // for a 4,500-row report (14 MB used), which starved every other query on a small instance.
        var items = (await q.ToListAsync(ct)).OrderByDescending(m => m.RequestedAt).ToList();

        var filters = new List<string>();
        if (from is not null || to is not null)
            filters.Add(from is null ? $"until {to:yyyy-MM-dd}" : to is null ? $"from {from:yyyy-MM-dd}" : $"{from:yyyy-MM-dd} – {to:yyyy-MM-dd}");
        if (code is not null) filters.Add($"building {code}");
        if (type is not null) filters.Add($"type {type}");
        if (status is not null) filters.Add($"status {status}");
        if (employer is not null) filters.Add($"employer {employer}");

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = filters.Count == 0 ? "All movements in scope" : string.Join(", ", filters),
            FileStem = "movements" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        doc.Facts.Add(new("Movements", items.Count.ToString()));
        doc.Facts.Add(new("Check-ins", items.Count(m => m.Type == MovementType.CheckIn).ToString()));
        doc.Facts.Add(new("Transfers", items.Count(m => m.Type == MovementType.Transfer).ToString()));
        doc.Facts.Add(new("Check-outs / move-outs", items.Count(m => m.Type is MovementType.CheckOut or MovementType.MoveOut).ToString()));
        doc.Facts.Add(new("Reservations", items.Count(m => m.Type == MovementType.Reservation).ToString()));
        doc.Facts.Add(new("Awaiting approval", items.Count(m => m.Status == MovementStatus.Requested).ToString()));
        doc.Facts.Add(new("Over contract", items.Count(m => m.OverContract).ToString()));

        var section = new ReportSection { Title = "Movements", Columns = Columns };
        foreach (var m in items) section.Rows.Add(Row(m));
        doc.Sections.Add(section);
        return doc;
    }

    internal static IQueryable<Movement> Query(AppDbContext db, BuildingScope scope)
    {
        var q = db.Movements.AsNoTracking()
            .Include(m => m.Worker).ThenInclude(w => w.Employer)
            .Include(m => m.FromBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
            .Include(m => m.ToBed).ThenInclude(b => b!.Room).ThenInclude(r => r.Building)
            .AsQueryable();
        if (scope.All) return q;
        var codes = scope.Codes;
        return q.Where(m => (m.FromBed != null && codes.Contains(m.FromBed.Room.Building.Code))
                            || (m.ToBed != null && codes.Contains(m.ToBed.Room.Building.Code)));
    }

    internal static readonly IReadOnlyList<ReportColumn> Columns =
    [
        new("Number", Width: 1.1), new("Requested", Width: 1.3, Format: "yyyy-MM-dd HH:mm"), new("Type", Width: 0.9),
        new("Employee no.", Width: 1.0), new("Worker", Width: 1.6), new("Employer", Width: 1.4),
        new("From", Width: 1.1), new("To", Width: 1.1), new("Status", Width: 0.9),
        new("Requested by", Width: 1.2), new("Decided by", Width: 1.2), new("Executed", Width: 1.3, Format: "yyyy-MM-dd HH:mm"),
        new("Over contract", ReportAlign.Center, 0.8), new("Reason", Width: 2.0)
    ];

    internal static object?[] Row(Movement m) =>
    [
        m.Number, m.RequestedAt, m.Type, m.Worker.EmployeeNumber, Names.Of(m.Worker.FullName, m.Worker.FullNameAr), Names.Of(m.Worker.Employer.Name, m.Worker.Employer.NameAr),
        m.FromLocation, m.ToLocation, m.Status, m.RequestedByName, m.DecidedByName, m.ExecutedAt,
        m.OverContract ? "Yes" : "", m.ExceptionReason is null ? m.Reason : $"{m.Reason} (exception: {m.ExceptionReason})"
    ];
}
