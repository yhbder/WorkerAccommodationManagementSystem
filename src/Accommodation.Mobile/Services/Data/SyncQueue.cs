using System.Text.Json;
using Accommodation.Contracts.Inventory;
using Accommodation.Contracts.Maintenance;
using Accommodation.Mobile.Services.Api;

namespace Accommodation.Mobile.Services.Data;

public sealed record MaintenanceStatusOp(Guid RequestId, ChangeMaintenanceStatusRequest Request);

/// <summary>A preventive visit action made offline: exactly one of Complete / Skip is set, or neither for Start.</summary>
public sealed record PreventiveOccurrenceOp(Guid OccurrenceId, CompletePreventiveOccurrenceRequest? Complete, SkipPreventiveOccurrenceRequest? Skip);
public sealed record PreventiveRaiseRequestOp(Guid OccurrenceId, RaiseRequestFromOccurrenceRequest Request);

/// <summary>
/// Outbox for writes made in the field. Each operation keeps the id generated on the device
/// and sends it as Idempotency-Key, so a retry after a timeout never creates a second record.
/// </summary>
public sealed class SyncQueue
{
    public static class Kinds
    {
        public const string InventoryReport = "InventoryReport";
        public const string MaintenanceCreate = "MaintenanceCreate";
        public const string MaintenanceStatus = "MaintenanceStatus";
        public const string PreventiveStart = "PreventiveStart";
        public const string PreventiveComplete = "PreventiveComplete";
        public const string PreventiveSkip = "PreventiveSkip";
        public const string PreventiveRaiseRequest = "PreventiveRaiseRequest";
    }

    private readonly LocalDb _db;
    private readonly AccommodationApiClient _api;
    private readonly IConnectivity _net;
    private readonly SemaphoreSlim _flushGate = new(1, 1);
    private const int MaxAttempts = 8;

    public SyncQueue(LocalDb db, AccommodationApiClient api, IConnectivity net, ApiReachability reachability)
    {
        _db = db;
        _api = api;
        _net = net;
        _net.ConnectivityChanged += (_, e) => { if (e.NetworkAccess == NetworkAccess.Internet) _ = FlushAsync(); };
        // The API answering again (any page load got through) is the moment to send what queued up while it was down.
        reachability.Changed += () => { if (!reachability.Unreachable) _ = FlushAsync(); };
        _ = RetryLoopAsync();
    }

