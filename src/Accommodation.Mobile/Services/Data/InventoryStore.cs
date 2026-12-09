using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;
using Accommodation.Mobile.Services.Api;
using SQLite;

namespace Accommodation.Mobile.Services.Data;

/// <summary>Where the data a screen is showing came from.</summary>
public sealed record LoadInfo(bool FromCache, DateTime? AsOfUtc)
{
    public static readonly LoadInfo Nothing = new(true, null);
}

/// <summary>
/// Live-first inventory data with a silent offline fallback. Every read goes to the API when
/// Connectivity reports internet and the response is written into SQLite transparently; the cache
/// is read only when offline or when the call fails. There is no user-visible download step.
/// Field observations (bed counts) live in SQLite until the room is submitted through the
/// idempotent SyncQueue, so a dropped connection mid-room loses nothing.
/// </summary>
public sealed class InventoryStore(LocalDb db, AccommodationApiClient api, SyncQueue queue, IConnectivity net)
{
    /// <summary>A building fetched live within this window is not fetched again on every navigation.</summary>
    private static readonly TimeSpan LiveThrottle = TimeSpan.FromSeconds(45);

    private readonly Dictionary<Guid, (DateTime fetchedUtc, DateTime asOfUtc)> _lastLive = new();
    private DateTime? _buildingsListedLiveUtc;

    private bool Online => net.NetworkAccess == NetworkAccess.Internet;

    // ---- Freshness (OfflineBanner shows "showing saved data from ...") ------------------
    public bool LastFromCache { get; private set; }
    public DateTime? LastAsOfUtc { get; private set; }
    public event Action? FreshnessChanged;

    private LoadInfo Report(bool fromCache, DateTime? asOfUtc)
    {
        if (LastFromCache != fromCache || LastAsOfUtc != asOfUtc)
        {
            LastFromCache = fromCache;
            LastAsOfUtc = asOfUtc;
            FreshnessChanged?.Invoke();
        }
        return new LoadInfo(fromCache, asOfUtc);
    }

    // ---- Buildings ----------------------------------------------------------------
    public async Task<List<CachedBuilding>> GetBuildingsAsync()
    {
        var c = await db.GetAsync();
        if (Online)
        {
            try
            {
                var remote = await api.GetMyBuildingsAsync();
                var now = DateTime.UtcNow;
                var existing = (await c.Table<CachedBuilding>().ToListAsync()).ToDictionary(b => b.BuildingId);
                foreach (var b in remote)
                {
                    existing.TryGetValue(b.Id, out var cur);
                    await c.InsertOrReplaceAsync(new CachedBuilding
                    {
                        BuildingId = b.Id, Code = b.Code, Name = b.Name, NameAr = b.NameAr, SiteName = b.SiteName,
                        TotalRooms = b.TotalRooms, TotalBeds = b.TotalBeds, OccupiedBeds = b.OccupiedBeds,
                        AvailableBeds = b.AvailableBeds, BedsUnderMaintenance = b.BedsUnderMaintenance,
                        AddressLine = b.Address?.Display, ShortAddress = b.Address?.ShortAddress, Latitude = b.Address?.Latitude, Longitude = b.Address?.Longitude,
                        ListedAtUtc = now, SnapshotAtUtc = cur?.SnapshotAtUtc
                    });
                }
                // buildings no longer in the user's scope disappear from the cache too
                var gone = existing.Keys.Except(remote.Select(b => b.Id)).ToList();
                foreach (var id in gone) await DeleteBuildingAsync(c, id);

                _buildingsListedLiveUtc = now;
                Report(false, now);
                return remote.Select(b => existing.GetValueOrDefault(b.Id)).Where(b => b is not null).ToList()! is { Count: > 0 } and var _
                    ? await c.Table<CachedBuilding>().OrderBy(b => b.Code).ToListAsync()
                    : await c.Table<CachedBuilding>().OrderBy(b => b.Code).ToListAsync();
            }
            catch (HttpRequestException) { /* fall through to the cache */ }
            catch (TaskCanceledException) { }
        }

        var cached = await c.Table<CachedBuilding>().OrderBy(b => b.Code).ToListAsync();
        Report(true, cached.Count == 0 ? null : cached.Max(b => b.ListedAtUtc ?? b.SnapshotAtUtc));
        return cached;
    }

    public async Task<CachedBuilding?> GetBuildingAsync(Guid id) => await (await db.GetAsync()).FindAsync<CachedBuilding>(id);

    /// <summary>
    /// Makes sure the building's floors/rooms/beds are current: fetched live when online (throttled),
    /// otherwise whatever the cache holds. Returns where the data came from.
    /// </summary>
    public async Task<LoadInfo> EnsureBuildingAsync(Guid buildingId, bool force = false)
    {
        var c = await db.GetAsync();
        if (Online)
        {
            var recent = _lastLive.TryGetValue(buildingId, out var last) && DateTime.UtcNow - last.fetchedUtc < LiveThrottle;
            if (recent && !force) return Report(false, last.asOfUtc);

            try
            {
                var snap = await api.GetBuildingSnapshotAsync(buildingId);
                if (snap is not null)
                {
                    await WriteSnapshotAsync(c, buildingId, snap);
                    var asOf = snap.SnapshotAt.UtcDateTime;
                    _lastLive[buildingId] = (DateTime.UtcNow, asOf);
                    return Report(false, asOf);
                }
            }
            catch (HttpRequestException) { /* fall through to the cache */ }
            catch (TaskCanceledException) { }
        }

        var b = await c.FindAsync<CachedBuilding>(buildingId);
        return Report(true, b?.SnapshotAtUtc);
    }

