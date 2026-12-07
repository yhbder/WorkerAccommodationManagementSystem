using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;
using Accommodation.Contracts.Employers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Contract arithmetic shared by the contract endpoints, the movement service and the scheduler:
/// the state of a contract, an employer's contracted vs. used beds, and the cached summary on the employer row.
/// </summary>
public sealed class ContractService(AppDbContext db)
{
    /// <summary>The settings row, or the defaults when it has not been created yet (the seeder creates it).</summary>
    public async Task<SystemSettings> SettingsAsync(CancellationToken ct) =>
        await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct) ?? new SystemSettings();

    public static ContractState StateOf(EmployerContract c, DateOnly today, int warnDays)
    {
        if (c.EndDate < today) return ContractState.Expired;
        if (!c.IsActive) return ContractState.Terminated;
        if (c.StartDate > today) return ContractState.Upcoming;
        return c.EndDate.DayNumber - today.DayNumber <= warnDays ? ContractState.Expiring : ContractState.Active;
    }

    /// <summary>Contracted beds in force today against the beds the employer's workers occupy or hold.</summary>
    public readonly record struct Capacity(int Contracted, int Occupied, int Reserved)
    {
        public int Free => Contracted - Occupied - Reserved;
    }

    public async Task<Capacity> CapacityAsync(Guid employerId, DateOnly today, CancellationToken ct)
    {
        var contracted = await db.EmployerContracts
            .Where(c => c.EmployerId == employerId && c.IsActive && c.StartDate <= today && c.EndDate >= today)
            .SumAsync(c => c.ContractedBeds, ct);
        var occupied = await db.Beds.CountAsync(b => b.Status == BedStatus.Occupied && b.Worker != null && b.Worker.EmployerId == employerId, ct);
        var reserved = await db.Beds.CountAsync(b => b.Status == BedStatus.Reserved && b.ReservedForWorker != null && b.ReservedForWorker.EmployerId == employerId, ct);
        return new Capacity(contracted, occupied, reserved);
    }

    /// <summary>Capacities of several employers in one pass (for lists).</summary>
    public async Task<Dictionary<Guid, Capacity>> CapacitiesAsync(IReadOnlyCollection<Guid> employerIds, DateOnly today, CancellationToken ct)
    {
        var contracted = await db.EmployerContracts
            .Where(c => employerIds.Contains(c.EmployerId) && c.IsActive && c.StartDate <= today && c.EndDate >= today)
            .GroupBy(c => c.EmployerId).Select(g => new { g.Key, Beds = g.Sum(c => c.ContractedBeds) })
            .ToDictionaryAsync(x => x.Key, x => x.Beds, ct);
        var occupied = await db.Beds.Where(b => b.Status == BedStatus.Occupied && b.Worker != null && employerIds.Contains(b.Worker.EmployerId))
            .GroupBy(b => b.Worker!.EmployerId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var reserved = await db.Beds.Where(b => b.Status == BedStatus.Reserved && b.ReservedForWorker != null && employerIds.Contains(b.ReservedForWorker.EmployerId))
            .GroupBy(b => b.ReservedForWorker!.EmployerId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return employerIds.Distinct().ToDictionary(id => id,
            id => new Capacity(contracted.GetValueOrDefault(id), occupied.GetValueOrDefault(id), reserved.GetValueOrDefault(id)));
    }

    /// <summary>
    /// Recomputes the employer's cached summary from its active, unexpired contracts: beds in force today, the
    /// earliest start and the latest end. Changes are tracked; the caller saves.
    /// </summary>
    public async Task RefreshEmployerSummaryAsync(Employer employer, DateOnly today, CancellationToken ct)
    {
        var contracts = await db.EmployerContracts.AsNoTracking()
            .Where(c => c.EmployerId == employer.Id && c.IsActive && c.EndDate >= today).ToListAsync(ct);
        employer.ContractedBeds = contracts.Where(c => c.StartDate <= today).Sum(c => c.ContractedBeds);
        employer.ContractStart = contracts.Count == 0 ? null : contracts.Min(c => c.StartDate);
        employer.ContractEnd = contracts.Count == 0 ? null : contracts.Max(c => c.EndDate);
    }

    /// <summary>Daily pass: contracts start and end without anyone saving them, so the cached summaries drift.</summary>
    public async Task<int> RefreshAllSummariesAsync(DateOnly today, CancellationToken ct)
    {
        var employers = await db.Employers.ToListAsync(ct);
        foreach (var e in employers) await RefreshEmployerSummaryAsync(e, today, ct);
        var changed = db.ChangeTracker.Entries<Employer>().Count(e => e.State == EntityState.Modified);
        await db.SaveChangesAsync(ct);
        return changed;
    }
}
