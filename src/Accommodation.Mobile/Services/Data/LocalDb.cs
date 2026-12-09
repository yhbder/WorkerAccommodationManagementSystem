using Accommodation.Contracts;
using Accommodation.Mobile.Services.Auth;
using Accommodation.Mobile.Services.Authorization;
using SQLite;

namespace Accommodation.Mobile.Services.Data;

// ---- Tables -------------------------------------------------------------------------

public class CachedBuilding
{
    [PrimaryKey] public Guid BuildingId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }                // Arabic name as the office entered it (null = none)
    /// <summary>The name for the app language: Arabic when entered, else English.</summary>
    [Ignore] public string DisplayName => Accommodation.Contracts.Common.Bilingual.Display(Name, NameAr);
    public string SiteName { get; set; } = "";
    public int TotalRooms { get; set; }
    public int TotalBeds { get; set; }
    public int OccupiedBeds { get; set; }
    public int AvailableBeds { get; set; }
    public int BedsUnderMaintenance { get; set; }
    public string? AddressLine { get; set; }           // where the building is, as the office entered it (null = no address)
    public string? ShortAddress { get; set; }          // Saudi National Address code, e.g. RRRD2929
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTime? ListedAtUtc { get; set; }         // last live refresh of the buildings list
    public DateTime? SnapshotAtUtc { get; set; }       // server time of the last live load of floors/rooms/beds (null = never)
}

public class CachedFloor
{
    [PrimaryKey] public Guid FloorId { get; set; }
    [Indexed] public Guid BuildingId { get; set; }
    public int Number { get; set; }
    public string Name { get; set; } = "";
    public string? NameAr { get; set; }
    [Ignore] public string DisplayName => Accommodation.Contracts.Common.Bilingual.Display(Name, NameAr);
    public int TotalRooms { get; set; }
    public int TotalBeds { get; set; }
}

public class CachedRoom
{
    [PrimaryKey] public Guid RoomId { get; set; }
    [Indexed] public Guid FloorId { get; set; }
    [Indexed] public Guid BuildingId { get; set; }
    public string Number { get; set; } = "";
    public string Type { get; set; } = RoomType.Standard;
    public int Capacity { get; set; }
    public BedStatus Status { get; set; }
    public string? QrToken { get; set; }
}

public class CachedBed
{
    [PrimaryKey] public Guid BedId { get; set; }
    [Indexed] public Guid RoomId { get; set; }
    [Indexed] public Guid BuildingId { get; set; }
    public string Code { get; set; } = "";
    public BedStatus ExpectedStatus { get; set; }
    public string? ExpectedWorkerName { get; set; }
    public string? ExpectedEmployeeNumber { get; set; }
    public string? EmployerName { get; set; }

    // Field observations (null = not counted yet)
    public BedStatus? ObservedStatus { get; set; }
    public DiscrepancyKind Discrepancy { get; set; }
    public string? ObservedEmployeeNumber { get; set; }
    public string? Note { get; set; }
    public DateTime? ObservedAtUtc { get; set; }
}

/// <summary>Last successful response of a read, keyed by route, so a list or detail can be shown offline.</summary>
public class CachedJson
{
    [PrimaryKey] public string Key { get; set; } = "";
    public string Json { get; set; } = "";
    public DateTime AtUtc { get; set; }
}

public class PendingOperation
{
    [PrimaryKey] public Guid Id { get; set; }                 // sent as Idempotency-Key
    public string Kind { get; set; } = "";                   // SyncQueue.Kinds.*
    public string PayloadJson { get; set; } = "";
    public string Summary { get; set; } = "";                // shown in the sync list
    public DateTime CreatedAtUtc { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public bool NeedsAttention { get; set; }                 // permanent 4xx: stop retrying
}

// ---- Connection -----------------------------------------------------------------------

/// <summary>
/// One SQLite file per signed-in user under AppDataDirectory, opened lazily from the current
/// access token's subject so pages never race the layout. Never caches unmasked identity
/// numbers or documents (the API masks them unless the caller may view sensitive data).
/// </summary>
public sealed class LocalDb : IDisposable
{
    private readonly AuthSession _session;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SQLiteAsyncConnection? _conn;
    private string? _userId;
    private string? _lastJwt;

