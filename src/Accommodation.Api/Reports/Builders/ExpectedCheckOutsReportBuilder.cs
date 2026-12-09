using Accommodation.Api.Infrastructure;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>Housed workers whose expected check-out falls within the next N days (past-due dates included while they still hold a bed).</summary>
public sealed class ExpectedCheckOutsReportBuilder(AppDbContext db, BuildingScope scope) : IReportBuilder
{
    public string Name => "expected-check-outs";
    public string Title => "Expected check-outs";
    public string Description => "Housed workers expected to check out within the coming days, with bed, employer and days left; overdue dates are flagged.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("days", "int", false, "Window in days from today (default 30)."),
        new("buildingCode", "string", false, "Only workers housed in this building."),
        new("employerCode", "string", false, "Only workers of this employer.")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Workers.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var days = ContractsReportBuilder.ParseInt(r, "days") ?? 30;
        var code = r.Text("buildingCode");
        var employer = r.Text("employerCode");
        if (code is not null && !scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");
        var today = DateOnly.FromDateTime(r.Now.UtcDateTime);
        var limit = today.AddDays(days);

        var q = db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(x => x.Building).Include(b => b.Worker).ThenInclude(w => w!.Employer)
            .Where(b => b.Worker != null && b.Worker.IsActive && b.Worker.ExpectedCheckOut != null && b.Worker.ExpectedCheckOut <= limit);
        if (!scope.All) q = q.Where(b => scope.Codes.Contains(b.Room.Building.Code));
        if (code is not null) q = q.Where(b => b.Room.Building.Code == code);
        if (employer is not null) q = q.Where(b => b.Worker!.Employer.Code == employer);
        var beds = await q.OrderBy(b => b.Worker!.ExpectedCheckOut).ThenBy(b => b.Room.Building.Code).ThenBy(b => b.Room.Number).ThenBy(b => b.Code).ToListAsync(ct);

        var filters = new List<string> { $"next {days} days" };
        if (code is not null) filters.Add($"building {code}");
        if (employer is not null) filters.Add($"employer {employer}");

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = string.Join(", ", filters),
            FileStem = "expected-check-outs" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        doc.Facts.Add(new("Workers", beds.Count.ToString()));
        doc.Facts.Add(new("Past due", beds.Count(b => b.Worker!.ExpectedCheckOut < today).ToString()));
        doc.Facts.Add(new("Within 7 days", beds.Count(b => b.Worker!.ExpectedCheckOut >= today && b.Worker.ExpectedCheckOut <= today.AddDays(7)).ToString()));
        doc.Facts.Add(new("Beds freed", beds.Count.ToString()));

        var section = new ReportSection
        {
            Title = "Expected check-outs",
            Columns =
            [
                new("Expected", Width: 1.0, Format: "yyyy-MM-dd"), new("Days left", ReportAlign.Right, 0.7), new("Employee no.", Width: 1.0),
                new("Worker", Width: 1.8), new("Employer", Width: 1.6), new("Building", Width: 0.8), new("Room", Width: 0.6), new("Bed", Width: 0.5),
                new("Checked in", Width: 1.0, Format: "yyyy-MM-dd"), new("Phone", Width: 1.0)
            ]
        };
        foreach (var b in beds)
        {
            var w = b.Worker!;
            section.Rows.Add([w.ExpectedCheckOut, w.ExpectedCheckOut!.Value.DayNumber - today.DayNumber, w.EmployeeNumber, Names.Of(w.FullName, w.FullNameAr), Names.Of(w.Employer.Name, w.Employer.NameAr),
                b.Room.Building.Code, b.Room.Number, b.Code, w.CheckedInAt, w.Phone]);
        }
        doc.Sections.Add(section);
        return doc;
    }
}
