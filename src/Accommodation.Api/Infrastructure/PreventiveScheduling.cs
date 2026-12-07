using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts.Maintenance;
using Microsoft.EntityFrameworkCore;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Recurrence rules for preventive plans. Every active plan has exactly one open occurrence
/// (Scheduled or InProgress); closing it materialises the next one and moves the plan's NextDueAt.
/// </summary>
public static class PreventiveScheduling
{
    /// <summary>Visits are due at 08:00 UTC (11:00 in Riyadh) on their day.</summary>
    public static readonly TimeOnly DueTime = new(8, 0);

    public static DateTimeOffset FirstDue(DateOnly startDate) => new(startDate.ToDateTime(DueTime), TimeSpan.Zero);

    public static DateTimeOffset Next(DateTimeOffset from, PreventiveFrequency frequency, int interval)
    {
        var n = Math.Max(1, interval);
        return frequency switch
        {
            PreventiveFrequency.Daily => from.AddDays(n),
            PreventiveFrequency.Weekly => from.AddDays(7 * n),
            PreventiveFrequency.Monthly => from.AddMonths(n),
            PreventiveFrequency.Quarterly => from.AddMonths(3 * n),
            PreventiveFrequency.SemiAnnual => from.AddMonths(6 * n),
            PreventiveFrequency.Annual => from.AddYears(n),
            _ => from.AddMonths(n)
        };
    }

    /// <summary>
    /// The due time of the visit after one that was due at <paramref name="dueAt"/>. Slots that are already
    /// in the past are skipped, so a monthly check completed six weeks late is next due next month, not last month.
    /// </summary>
    public static DateTimeOffset NextAfter(DateTimeOffset dueAt, DateTimeOffset now, PreventiveFrequency frequency, int interval)
    {
        var next = Next(dueAt, frequency, interval);
        var guard = 0;
        while (next <= now && guard++ < 10_000) next = Next(next, frequency, interval);
        return next;
    }

    public static PreventiveOccurrence NewOccurrence(PreventivePlan plan, DateTimeOffset dueAt) => new()
    {
        Id = Guid.NewGuid(),
        PlanId = plan.Id,
        DueAt = dueAt,
        Status = PreventiveOccurrenceStatus.Scheduled,
        TechnicianId = plan.TechnicianId,
        Checklist = plan.Checklist.Select(t => new PreventiveChecklistItemDto(t, false)).ToList()
    };

    /// <summary>
    /// Makes sure the (tracked) plan has one open occurrence and that NextDueAt points at it. Inactive plans
    /// get no occurrence and NextDueAt = null. Changes are added to the context; the caller saves.
    /// </summary>
    public static async Task<PreventiveOccurrence?> EnsureOpenOccurrenceAsync(AppDbContext db, PreventivePlan plan, DateTimeOffset now, CancellationToken ct)
    {
        if (!plan.IsActive) { plan.NextDueAt = null; return null; }

        // The SQL match is re-checked in memory: the occurrence being completed right now is still open in the
        // database but closed on the tracked instance EF hands back.
        var open = db.PreventiveOccurrences.Local.FirstOrDefault(o => o.PlanId == plan.Id && o.IsOpen)
                   ?? (await db.PreventiveOccurrences.Where(o => o.PlanId == plan.Id
                        && (o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress)).ToListAsync(ct))
                      .FirstOrDefault(o => o.IsOpen);
        if (open is not null) { plan.NextDueAt = open.DueAt; return open; }

        var lastDue = await db.PreventiveOccurrences.Where(o => o.PlanId == plan.Id)
            .OrderByDescending(o => o.DueAt).Select(o => (DateTimeOffset?)o.DueAt).FirstOrDefaultAsync(ct);
        var due = lastDue is null ? FirstDue(plan.StartDate) : NextAfter(lastDue.Value, now, plan.Frequency, plan.Interval);

        var next = NewOccurrence(plan, due);
        db.PreventiveOccurrences.Add(next);
        plan.NextDueAt = due;
        return next;
    }
}

/// <summary>
/// Hourly safety net: plans that lost their open occurrence (e.g. created by a direct database edit or an
/// older client) get the next one materialised and NextDueAt refreshed. Normal flow does this synchronously
/// when an occurrence is completed or skipped.
/// </summary>
public sealed class PreventiveMaintenanceScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<PreventiveMaintenanceScheduler> log) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Preventive maintenance scheduling pass failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();

        var plans = await db.PreventivePlans
            .Where(p => p.IsActive && !p.Occurrences.Any(o => o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress))
            .ToListAsync(ct);
        foreach (var plan in plans)
            await PreventiveScheduling.EnsureOpenOccurrenceAsync(db, plan, now, ct);

        // NextDueAt mirrors the open occurrence; repair any drift.
        var drifted = await db.PreventivePlans
            .Where(p => p.IsActive)
            .Select(p => new { Plan = p, OpenDue = p.Occurrences.Where(o => o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress).Min(o => (DateTimeOffset?)o.DueAt) })
            .Where(x => x.OpenDue != null && x.Plan.NextDueAt != x.OpenDue)
            .ToListAsync(ct);
        foreach (var x in drifted) x.Plan.NextDueAt = x.OpenDue;

        await db.SaveChangesAsync(ct);
        if (plans.Count > 0 || drifted.Count > 0)
            log.LogInformation("Preventive scheduling: {Created} occurrence(s) materialised, {Drifted} plan(s) re-synced", plans.Count, drifted.Count);
        return plans.Count;
    }
}
