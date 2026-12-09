using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;
using Accommodation.Contracts.AccessControl;
using Accommodation.Contracts.Movements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Turns accommodation events into access-control commands and gets them applied: queued inside the movement's
/// transaction, sent by the dispatcher with retries when a vendor API is configured, or listed for the security
/// desk when it is not. Also the daily reconciliation against what the platform reports.
/// </summary>
public sealed class AccessControlService(AppDbContext db, StubAccessControlProvider stub, HttpAccessControlProvider http,
    IOptions<AccessControlOptions> options, TimeProvider clock, ILogger<AccessControlService> log)
{
    private readonly AccessControlOptions _opt = options.Value;

    // ---- Provider selection ------------------------------------------------------------------------

    /// <summary>The provider to use for the current settings, or null in manual mode.</summary>
    public async Task<IAccessControlProvider?> ProviderAsync(CancellationToken ct)
    {
        var settings = await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct) ?? new SystemSettings();
        if (settings.AccessControlMode != AccessControlMode.Api) return null;
        if (_opt.UseStub) return stub;
        if (string.IsNullOrWhiteSpace(settings.AccessControlBaseUrl)) return null;
        http.BaseUrl = settings.AccessControlBaseUrl;
        return http;
    }

    // ---- Queuing ---------------------------------------------------------------------------------------

    /// <summary>The building's door group, created on first use so a new building never blocks a check-in.</summary>
    public async Task<AccessGroup> GroupForBuildingAsync(Building building, CancellationToken ct)
    {
        var group = db.ChangeTracker.Entries<AccessGroup>().Select(e => e.Entity).FirstOrDefault(g => g.BuildingId == building.Id && !g.IsRestricted && g.IsActive)
                    ?? await db.AccessGroups.FirstOrDefaultAsync(g => g.BuildingId == building.Id && !g.IsRestricted && g.IsActive, ct);
        if (group is not null) return group;
        group = new AccessGroup { Id = Guid.NewGuid(), Code = $"ACC-{building.Code}", Name = $"{building.Name} doors", NameAr = building.NameAr is null ? null : $"أبواب {building.NameAr}", BuildingId = building.Id };
        db.AccessGroups.Add(group);
        return group;
    }

    /// <summary>Adds a command unless an open one of the same kind already waits for the worker and group. Returns it, or null when skipped.</summary>
    public async Task<AccessCommand?> QueueAsync(AccessCommandType type, AccessCommandTrigger trigger, Worker worker, AccessGroup group, Guid? movementId, string? dedupeKey, CancellationToken ct)
    {
        if (dedupeKey is not null && await db.AccessCommands.AnyAsync(c => c.DedupeKey == dedupeKey, ct)) return null;
        var duplicate = db.ChangeTracker.Entries<AccessCommand>().Select(e => e.Entity)
                            .Any(c => c.WorkerId == worker.Id && c.AccessGroupId == group.Id && c.Type == type && c.IsOpen)
                        || await db.AccessCommands.AnyAsync(c => c.WorkerId == worker.Id && c.AccessGroupId == group.Id && c.Type == type
                                                                && (c.Status == AccessCommandStatus.Pending || c.Status == AccessCommandStatus.Failed), ct);
        if (duplicate) return null;
        var now = clock.GetUtcNow();
        var cmd = new AccessCommand
        {
            Id = Guid.NewGuid(), Type = type, Trigger = trigger, WorkerId = worker.Id, Worker = worker, AccessGroupId = group.Id, AccessGroup = group,
            MovementId = movementId, CreatedAt = now, NextAttemptAt = now, DedupeKey = dedupeKey
        };
        db.AccessCommands.Add(cmd);
        return cmd;
    }

    /// <summary>Called by the movement workflow after the beds changed, inside its transaction.</summary>
    public async Task OnMovementExecutedAsync(Movement m, Worker worker, Bed? from, Bed? to, CancellationToken ct)
    {
        var fromBuilding = from?.Room.Building;
        var toBuilding = to?.Room.Building;
        switch (m.Type)
        {
            case MovementType.CheckIn when toBuilding is not null:
                await QueueAsync(AccessCommandType.Grant, AccessCommandTrigger.CheckIn, worker, await GroupForBuildingAsync(toBuilding, ct), m.Id, null, ct);
                break;
            case MovementType.Transfer when toBuilding is not null:
                if (fromBuilding is not null && fromBuilding.Id != toBuilding.Id)
                    await QueueAsync(AccessCommandType.Revoke, AccessCommandTrigger.Transfer, worker, await GroupForBuildingAsync(fromBuilding, ct), m.Id, null, ct);
                if (fromBuilding is null || fromBuilding.Id != toBuilding.Id)
                    await QueueAsync(AccessCommandType.Grant, AccessCommandTrigger.Transfer, worker, await GroupForBuildingAsync(toBuilding, ct), m.Id, null, ct);
                break;
            case MovementType.CheckOut when fromBuilding is not null:
                await QueueAsync(AccessCommandType.Revoke, AccessCommandTrigger.CheckOut, worker, await GroupForBuildingAsync(fromBuilding, ct), m.Id, null, ct);
                break;
            case MovementType.MoveOut:
                if (fromBuilding is not null)
                    await QueueAsync(AccessCommandType.Revoke, AccessCommandTrigger.MoveOut, worker, await GroupForBuildingAsync(fromBuilding, ct), m.Id, null, ct);
                break;
        }
    }

    /// <summary>Daily: workers still housed under a contract that has ended lose access (one revoke per worker and contract).</summary>
    public async Task<int> ContractExpirySweepAsync(DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var expired = await db.EmployerContracts.AsNoTracking().Where(c => c.IsActive && c.EndDate < today).Select(c => new { c.Id, c.EmployerId, c.EndDate }).ToListAsync(ct);
        if (expired.Count == 0) return 0;
        var queued = 0;
        foreach (var contract in expired)
        {
            // Another contract of the same employer still in force keeps the workers' access.
            if (await db.EmployerContracts.AnyAsync(c => c.EmployerId == contract.EmployerId && c.IsActive && c.StartDate <= today && c.EndDate >= today, ct)) continue;
            var housed = await db.Beds.Include(b => b.Worker).Include(b => b.Room).ThenInclude(r => r.Building)
                .Where(b => b.Worker != null && b.Worker.EmployerId == contract.EmployerId).ToListAsync(ct);
            foreach (var bed in housed)
            {
                var group = await GroupForBuildingAsync(bed.Room.Building, ct);
                if (await QueueAsync(AccessCommandType.Revoke, AccessCommandTrigger.ContractExpired, bed.Worker!, group, null, $"ct-expired:{contract.Id}:{bed.Worker!.Id}", ct) is not null) queued++;
            }
        }
        if (queued > 0) await db.SaveChangesAsync(ct);
        return queued;
    }

    // ---- Sending ---------------------------------------------------------------------------------------

    /// <summary>Sends due commands through the provider (API mode). Returns how many were confirmed.</summary>
    public async Task<int> DispatchAsync(DateTimeOffset now, int batch, CancellationToken ct)
    {
        var provider = await ProviderAsync(ct);
        if (provider is null) return 0;
        var due = await db.AccessCommands.Include(c => c.Worker).Include(c => c.AccessGroup).ThenInclude(g => g.Building)
            .Where(c => c.Status == AccessCommandStatus.Pending && c.NextAttemptAt <= now)
            .OrderBy(c => c.NextAttemptAt).Take(batch).ToListAsync(ct);
        var confirmed = 0;
        foreach (var c in due)
        {
            c.Attempts++;
            var request = new AccessCredentialRequest(c.Id, c.Worker.EmployeeNumber, c.Worker.FullName, c.AccessGroup.Code, c.AccessGroup.ExternalId, c.AccessGroup.Building?.Code);
            try
            {
                c.ExternalReference = c.Type == AccessCommandType.Grant ? await provider.GrantAsync(request, ct) : await provider.RevokeAsync(request, ct);
                c.Status = AccessCommandStatus.Confirmed;
                c.SentAt = now;
                c.CompletedAt = now;
                c.LastError = null;
                c.NextAttemptAt = null;
                confirmed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                c.LastError = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                if (c.Attempts >= _opt.MaxAttempts) { c.Status = AccessCommandStatus.Failed; c.NextAttemptAt = null; }
                else c.NextAttemptAt = now + Backoff(c.Attempts);
                log.LogWarning(ex, "Access command {Id} ({Type} {Employee} → {Group}) failed on attempt {Attempt}", c.Id, c.Type, c.Worker.EmployeeNumber, c.AccessGroup.Code, c.Attempts);
            }
        }
        if (due.Count > 0) await db.SaveChangesAsync(ct);
        return confirmed;
    }

    public static TimeSpan Backoff(int attempts) => attempts switch { <= 1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(15), 4 => TimeSpan.FromHours(1), _ => TimeSpan.FromHours(4) };

    /// <summary>
    /// Compares the platform's active credentials per building group with the beds' occupants and queues the
    /// corrections: a revoke for a credential whose holder no longer lives there, a grant for an occupant without one.
    /// Returns how many commands were queued; null when there is no provider.
    /// </summary>
    public async Task<int?> ReconcileAsync(DateTimeOffset now, CancellationToken ct)
    {
        var provider = await ProviderAsync(ct);
        if (provider is null) return null;
        var groups = await db.AccessGroups.Include(g => g.Building).Where(g => g.IsActive && !g.IsRestricted && g.BuildingId != null).ToListAsync(ct);
        var queued = 0;
        foreach (var group in groups)
        {
            var listed = (await provider.ListAsync(group.Code, ct)).Select(c => c.EmployeeNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var occupants = await db.Beds.Include(b => b.Worker).Where(b => b.Room.BuildingId == group.BuildingId && b.Worker != null).Select(b => b.Worker!).ToListAsync(ct);
            var occupantNumbers = occupants.Select(w => w.EmployeeNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var worker in occupants.Where(w => !listed.Contains(w.EmployeeNumber)))
                if (await QueueAsync(AccessCommandType.Grant, AccessCommandTrigger.Reconciliation, worker, group, null, null, ct) is not null) queued++;

            var strangers = listed.Where(e => !occupantNumbers.Contains(e)).ToList();
            if (strangers.Count > 0)
            {
                var known = await db.Workers.Where(w => strangers.Contains(w.EmployeeNumber)).ToListAsync(ct);
                foreach (var worker in known)
                    if (await QueueAsync(AccessCommandType.Revoke, AccessCommandTrigger.Reconciliation, worker, group, null, null, ct) is not null) queued++;
                foreach (var unknown in strangers.Except(known.Select(w => w.EmployeeNumber), StringComparer.OrdinalIgnoreCase))
                    log.LogWarning("Access-control reconciliation: {Group} lists {Employee}, who is not a worker in this system", group.Code, unknown);
            }
        }
        LastReconciliationAt = now;
        LastReconciliationQueued = queued;
        if (queued > 0) await db.SaveChangesAsync(ct);
        return queued;
    }

    /// <summary>Remembered across scopes by the dispatcher (process-wide, not persisted).</summary>
    public static DateTimeOffset? LastReconciliationAt { get; private set; }
    public static int LastReconciliationQueued { get; private set; }
}