    public LocalDb(AuthSession session)
    {
        _session = session;
        _session.Changed += OnSessionChanged;
    }

    /// <summary>The signed-in user's connection, or null when nobody is signed in.</summary>
    public async Task<SQLiteAsyncConnection?> TryGetAsync()
    {
        var jwt = await _session.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(jwt)) return null;
        if (_conn is not null && jwt == _lastJwt) return _conn;

        string? userId;
        try { userId = MauiAuthStateProvider.PrincipalFromJwt(jwt).UserId(); }
        catch { return null; }
        if (userId is null) return null;

        await _gate.WaitAsync();
        try
        {
            if (_conn is not null && _userId == userId) { _lastJwt = jwt; return _conn; }
            if (_conn is not null) await _conn.CloseAsync();

            var conn = new SQLiteAsyncConnection(PathFor(userId),
                SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.SharedCache);
            await conn.CreateTablesAsync<CachedBuilding, CachedFloor, CachedRoom, CachedBed, PendingOperation>();
            await conn.CreateTableAsync<CachedJson>();

            _conn = conn;
            _userId = userId;
            _lastJwt = jwt;
            return conn;
        }
        finally { _gate.Release(); }
    }

    public async Task<SQLiteAsyncConnection> GetAsync() =>
        await TryGetAsync() ?? throw new InvalidOperationException("No signed-in user; local database unavailable.");

    private static string PathFor(string userId) =>
        Path.Combine(FileSystem.AppDataDirectory, $"accommodation-{string.Concat(userId.Where(char.IsLetterOrDigit))}.db3");

    private void OnSessionChanged() => _ = CloseIfSignedOutAsync();

    private async Task CloseIfSignedOutAsync()
    {
        var jwt = await _session.GetAccessTokenAsync();
        if (!string.IsNullOrEmpty(jwt)) return;
        await _gate.WaitAsync();
        try
        {
            if (_conn is not null) await _conn.CloseAsync();
            _conn = null; _userId = null; _lastJwt = null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Wipe other users' caches (call after a different account signs in on the same device).</summary>
    public void DeleteAllExcept(string? keepUserId)
    {
        var keep = keepUserId is null ? null : Path.GetFileName(PathFor(keepUserId));
        foreach (var f in Directory.EnumerateFiles(FileSystem.AppDataDirectory, "accommodation-*.db3"))
        {
            if (keep is not null && Path.GetFileName(f) == keep) continue;
            try { File.Delete(f); } catch { /* locked; next launch */ }
        }
    }

    /// <summary>
    /// Unsent operations in every user's cache on this device, not only the signed-in user's: a user who signed
    /// out keeps their queue until they sign in again, and <see cref="DeleteAllAsync"/> deletes it too.
    /// </summary>
    public async Task<int> PendingOnDeviceAsync()
    {
        var total = 0;
        foreach (var f in Directory.EnumerateFiles(FileSystem.AppDataDirectory, "accommodation-*.db3"))
        {
            var c = new SQLiteAsyncConnection(f, SQLiteOpenFlags.ReadOnly);
            try { total += await c.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {nameof(PendingOperation)}"); }
            catch (SQLiteException) { /* no queue table yet, or unreadable: nothing countable */ }
            finally { await c.CloseAsync(); }
        }
        return total;
    }

    /// <summary>
    /// Closes the open connection and deletes every user's cache and pending operations on this device.
    /// Used when the app is pointed at another server: ids, snapshots and queued writes belong to the old one.
    /// </summary>
    public async Task DeleteAllAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_conn is not null) await _conn.CloseAsync();
            _conn = null; _userId = null; _lastJwt = null;
        }
        finally { _gate.Release(); }
        DeleteAllExcept(null);
    }

    public void Dispose() => _session.Changed -= OnSessionChanged;
}