    /// <summary>
    /// A queued operation is otherwise only retried on a network change, a new enqueue or a tap on Sync now; with the
    /// network up and the API down nothing would move. Try again every 45 s while something is waiting.
    /// </summary>
    private async Task RetryLoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(45));
        while (await timer.WaitForNextTickAsync())
        {
            try { if (await PendingCountAsync() > 0) await FlushAsync(); } catch { /* next tick */ }
        }
    }

    /// <summary>True while a queued operation of this kind refers to the record (its id is in the payload).</summary>
    public async Task<bool> HasPendingForAsync(string kind, Guid id)
    {
        var c = await _db.TryGetAsync();
        if (c is null) return false;
        var needle = id.ToString();
        var ops = await c.Table<PendingOperation>().Where(o => o.Kind == kind).ToListAsync();
        return ops.Any(o => o.PayloadJson.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    public event Action? Changed;
    public bool IsFlushing { get; private set; }

    public async Task<int> PendingCountAsync()
    {
        var c = await _db.TryGetAsync();
        return c is null ? 0 : await c.Table<PendingOperation>().CountAsync();
    }

    public async Task<List<PendingOperation>> PendingAsync()
    {
        var c = await _db.TryGetAsync();
        return c is null ? [] : await c.Table<PendingOperation>().OrderBy(o => o.CreatedAtUtc).ToListAsync();
    }

    public async Task<Guid> EnqueueAsync<T>(string kind, T payload, string summary)
    {
        var c = await _db.GetAsync();
        var op = new PendingOperation
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            PayloadJson = JsonSerializer.Serialize(payload, ApiJson.Options),
            Summary = summary,
            CreatedAtUtc = DateTime.UtcNow
        };
        await c.InsertAsync(op);
        Changed?.Invoke();
        _ = FlushAsync();
        return op.Id;
    }

    public async Task RetryAsync(Guid id)
    {
        var c = await _db.TryGetAsync();
        if (c is null) return;
        var op = await c.FindAsync<PendingOperation>(id);
        if (op is null) return;
        op.NeedsAttention = false;
        op.Attempts = 0;
        await c.UpdateAsync(op);
        await FlushAsync();
    }

    public async Task DiscardAsync(Guid id)
    {
        var c = await _db.TryGetAsync();
        if (c is null) return;
        await c.DeleteAsync<PendingOperation>(id);
        Changed?.Invoke();
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        if (_net.NetworkAccess != NetworkAccess.Internet) return;
        var c = await _db.TryGetAsync();
        if (c is null) return;
        if (!await _flushGate.WaitAsync(0, ct)) return;         // already flushing

        IsFlushing = true;
        Changed?.Invoke();
        try
        {
            var ops = await c.Table<PendingOperation>().Where(o => !o.NeedsAttention).OrderBy(o => o.CreatedAtUtc).ToListAsync();
            foreach (var op in ops)
            {
                ct.ThrowIfCancellationRequested();
                var (ok, transient, error) = await SendAsync(op, ct);
                if (ok)
                {
                    await c.DeleteAsync(op);
                }
                else
                {
                    op.Attempts++;
                    op.LastError = error;
                    op.NeedsAttention = !transient || op.Attempts >= MaxAttempts;
                    await c.UpdateAsync(op);
                    if (transient) break;                         // connection problem: stop, try later
                }
                Changed?.Invoke();
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            IsFlushing = false;
            _flushGate.Release();
            Changed?.Invoke();
        }
    }

    private async Task<(bool ok, bool transient, string? error)> SendAsync(PendingOperation op, CancellationToken ct)
    {
        try
        {
            switch (op.Kind)
            {
                case Kinds.InventoryReport:
                {
                    var req = JsonSerializer.Deserialize<SubmitInventoryRequest>(op.PayloadJson, ApiJson.Options)!;
                    var r = await _api.SubmitInventoryAsync(req, op.Id, ct);
                    return (r.Ok, r.IsTransient, r.Title);
                }
                case Kinds.MaintenanceCreate:
                {
                    var req = JsonSerializer.Deserialize<CreateMaintenanceRequest>(op.PayloadJson, ApiJson.Options)!;
                    var r = await _api.CreateMaintenanceAsync(req, op.Id, ct);
                    return (r.Ok, r.IsTransient, r.Title);
                }
                case Kinds.MaintenanceStatus:
                {
                    var s = JsonSerializer.Deserialize<MaintenanceStatusOp>(op.PayloadJson, ApiJson.Options)!;
                    var r = await _api.ChangeMaintenanceStatusAsync(s.RequestId, s.Request, op.Id, ct);
                    return (r.Ok, r.IsTransient, r.Title);
                }
                case Kinds.PreventiveStart:
                case Kinds.PreventiveComplete:
                case Kinds.PreventiveSkip:
                {
                    var p = JsonSerializer.Deserialize<PreventiveOccurrenceOp>(op.PayloadJson, ApiJson.Options)!;
                    var r = p.Complete is not null ? await _api.CompletePreventiveAsync(p.OccurrenceId, p.Complete, op.Id, ct)
                          : p.Skip is not null ? await _api.SkipPreventiveAsync(p.OccurrenceId, p.Skip, op.Id, ct)
                          : await _api.StartPreventiveAsync(p.OccurrenceId, op.Id, ct);
                    return (r.Ok, r.IsTransient, r.Title);
                }
                case Kinds.PreventiveRaiseRequest:
                {
                    var p = JsonSerializer.Deserialize<PreventiveRaiseRequestOp>(op.PayloadJson, ApiJson.Options)!;
                    var r = await _api.RaiseRequestFromPreventiveAsync(p.OccurrenceId, p.Request, op.Id, ct);
                    return (r.Ok, r.IsTransient, r.Title);
                }
                default:
                    return (true, false, null);                   // unknown kind: drop it
            }
        }
        catch (HttpRequestException ex) { return (false, true, ex.Message); }
        catch (TaskCanceledException) { return (false, true, "Timeout"); }
        catch (Exception ex) { return (false, false, ex.Message); }
    }
}