/// <summary>Every minute: send due commands; once a day: revoke for expired contracts and reconcile with the platform.</summary>
public sealed class AccessControlDispatcher(IServiceScopeFactory scopes, IOptions<AccessControlOptions> options, TimeProvider clock, ILogger<AccessControlDispatcher> log) : BackgroundService
{
    private DateOnly _dailyDoneOn;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.DispatcherEnabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, options.Value.PollSeconds)));
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Access-control pass failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int Confirmed, int Expired, int? Reconciled)> RunOnceAsync(CancellationToken ct, bool forceDaily = false)
    {
        using var scope = scopes.CreateScope();
        var now = clock.GetUtcNow();
        var service = scope.ServiceProvider.GetRequiredService<AccessControlService>();
        var expired = 0;
        int? reconciled = null;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (forceDaily || today != _dailyDoneOn)
        {
            expired = await service.ContractExpirySweepAsync(now, ct);
            reconciled = await service.ReconcileAsync(now, ct);
            _dailyDoneOn = today;
        }
        // A fresh timestamp: commands the daily pass just queued are due now, not next minute.
        var confirmed = await service.DispatchAsync(clock.GetUtcNow(), 100, ct);
        if (confirmed + expired + (reconciled ?? 0) > 0)
            log.LogInformation("Access control: {Confirmed} command(s) confirmed, {Expired} queued for expired contracts, {Reconciled} from reconciliation", confirmed, expired, reconciled);
        return (confirmed, expired, reconciled);
    }
}
