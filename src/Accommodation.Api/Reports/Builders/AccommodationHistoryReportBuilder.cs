using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>One worker's accommodation history: where they are now and every movement they were part of.</summary>
public sealed class AccommodationHistoryReportBuilder(AppDbContext db, BuildingScope scope) : IReportBuilder
{
    public string Name => "accommodation-history";
    public string Title => "Accommodation history";
    public string Description => "A worker's current bed and their complete movement history, newest first.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("employeeNumber", "string", true, "The worker's employee number.")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Movements.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var number = r.Text("employeeNumber") ?? throw ApiProblemException.Validation("employeeNumber", "Employee number is required.");
        var worker = await db.Workers.AsNoTracking().Include(w => w.Employer).FirstOrDefaultAsync(w => w.EmployeeNumber == number, ct)
                     ?? throw ApiProblemException.NotFound("Worker not found");
        var bed = await db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(x => x.Building).FirstOrDefaultAsync(b => b.WorkerId == worker.Id, ct);
        if (bed is not null && !scope.Allows(bed.Room.Building.Code)) throw ApiProblemException.Forbidden("Building outside your scope");
        var held = await db.Beds.AsNoTracking().Include(b => b.Room).ThenInclude(x => x.Building)
            .FirstOrDefaultAsync(b => b.ReservedForWorkerId == worker.Id && b.Status == Contracts.BedStatus.Reserved, ct);

        var items = await MovementsReportBuilder.Query(db, scope).Where(m => m.WorkerId == worker.Id)
            .OrderByDescending(m => m.RequestedAt).ToListAsync(ct);

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = $"{Names.Of(worker.FullName, worker.FullNameAr)} ({worker.EmployeeNumber}) · {Names.Of(worker.Employer.Name, worker.Employer.NameAr)}",
            FileStem = $"accommodation-history-{worker.EmployeeNumber}",
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        doc.Facts.Add(new("Worker", $"{Names.Of(worker.FullName, worker.FullNameAr)} ({worker.EmployeeNumber})"));
        doc.Facts.Add(new("Employer", Names.Of(worker.Employer.Name, worker.Employer.NameAr)));
        doc.Facts.Add(new("Status", worker.IsActive ? "Active" : "Inactive"));
        doc.Facts.Add(new("Current bed", bed is null ? "none" : MovementService.Location(bed)));
        if (held is not null) doc.Facts.Add(new("Reserved bed", $"{MovementService.Location(held)} until {held.ReservedUntil:yyyy-MM-dd HH:mm}"));
        doc.Facts.Add(new("Checked in since", worker.CheckedInAt?.ToString("yyyy-MM-dd") ?? "–"));
        doc.Facts.Add(new("Expected check-out", worker.ExpectedCheckOut?.ToString("yyyy-MM-dd") ?? "–"));
        doc.Facts.Add(new("Movements", items.Count.ToString()));

        var section = new ReportSection { Title = "Movements", Columns = MovementsReportBuilder.Columns };
        foreach (var m in items) section.Rows.Add(MovementsReportBuilder.Row(m));
        doc.Sections.Add(section);
        return doc;
    }
}
