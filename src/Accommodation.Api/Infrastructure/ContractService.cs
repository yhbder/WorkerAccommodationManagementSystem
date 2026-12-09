using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;
using Accommodation.Contracts.Employers;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Contract arithmetic shared by the contract endpoints, the movement service, the import and the scheduler: the
/// state of a contract, an employer's contracted vs. used beds, the rooms a contract keeps for one employer, and the
/// cached summary on the employer row. A contract is by beds, by a number of rooms of a stated size, or by specific
/// rooms (<see cref="ContractUnit"/>); whichever it is, <see cref="EmployerContract.ContractedBeds"/> holds the beds
/// it gives, so every reader keeps summing one column.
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

    /// <summary>
    /// Contracted beds in force today against the beds the employer's workers occupy or hold. <see cref="RoomIds"/>
    /// are the rooms of its contracts by specific rooms, <see cref="RoomBeds"/> the beds those contracts give, and
    /// <see cref="UsedOutsideRooms"/> the occupied and reserved beds of the employer that are not in those rooms.
    /// </summary>
    public readonly record struct Capacity(int Contracted, int Occupied, int Reserved, int RoomBeds, int UsedOutsideRooms, IReadOnlyList<Guid> RoomIds)
    {
        public int Free => Contracted - Occupied - Reserved;
        /// <summary>Beds the employer may still take outside its own rooms; a bed inside them is never over contract.</summary>
        public int FreeOutsideRooms => Contracted - RoomBeds - UsedOutsideRooms;
        public bool IsOwnRoom(Guid roomId) => RoomIds.Contains(roomId);
    }

    private IQueryable<EmployerContract> InForce(DateOnly today) =>
        db.EmployerContracts.Where(c => c.IsActive && c.StartDate <= today && c.EndDate >= today);

    public async Task<Capacity> CapacityAsync(Guid employerId, DateOnly today, CancellationToken ct) =>
        (await CapacitiesAsync([employerId], today, ct))[employerId];

    /// <summary>Capacities of several employers in one pass (for lists).</summary>
    public async Task<Dictionary<Guid, Capacity>> CapacitiesAsync(IReadOnlyCollection<Guid> employerIds, DateOnly today, CancellationToken ct)
    {
        var contracted = await InForce(today).Where(c => employerIds.Contains(c.EmployerId))
            .GroupBy(c => c.EmployerId)
            .Select(g => new { g.Key, Beds = g.Sum(c => c.ContractedBeds), RoomBeds = g.Sum(c => c.Unit == ContractUnit.SpecificRooms ? c.ContractedBeds : 0) })
            .ToDictionaryAsync(x => x.Key, x => (x.Beds, x.RoomBeds), ct);
        var occupied = await db.Beds.Where(b => b.Status == BedStatus.Occupied && b.Worker != null && employerIds.Contains(b.Worker.EmployerId))
            .GroupBy(b => b.Worker!.EmployerId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var reserved = await db.Beds.Where(b => b.Status == BedStatus.Reserved && b.ReservedForWorker != null && employerIds.Contains(b.ReservedForWorker.EmployerId))
            .GroupBy(b => b.ReservedForWorker!.EmployerId).Select(g => new { g.Key, N = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.N, ct);

        // Rooms kept for one employer are the exception, so the per-room figures are only computed where they exist.
        var roomRows = await db.ContractRooms
            .Where(r => employerIds.Contains(r.Contract.EmployerId) && r.Contract.Unit == ContractUnit.SpecificRooms
                        && r.Contract.IsActive && r.Contract.StartDate <= today && r.Contract.EndDate >= today)
            .Select(r => new { r.Contract.EmployerId, r.RoomId }).Distinct().ToListAsync(ct);
        var rooms = roomRows.GroupBy(r => r.EmployerId).ToDictionary(g => g.Key, g => g.Select(r => r.RoomId).Distinct().ToList());
        var outside = new Dictionary<Guid, int>();
        foreach (var (employerId, own) in rooms)
            outside[employerId] = await db.Beds.CountAsync(b => !own.Contains(b.RoomId)
                && ((b.Status == BedStatus.Occupied && b.Worker != null && b.Worker.EmployerId == employerId)
                    || (b.Status == BedStatus.Reserved && b.ReservedForWorker != null && b.ReservedForWorker.EmployerId == employerId)), ct);

        return employerIds.Distinct().ToDictionary(id => id, id =>
        {
            var (beds, roomBeds) = contracted.GetValueOrDefault(id);
            var occ = occupied.GetValueOrDefault(id);
            var res = reserved.GetValueOrDefault(id);
            var own = rooms.GetValueOrDefault(id) ?? [];
            return new Capacity(beds, occ, res, roomBeds, own.Count == 0 ? occ + res : outside.GetValueOrDefault(id), own);
        });
    }

    /// <summary>The contract by specific rooms of another employer that holds this room today, or null.</summary>
    public Task<EmployerContract?> RoomHolderAsync(Guid roomId, Guid exceptEmployerId, DateOnly today, CancellationToken ct) =>
        InForce(today).AsNoTracking().Include(c => c.Employer)
            .Where(c => c.Unit == ContractUnit.SpecificRooms && c.EmployerId != exceptEmployerId && c.Rooms.Any(r => r.RoomId == roomId))
            .OrderBy(c => c.EndDate).FirstOrDefaultAsync(ct);

    /// <summary>
    /// The rooms of a request that another active contract already holds for some day of the period: a room is one
    /// employer's at a time, and one contract's at a time even for the same employer (it would count twice).
    /// </summary>
    public async Task<List<(Guid RoomId, EmployerContract Contract)>> RoomConflictsAsync(IReadOnlyCollection<Guid> roomIds, Guid exceptContractId,
        DateOnly start, DateOnly end, CancellationToken ct)
    {
        var rows = await db.ContractRooms.AsNoTracking().Include(r => r.Contract).ThenInclude(c => c.Employer)
            .Where(r => roomIds.Contains(r.RoomId) && r.ContractId != exceptContractId && r.Contract.IsActive
                        && r.Contract.StartDate <= end && r.Contract.EndDate >= start)
            .OrderBy(r => r.Contract.EndDate).ToListAsync(ct);
        return rows.Select(r => (r.RoomId, r.Contract)).ToList();
    }

    /// <summary>
    /// Sets the beds a contract gives from its unit: typed for Beds, rooms × beds per room for Rooms, the beds now in
    /// its rooms for SpecificRooms (so a bed added to or removed from a contracted room reaches the contract on the
    /// next save or daily pass). Changes are tracked; the caller saves.
    /// </summary>
    public async Task RecomputeContractedBedsAsync(EmployerContract c, CancellationToken ct)
    {
        switch (c.Unit)
        {
            case ContractUnit.Rooms:
                c.ContractedBeds = c.ContractedRooms * (c.BedsPerRoom ?? 0);
                break;
            case ContractUnit.SpecificRooms:
                var roomIds = c.Rooms.Select(r => r.RoomId).Distinct().ToList();
                c.ContractedRooms = roomIds.Count;
                c.BedsPerRoom = null;
                c.ContractedBeds = roomIds.Count == 0 ? 0 : await db.Beds.CountAsync(b => roomIds.Contains(b.RoomId), ct);
                break;
            default:
                c.ContractedRooms = 0;
                c.BedsPerRoom = null;
                break;
        }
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

    /// <summary>
    /// Daily pass: contracts start and end without anyone saving them, and beds are added to or removed from
    /// contracted rooms, so the derived figures drift. Room contracts first, then the employer summaries.
    /// </summary>
    public async Task<int> RefreshAllSummariesAsync(DateOnly today, CancellationToken ct)
    {
        var roomContracts = await db.EmployerContracts.Include(c => c.Rooms)
            .Where(c => c.Unit == ContractUnit.SpecificRooms && c.IsActive && c.EndDate >= today).ToListAsync(ct);
        foreach (var c in roomContracts) await RecomputeContractedBedsAsync(c, ct);
        if (roomContracts.Count > 0) await db.SaveChangesAsync(ct);

        var employers = await db.Employers.ToListAsync(ct);
        foreach (var e in employers) await RefreshEmployerSummaryAsync(e, today, ct);
        var changed = db.ChangeTracker.Entries<Employer>().Count(e => e.State == EntityState.Modified);
        await db.SaveChangesAsync(ct);
        return changed;
    }
}