    /// <summary>Replaces the cached hierarchy for one building, keeping observations on unchanged beds.</summary>
    private static async Task WriteSnapshotAsync(SQLiteAsyncConnection c, Guid buildingId, BuildingSnapshotDto snap)
    {
        var cutoff = DateTime.UtcNow - AppConfig.MaxSnapshotAge;
        var previous = (await c.Table<CachedBed>().Where(b => b.BuildingId == buildingId).ToListAsync())
            .Where(b => b.ObservedStatus is not null && b.ObservedAtUtc > cutoff)
            .ToDictionary(b => b.BedId);
        var listedAt = (await c.FindAsync<CachedBuilding>(buildingId))?.ListedAtUtc;

        await c.RunInTransactionAsync(tx =>
        {
            tx.Execute("DELETE FROM CachedFloor WHERE BuildingId = ?", buildingId);
            tx.Execute("DELETE FROM CachedRoom WHERE BuildingId = ?", buildingId);
            tx.Execute("DELETE FROM CachedBed WHERE BuildingId = ?", buildingId);

            tx.InsertAll(snap.Floors.Select(f => new CachedFloor
            {
                FloorId = f.Id, BuildingId = buildingId, Number = f.Number, Name = f.Name, NameAr = f.NameAr,
                TotalRooms = f.TotalRooms, TotalBeds = f.TotalBeds
            }));
            tx.InsertAll(snap.Rooms.Select(r => new CachedRoom
            {
                RoomId = r.Id, FloorId = r.FloorId, BuildingId = buildingId, Number = r.Number,
                Type = r.Type, Capacity = r.Capacity, Status = r.Status, QrToken = r.QrToken
            }));
            tx.InsertAll(snap.Beds.Select(b =>
            {
                previous.TryGetValue(b.Id, out var prev);
                var keep = prev is not null && prev.ExpectedStatus == b.Status;
                return new CachedBed
                {
                    BedId = b.Id, RoomId = b.RoomId, BuildingId = buildingId, Code = b.Code,
                    ExpectedStatus = b.Status, ExpectedWorkerName = b.WorkerName,
                    ExpectedEmployeeNumber = b.WorkerEmployeeNumber, EmployerName = b.EmployerName,
                    ObservedStatus = keep ? prev!.ObservedStatus : null,
                    Discrepancy = keep ? prev!.Discrepancy : DiscrepancyKind.None,
                    ObservedEmployeeNumber = keep ? prev!.ObservedEmployeeNumber : null,
                    Note = keep ? prev!.Note : null,
                    ObservedAtUtc = keep ? prev!.ObservedAtUtc : null
                };
            }));

            var b = snap.Building;
            tx.InsertOrReplace(new CachedBuilding
            {
                BuildingId = b.Id, Code = b.Code, Name = b.Name, NameAr = b.NameAr, SiteName = b.SiteName,
                TotalRooms = b.TotalRooms, TotalBeds = b.TotalBeds, OccupiedBeds = b.OccupiedBeds,
                AvailableBeds = b.AvailableBeds, BedsUnderMaintenance = b.BedsUnderMaintenance,
                AddressLine = b.Address?.Display, ShortAddress = b.Address?.ShortAddress, Latitude = b.Address?.Latitude, Longitude = b.Address?.Longitude,
                ListedAtUtc = listedAt, SnapshotAtUtc = snap.SnapshotAt.UtcDateTime
            });
        });
    }

    private static async Task DeleteBuildingAsync(SQLiteAsyncConnection c, Guid buildingId)
    {
        await c.ExecuteAsync("DELETE FROM CachedFloor WHERE BuildingId = ?", buildingId);
        await c.ExecuteAsync("DELETE FROM CachedRoom WHERE BuildingId = ?", buildingId);
        await c.ExecuteAsync("DELETE FROM CachedBed WHERE BuildingId = ?", buildingId);
        await c.DeleteAsync<CachedBuilding>(buildingId);
    }

    // ---- Drill-down (cache reads; call EnsureBuildingAsync first) ---------------------------
    public async Task<List<CachedFloor>> GetFloorsAsync(Guid buildingId) =>
        await (await db.GetAsync()).Table<CachedFloor>().Where(f => f.BuildingId == buildingId).OrderBy(f => f.Number).ToListAsync();

    public async Task<CachedFloor?> GetFloorAsync(Guid floorId) => await (await db.GetAsync()).FindAsync<CachedFloor>(floorId);

    public async Task<List<CachedRoom>> GetRoomsAsync(Guid floorId) =>
        await (await db.GetAsync()).Table<CachedRoom>().Where(r => r.FloorId == floorId).OrderBy(r => r.Number).ToListAsync();

