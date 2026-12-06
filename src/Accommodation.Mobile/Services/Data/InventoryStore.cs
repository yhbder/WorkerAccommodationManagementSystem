using Accommodation.Contracts;
using Accommodation.Contracts.Inventory;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

/// <summary>
/// Offline-first bed inventory: download a building snapshot, walk room by room recording
/// observed bed states and discrepancies (with or without signal), submit through the SyncQueue.
/// </summary>
public sealed class InventoryStore(LocalDb db, AccommodationApiClient api, SyncQueue queue, IConnectivity net)
{
    // ---- Buildings ----------------------------------------------------------------
    public async Task<List<CachedBuilding>> GetBuildingsAsync(bool refreshIfOnline = true)
    {
        var c = await db.GetAsync();
        if (refreshIfOnline && net.NetworkAccess == NetworkAccess.Internet)
        {
            try
            {
                var remote = await api.GetMyBuildingsAsync();
                var existing = (await c.Table<CachedBuilding>().ToListAsync()).ToDictionary(b => b.BuildingId);
                foreach (var b in remote)
                {
                    existing.TryGetValue(b.Id, out var cur);
                    await c.InsertOrReplaceAsync(new CachedBuilding
                    {
                        BuildingId = b.Id, Code = b.Code, Name = b.Name, SiteName = b.SiteName,
                        TotalRooms = b.TotalRooms, TotalBeds = b.TotalBeds, OccupiedBeds = b.OccupiedBeds,
                        SnapshotAtUtc = cur?.SnapshotAtUtc
                    });
                }
            }
            catch (HttpRequestException) { /* offline or API down: serve the cache */ }
            catch (TaskCanceledException) { }
        }
        return await c.Table<CachedBuilding>().OrderBy(b => b.Code).ToListAsync();
    }

    public async Task<CachedBuilding?> GetBuildingAsync(Guid id) => await (await db.GetAsync()).FindAsync<CachedBuilding>(id);

    /// <summary>Replaces the cached hierarchy for one building. Keeps today's observations on unchanged beds.</summary>
    public async Task<bool> DownloadSnapshotAsync(Guid buildingId)
    {
        var c = await db.GetAsync();
        var snap = await api.GetBuildingSnapshotAsync(buildingId);
        if (snap is null) return false;

        var cutoff = DateTime.UtcNow - AppConfig.MaxSnapshotAge;
        var previous = (await c.Table<CachedBed>().Where(b => b.BuildingId == buildingId).ToListAsync())
            .Where(b => b.ObservedStatus is not null && b.ObservedAtUtc > cutoff)
            .ToDictionary(b => b.BedId);

        await c.RunInTransactionAsync(tx =>
        {
            tx.Execute("DELETE FROM CachedFloor WHERE BuildingId = ?", buildingId);
            tx.Execute("DELETE FROM CachedRoom WHERE BuildingId = ?", buildingId);
            tx.Execute("DELETE FROM CachedBed WHERE BuildingId = ?", buildingId);

            tx.InsertAll(snap.Floors.Select(f => new CachedFloor
            {
                FloorId = f.Id, BuildingId = buildingId, Number = f.Number, Name = f.Name,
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
                BuildingId = b.Id, Code = b.Code, Name = b.Name, SiteName = b.SiteName,
                TotalRooms = b.TotalRooms, TotalBeds = b.TotalBeds, OccupiedBeds = b.OccupiedBeds,
                SnapshotAtUtc = snap.SnapshotAt.UtcDateTime
            });
        });
        return true;
    }

    // ---- Drill-down -------------------------------------------------------------------
    public async Task<List<CachedFloor>> GetFloorsAsync(Guid buildingId) =>
        await (await db.GetAsync()).Table<CachedFloor>().Where(f => f.BuildingId == buildingId).OrderBy(f => f.Number).ToListAsync();

    public async Task<CachedFloor?> GetFloorAsync(Guid floorId) => await (await db.GetAsync()).FindAsync<CachedFloor>(floorId);

    public async Task<List<CachedRoom>> GetRoomsAsync(Guid floorId) =>
        await (await db.GetAsync()).Table<CachedRoom>().Where(r => r.FloorId == floorId).OrderBy(r => r.Number).ToListAsync();

    public async Task<List<CachedRoom>> GetRoomsForBuildingAsync(Guid buildingId) =>
        await (await db.GetAsync()).Table<CachedRoom>().Where(r => r.BuildingId == buildingId).OrderBy(r => r.Number).ToListAsync();

    public async Task<CachedRoom?> GetRoomAsync(Guid roomId) => await (await db.GetAsync()).FindAsync<CachedRoom>(roomId);

    /// <summary>Offline fallback for a scanned room code: match against the cached snapshot.</summary>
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

    /// <summary>Queues the room's report and clears the observations for the next round.</summary>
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
