using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Employers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Reports.Builders;

/// <summary>Employer contracts with their period, state and contracted beds against the employer's actual use.</summary>
public sealed class ContractsReportBuilder(AppDbContext db, ContractService contracts) : IReportBuilder
{
    public string Name => "contracts";
    public string Title => "Employer contracts";
    public string Description => "Contracts with period, state, contracted beds and allocated buildings, against each employer's occupied and reserved beds.";
    public IReadOnlyList<ReportParameter> Parameters =>
    [
        new("employerCode", "string", false, "Only this employer's contracts."),
        new("includeInactive", "bool", false, "true = include terminated and expired contracts."),
        new("expiringWithinDays", "int", false, "Only active contracts ending within this many days.")
    ];
    public IReadOnlyList<string> RequiredPermissions => ["Contracts.View"];

    public async Task<ReportDocument> BuildAsync(ReportRequest r, CancellationToken ct)
    {
        var employer = r.Text("employerCode");
        var includeInactive = r.Bool("includeInactive") == true;
        var expiringWithin = ParseInt(r, "expiringWithinDays");
        var today = DateOnly.FromDateTime(r.Now.UtcDateTime);
        var settings = await contracts.SettingsAsync(ct);

        var q = db.EmployerContracts.AsNoTracking().Include(c => c.Employer).Include(c => c.Buildings).ThenInclude(b => b.Building)
            .Include(c => c.Rooms).ThenInclude(r => r.Room).ThenInclude(r => r.Building).AsQueryable();
        if (employer is not null) q = q.Where(c => c.Employer.Code == employer);
        if (!includeInactive) q = q.Where(c => c.IsActive && c.EndDate >= today);
        if (expiringWithin is { } days) { var limit = today.AddDays(days); q = q.Where(c => c.IsActive && c.EndDate >= today && c.EndDate <= limit); }
        var items = await q.OrderBy(c => c.Employer.Name).ThenBy(c => c.EndDate).ToListAsync(ct);
        var caps = await contracts.CapacitiesAsync(items.Select(c => c.EmployerId).Distinct().ToList(), today, ct);

        var filters = new List<string>();
        if (employer is not null) filters.Add($"employer {employer}");
        if (includeInactive) filters.Add("including inactive");
        if (expiringWithin is not null) filters.Add($"expiring within {expiringWithin} days");

        var doc = new ReportDocument
        {
            Title = Title,
            Subtitle = filters.Count == 0 ? "Active contracts" : string.Join(", ", filters),
            FileStem = "contracts" + (employer is null ? "" : $"-{employer}"),
            GeneratedAt = r.Now,
            GeneratedBy = r.User.DisplayName()
        };
        var states = items.ToDictionary(c => c.Id, c => ContractService.StateOf(c, today, settings.ContractExpiryWarningDays));
        doc.Facts.Add(new("Contracts", items.Count.ToString()));
        doc.Facts.Add(new("Expiring soon", states.Values.Count(s => s == ContractState.Expiring).ToString()));
        doc.Facts.Add(new("Contracted beds in force", caps.Values.Sum(c => c.Contracted).ToString()));
        doc.Facts.Add(new("Occupied", caps.Values.Sum(c => c.Occupied).ToString()));
        doc.Facts.Add(new("Reserved", caps.Values.Sum(c => c.Reserved).ToString()));
        doc.Facts.Add(new("Contractual gap", caps.Values.Sum(c => c.Contracted - c.Occupied).ToString()));
        doc.Facts.Add(new("Warning window", $"{settings.ContractExpiryWarningDays} days"));

        var section = new ReportSection
        {
            Title = "Contracts",
            Columns =
            [
                new("Employer", Width: 1.6), new("Code", Width: 0.6), new("Contract", Width: 1.0),
                new("Start", Width: 0.9, Format: "yyyy-MM-dd"), new("End", Width: 0.9, Format: "yyyy-MM-dd"), new("Days left", ReportAlign.Right, 0.7),
                new("State", Width: 0.9), new("Contracted", ReportAlign.Right, 0.8), new("Basis", Width: 1.3), new("Buildings", Width: 0.9),
                new("In force", ReportAlign.Right, 0.7), new("Occupied", ReportAlign.Right, 0.7), new("Reserved", ReportAlign.Right, 0.7), new("Gap", ReportAlign.Right, 0.6),
                new("Notes", Width: 1.6)
            ]
        };
        foreach (var c in items)
        {
            var cap = caps[c.EmployerId];
            section.Rows.Add([Names.Of(c.Employer.Name, c.Employer.NameAr), c.Employer.Code, c.Number, c.StartDate, c.EndDate, c.EndDate.DayNumber - today.DayNumber,
                states[c.Id], c.ContractedBeds, Basis(c), string.Join(", ", c.Buildings.Select(b => b.Building.Code).OrderBy(x => x)),
                cap.Contracted, cap.Occupied, cap.Reserved, cap.Contracted - cap.Occupied, c.Notes]);
        }
        doc.Sections.Add(section);
        return doc;
    }

    /// <summary>"Beds", "10 rooms × 4 beds" or "3 rooms: B1/101, B1/102, B1/103".</summary>
    private static string Basis(EmployerContract c) => c.Unit switch
    {
        ContractUnit.Rooms => $"{c.ContractedRooms} rooms × {c.BedsPerRoom} beds",
        ContractUnit.SpecificRooms => $"{c.ContractedRooms} room(s): {string.Join(", ", c.Rooms.OrderBy(r => r.Room.Building.Code).ThenBy(r => r.Room.Number).Select(r => $"{r.Room.Building.Code}/{r.Room.Number}"))}",
        _ => "Beds"
    };

    internal static int? ParseInt(ReportRequest r, string key)
    {
        var t = r.Text(key);
        if (t is null) return null;
        return int.TryParse(t, out var n) && n >= 0 ? n : throw ApiProblemException.Validation(key, "Expected a whole number of days.");
    }
}
