using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Endpoints;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Setup;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>Worker roster with bed assignment. National ID is masked unless the caller holds Workers.ViewSensitive.</summary>
public sealed class WorkersReportBuilder(AppDbContext db, BuildingScope scope, LookupService lookups) : IReportBuilder
{
    public string Name => "workers";
    public string Title => "Worker roster";
    public string Description => "Active workers with employer, building, room and bed. National ID masked without Workers.ViewSensitive.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("buildingCode", "string", false, "Only workers housed in this building."),
        new("employerCode", "string", false, "Only workers of this employer."),
        new("unassignedOnly", "bool", false, "true = only active workers without a bed (whole-estate scope only).")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Workers.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var code = r.Text("buildingCode");
        var employer = r.Text("employerCode");
        var unassignedOnly = r.Bool("unassignedOnly") == true;
        var unmask = r.User.CanViewSensitive();
        if (code is not null && !scope.Allows(code)) throw ApiProblemException.Forbidden("Building outside your scope");

        var beds = db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(x => x.Building).Where(b => b.WorkerId != null);
        if (!scope.All) beds = beds.Where(b => scope.Codes.Contains(b.Room.Building.Code));
        if (code is not null) beds = beds.Where(b => b.Room.Building.Code == code);

        var q = from w in db.Workers.AsNoTracking().Include(w => w.Employer)
                join b in beds on w.Id equals b.WorkerId into bb
                from b in bb.DefaultIfEmpty()
                where w.IsActive && (scope.All && code == null || b != null)
                select new { w, b };
        if (employer is not null) q = q.Where(x => x.w.Employer.Code == employer);
        if (unassignedOnly) q = q.Where(x => x.b == null);

        // Sorted here, not in SQL: the sort over the joined rows cost an 81 MB memory grant per report (8 MB used).
        // Workers without a bed come last (the SQL sort keyed them "~", which the database collation put first, not
        // last as intended); names compare culture-aware but independent of the server's regional settings.
        var rows = (await q.ToListAsync(ct))
            .OrderBy(x => x.b is null)
            .ThenBy(x => x.b?.Room.Building.Code ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.b?.Room.Number ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.w.FullName, StringComparer.InvariantCultureIgnoreCase).ToList();

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = string.Join(", ", new[] { code is null ? null : $"building {code}", employer is null ? null : $"employer {employer}", unassignedOnly ? "unassigned only" : null }
                .Where(s => s is not null)) is { Length: > 0 } s ? s : "All active workers in scope",
            FileStem = "workers" + (code is null ? "" : $"-{code}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        var nationalities = await lookups.NamesAsync(LookupKind.Nationality, ct);
        doc.Facts.Add(new("Workers", rows.Count.ToString()));
        doc.Facts.Add(new("With a bed", rows.Count(x => x.b != null).ToString()));
        doc.Facts.Add(new("Employers", rows.Select(x => x.w.EmployerId).Distinct().Count().ToString()));
        doc.Facts.Add(new("National ID", unmask ? "shown" : "masked"));

        var section = new ReportSection
        {
            Title = "Workers",
            Columns =
            [
                new("Employee no.", Width: 1), new("Name", Width: 1.8), new("Nationality", Width: 1), new("National ID", Width: 1.1),
                new("Employer", Width: 1.6), new("Building", Width: 0.8), new("Room", Width: 0.6), new("Bed", Width: 0.5),
                new("Checked in", Width: 1, Format: "yyyy-MM-dd"), new("Expected check-out", Width: 1.2, Format: "yyyy-MM-dd")
            ]
        };
        foreach (var x in rows)
            section.Rows.Add([x.w.EmployeeNumber, Names.Of(x.w.FullName, x.w.FullNameAr), x.w.Nationality is null ? null : nationalities.GetValueOrDefault(x.w.Nationality, x.w.Nationality), unmask ? x.w.NationalId : Mapping.MaskNationalId(x.w.NationalId),
                Names.Of(x.w.Employer.Name, x.w.Employer.NameAr), x.b?.Room.Building.Code, x.b?.Room.Number, x.b?.Code, x.w.CheckedInAt, x.w.ExpectedCheckOut]);
        doc.Sections.Add(section);
        return doc;
    }
}