    public async Task<List<CachedRoom>> GetRoomsForBuildingAsync(Guid buildingId) =>
        await (await db.GetAsync()).Table<CachedRoom>().Where(r => r.BuildingId == buildingId).OrderBy(r => r.Number).ToListAsync();

    public async Task<CachedRoom?> GetRoomAsync(Guid roomId) => await (await db.GetAsync()).FindAsync<CachedRoom>(roomId);

    /// <summary>Offline fallback for a scanned room code: match against the cached data.</summary>
    public async Task<CachedRoom?> FindRoomByQrAsync(string token) =>
        await (await db.GetAsync()).Table<CachedRoom>().Where(r => r.QrToken == token).FirstOrDefaultAsync();

    public async Task<List<CachedBed>> GetBedsAsync(Guid roomId) =>
        await (await db.GetAsync()).Table<CachedBed>().Where(b => b.RoomId == roomId).OrderBy(b => b.Code).ToListAsync();

    public async Task<List<CachedBed>> GetBedsForBuildingAsync(Guid buildingId) =>
        await (await db.GetAsync()).Table<CachedBed>().Where(b => b.BuildingId == buildingId).ToListAsync();

    /// <summary>counted/total/discrepancies per room id for one building (drives list progress chips).</summary>
    public async Task<Dictionary<Guid, (int counted, int total, int discrepancies)>> RoomProgressAsync(Guid buildingId)
    {
        var beds = await GetBedsForBuildingAsync(buildingId);
        return beds.GroupBy(b => b.RoomId).ToDictionary(g => g.Key, g =>
            (g.Count(b => b.ObservedStatus is not null), g.Count(), g.Count(b => b.Discrepancy != DiscrepancyKind.None)));
    }

    // ---- Observations ---------------------------------------------------------------------
    public async Task ObserveAsync(Guid bedId, BedStatus observed, DiscrepancyKind discrepancy, string? observedEmployeeNumber, string? note)
    {
        var c = await db.GetAsync();
        var bed = await c.FindAsync<CachedBed>(bedId);
        if (bed is null) return;
        bed.ObservedStatus = observed;
        bed.Discrepancy = discrepancy;
        bed.ObservedEmployeeNumber = string.IsNullOrWhiteSpace(observedEmployeeNumber) ? null : observedEmployeeNumber.Trim();
        bed.Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        bed.ObservedAtUtc = DateTime.UtcNow;
        await c.UpdateAsync(bed);
    }

    /// <summary>Mark every not-yet-counted bed in the room as "matches expected" in one tap.</summary>
    public async Task ConfirmRoomAsync(Guid roomId)
    {
        var c = await db.GetAsync();
        var now = DateTime.UtcNow;
        foreach (var bed in await GetBedsAsync(roomId))
        {
            if (bed.ObservedStatus is not null) continue;
            bed.ObservedStatus = bed.ExpectedStatus;
            bed.Discrepancy = DiscrepancyKind.None;
            bed.ObservedAtUtc = now;
            await c.UpdateAsync(bed);
        }
    }

    public enum SubmitOutcome { Queued, SnapshotTooOld, NothingToSubmit }

    /// <summary>
    /// Queues the room's report with the SnapshotAt of the data the clerk was looking at (live fetch
    /// time, or the cache time when offline). The API rejects a baseline older than 24 h with 409.
    /// </summary>
    public async Task<SubmitOutcome> SubmitRoomAsync(Guid roomId, string? note)
    {
        var c = await db.GetAsync();
        var room = await GetRoomAsync(roomId) ?? throw new InvalidOperationException("Room not cached.");
        var building = await GetBuildingAsync(room.BuildingId) ?? throw new InvalidOperationException("Building not cached.");
        if (building.SnapshotAtUtc is null || DateTime.UtcNow - building.SnapshotAtUtc > AppConfig.MaxSnapshotAge)
            return SubmitOutcome.SnapshotTooOld;

        var beds = await GetBedsAsync(roomId);
        var observed = beds.Where(b => b.ObservedStatus is not null).Select(b => new ObservedBed(
            b.BedId, b.ExpectedStatus, b.ObservedStatus!.Value, b.Discrepancy, b.ObservedEmployeeNumber, b.Note, null)).ToList();
        if (observed.Count == 0) return SubmitOutcome.NothingToSubmit;

        var req = new SubmitInventoryRequest(room.BuildingId, roomId,
            new DateTimeOffset(building.SnapshotAtUtc.Value, TimeSpan.Zero), DateTimeOffset.UtcNow, observed, note);

        await queue.EnqueueAsync(SyncQueue.Kinds.InventoryReport, req, $"{building.Code} / {room.Number}: {observed.Count} beds");

        foreach (var b in beds)
        {
            b.ObservedStatus = null; b.Discrepancy = DiscrepancyKind.None;
            b.ObservedEmployeeNumber = null; b.Note = null; b.ObservedAtUtc = null;
            await c.UpdateAsync(b);
        }
        return SubmitOutcome.Queued;
    }
}
