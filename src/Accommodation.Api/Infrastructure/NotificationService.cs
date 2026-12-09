using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

public sealed class NotificationOptions
{
    public const string Section = "Notifications";
    /// <summary>Turns the background dispatcher off (the test host drives it by hand).</summary>
    public bool DispatcherEnabled { get; set; } = true;
    public int PollSeconds { get; set; } = 60;
    /// <summary>Office app origin used to make notification links absolute in e-mails, e.g. https://accommodation.cpc.local.</summary>
    public string? WebBaseUrl { get; set; }
    public int MaxEmailAttempts { get; set; } = 5;
}

/// <summary>
/// Creates in-app notifications (and queues their e-mail copies), knows every trigger in one place, and runs the
/// periodic sweeps for conditions nobody "does" (overdue, expiring). Workflow code calls the trigger methods
/// inside its own unit of work; the sweeps and the e-mail queue are driven by <see cref="NotificationDispatcher"/>.
/// </summary>
public sealed class NotificationService(AppDbContext db, IEmailSender email, IOptions<NotificationOptions> options, TimeProvider clock, ILogger<NotificationService> log)
{
    private readonly NotificationOptions _opt = options.Value;

    // ---- Creating -------------------------------------------------------------------------------

    /// <summary>
    /// Adds one notification per user (skipping users that already have one with the same dedupe key). Rows are
    /// added to the context; the caller saves. Returns how many were added. <paramref name="code"/> and
    /// <paramref name="args"/> are the localisable form of the English title and body (see <see cref="ServerText"/>).
    /// </summary>
    public async Task<int> NotifyAsync(IEnumerable<Guid> userIds, NotificationType type, string title, string body, string? link, string? dedupeKey, CancellationToken ct,
        string? code = null, params object?[] args)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return 0;
        var users = await db.Users.Where(u => ids.Contains(u.Id) && u.IsActive).Select(u => new { u.Id, u.Email, u.EmailNotifications }).ToListAsync(ct);
        var already = dedupeKey is null ? []
            : (await db.Notifications.Where(n => n.DedupeKey == dedupeKey && ids.Contains(n.UserId)).Select(n => n.UserId).ToListAsync(ct))
              .Concat(db.ChangeTracker.Entries<Notification>().Where(e => e.Entity.DedupeKey == dedupeKey).Select(e => e.Entity.UserId)).ToHashSet();
        var now = clock.GetUtcNow();
        var added = 0;
        foreach (var u in users)
        {
            if (already.Contains(u.Id)) continue;
            var wantsEmail = u.EmailNotifications && u.Email.Contains('@');
            db.Notifications.Add(new Notification
            {
                Id = Guid.NewGuid(), UserId = u.Id, Type = type, Title = Truncate(title, 200), Body = Truncate(body, 2000), Link = link,
                CreatedAt = now, DedupeKey = dedupeKey, Code = code, Args = code is null ? null : Truncate(ServerText.Pack(args), 2000),
                EmailStatus = wantsEmail ? NotificationEmailStatus.Pending : NotificationEmailStatus.NotRequested,
                NextEmailAttemptAt = wantsEmail ? now : null
            });
            added++;
        }
        return added;
    }

    /// <summary>Active users who hold the permission (directly or through an all-permissions role) and may see the building.</summary>
    public async Task<List<Guid>> UsersWithPermissionAsync(string permission, string? buildingCode, CancellationToken ct)
    {
        var q = db.Users.Where(u => u.IsActive && u.Roles.Any(r => r.Role.GrantsAllPermissions || r.Role.Permissions.Any(p => p.Permission.Name == permission)));
        if (buildingCode is not null) q = q.Where(u => u.AllBuildings || u.Buildings.Any(b => b.Building.Code == buildingCode));
        return await q.Select(u => u.Id).ToListAsync(ct);
    }

    // ---- Triggers called by the workflows --------------------------------------------------------

    public Task<int> RequestAssignedAsync(MaintenanceRequest mr, Guid technicianId, Guid byUserId, CancellationToken ct)
    {
        if (technicianId == byUserId) return Task.FromResult(0);
        return NotifyAsync([technicianId], NotificationType.RequestAssigned, $"{mr.Number} assigned to you",
            $"{Where(mr)}: {Summary(mr.Description)} Priority {ServerText.Words(mr.Priority)}, due {ServerText.Date(mr.DueAt)}.",
            $"/maintenance/{mr.Id}", null, ct,
            "RequestAssigned", mr.Number, Where(mr), Summary(mr.Description), mr.Priority, mr.DueAt);
    }

    public async Task<int> MovementApprovalRequestedAsync(Movement m, CancellationToken ct)
    {
        var approvers = (await UsersWithPermissionAsync(Features.Permission(Features.Movements, PermissionAction.Edit), BuildingOf(m), ct))
            .Where(id => id != m.RequestedByUserId);
        return await NotifyAsync(approvers, NotificationType.MovementApprovalRequested, $"{m.Number} awaits approval",
            $"{TypeWords(m.Type, true)} for {m.Worker.FullName} ({m.Worker.EmployeeNumber}){Route(m)}, requested by {m.RequestedByName}.{(m.OverContract ? " The employer is over its contracted beds." : "")}",
            $"/movements/{m.Id}", $"mv-approval:{m.Id}", ct,
            m.OverContract ? "MovementApprovalRequested.OverContract" : "MovementApprovalRequested",
            m.Number, m.Type, m.Worker.FullName, m.Worker.EmployeeNumber, m.FromLocation ?? "—", m.ToLocation ?? "—", m.RequestedByName);
    }

    /// <summary>A pending batch gets one notification per approver rather than one per movement.</summary>
    public async Task<int> BulkApprovalRequestedAsync(Guid batchId, int count, MovementType type, Movement first, CancellationToken ct)
    {
        var approvers = (await UsersWithPermissionAsync(Features.Permission(Features.Movements, PermissionAction.Edit), BuildingOf(first), ct))
            .Where(id => id != first.RequestedByUserId);
        return await NotifyAsync(approvers, NotificationType.MovementApprovalRequested, BulkTitle(count, type), BulkBody(count, type, first.Number, first.RequestedByName),
            "/movements?pending=true", $"mv-approval-batch:{batchId}", ct,
            "BulkApprovalRequested", count, type, first.Number, first.RequestedByName);
    }

    /// <summary>"1 check-in movement awaits approval" / "3 check-in movements await approval".</summary>
    public static string BulkTitle(int count, MovementType type) =>
        count == 1 ? $"1 {TypeWords(type)} movement awaits approval" : $"{count} {TypeWords(type)} movements await approval";

    public static string BulkBody(int count, MovementType type, string firstNumber, string requestedBy) =>
        count == 1 ? $"A {TypeWords(type)} movement ({firstNumber}) was requested by {requestedBy}."
                   : $"A batch of {count} {TypeWords(type)} movements starting with {firstNumber} was requested by {requestedBy}.";

    public Task<int> MovementDecidedAsync(Movement m, CancellationToken ct) =>
        NotifyAsync([m.RequestedByUserId], NotificationType.MovementDecided, $"{m.Number} {Verb(m.Status)}",
            $"{TypeWords(m.Type, true)} for {m.Worker.FullName}{Route(m)} was {Verb(m.Status)} by {m.DecidedByName}.{(m.DecisionNote is null ? "" : $" Note: {m.DecisionNote}")}",
            $"/movements/{m.Id}", $"mv-decided:{m.Id}", ct,
            m.DecisionNote is null ? "MovementDecided" : "MovementDecided.Note",
            m.Number, $"@MovementVerb.{VerbKey(m.Status)}", m.Type, m.Worker.FullName, m.FromLocation ?? "—", m.ToLocation ?? "—", m.DecidedByName, m.DecisionNote);

    public Task<int> ReservationExpiredAsync(Movement m, CancellationToken ct) =>
        NotifyAsync([m.RequestedByUserId], NotificationType.ReservationExpired, $"Reservation {m.Number} expired",
            $"The bed held for {m.Worker.FullName} at {m.ToLocation} was released; the worker did not check in by {ServerText.Date(m.ReservedUntil ?? clock.GetUtcNow())}.",
            $"/movements/{m.Id}", $"mv-expired:{m.Id}", ct,
            "ReservationExpired", m.Number, m.Worker.FullName, m.ToLocation, m.ReservedUntil ?? clock.GetUtcNow());

    // ---- Sweeps (idempotent through dedupe keys) ---------------------------------------------------

    /// <summary>Finds conditions that need telling about and notifies once per condition. Saves; returns how many were added.</summary>
    public async Task<int> SweepAsync(DateTimeOffset now, CancellationToken ct)
    {
        var added = 0;
        added += await OverdueRequestsAsync(now, ct);
        added += await OverdueVisitsAsync(now, ct);
        added += await ExpiringReservationsAsync(now, ct);
        added += await ContractsAsync(now, ct);
        added += await IdentityExpiryAsync(now, ct);
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    private async Task<int> OverdueRequestsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var overdue = await db.MaintenanceRequests.Include(r => r.Building).Include(r => r.Room)
            .Where(r => r.Status != MaintenanceStatus.Completed && r.Status != MaintenanceStatus.Cancelled && r.DueAt < now)
            .ToListAsync(ct);
        var added = 0;
        foreach (var mr in overdue)
        {
            var targets = mr.TechnicianId is { } tech ? [tech]
                : await UsersWithPermissionAsync(Features.Permission(Features.Maintenance, PermissionAction.Edit), mr.Building.Code, ct);
            added += await NotifyAsync(targets, NotificationType.RequestOverdue, $"{mr.Number} is overdue",
                $"{Where(mr)}: {Summary(mr.Description)} Due {ServerText.Date(mr.DueAt)}, still {ServerText.Words(mr.Status)}.",
                $"/maintenance/{mr.Id}", $"mr-overdue:{mr.Id}", ct,
                "RequestOverdue", mr.Number, Where(mr), Summary(mr.Description), mr.DueAt, mr.Status);
        }
        return added;
    }

    private async Task<int> OverdueVisitsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var overdue = await db.PreventiveOccurrences.Include(o => o.Plan).ThenInclude(p => p.Building)
            .Where(o => (o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress) && o.DueAt < now)
            .ToListAsync(ct);
        var added = 0;
        foreach (var o in overdue)
        {
            var targets = o.TechnicianId is { } tech ? [tech]
                : await UsersWithPermissionAsync(Features.Permission(Features.Maintenance, PermissionAction.Edit), o.Plan.Building.Code, ct);
            added += await NotifyAsync(targets, NotificationType.PreventiveVisitOverdue, $"Preventive visit overdue: {o.Plan.Title}",
                $"{o.Plan.Building.Code}: the visit due {ServerText.Date(o.DueAt)} has not been completed.",
                $"/maintenance/preventive/visits/{o.Id}", $"pv-overdue:{o.Id}", ct,
                "PreventiveVisitOverdue", o.Plan.Title, o.Plan.Building.Code, o.DueAt);
        }
        return added;
    }

    private async Task<int> ExpiringReservationsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var limit = now.AddHours(2);
        var expiring = await db.Movements.Include(m => m.Worker)
            .Where(m => m.Type == MovementType.Reservation && m.Status == MovementStatus.Executed && m.ReservedUntil != null && m.ReservedUntil > now && m.ReservedUntil <= limit
                        && m.ToBed != null && m.ToBed.Status == BedStatus.Reserved && m.ToBed.ReservedForWorkerId == m.WorkerId)
            .ToListAsync(ct);
        var added = 0;
        foreach (var m in expiring)
            added += await NotifyAsync([m.RequestedByUserId], NotificationType.ReservationExpiring, $"Reservation {m.Number} expires soon",
                $"The bed held for {m.Worker.FullName} at {m.ToLocation} is released at {ServerText.Date(m.ReservedUntil!.Value)} unless the worker checks in.",
                $"/movements/{m.Id}", $"mv-expiring:{m.Id}", ct,
                "ReservationExpiring", m.Number, m.Worker.FullName, m.ToLocation, m.ReservedUntil!.Value);
        return added;
    }

    private async Task<int> ContractsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var warnDays = (await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct))?.ContractExpiryWarningDays ?? 60;
        var limit = today.AddDays(warnDays);
        var contracts = await db.EmployerContracts.Include(c => c.Employer)
            .Where(c => c.IsActive && c.EndDate <= limit && c.EndDate >= today.AddDays(-7))
            .ToListAsync(ct);
        if (contracts.Count == 0) return 0;
        var viewers = await UsersWithPermissionAsync(Features.Permission(Features.Contracts, PermissionAction.View), null, ct);
        var added = 0;
        foreach (var c in contracts)
        {
            var daysLeft = c.EndDate.DayNumber - today.DayNumber;
            if (daysLeft >= 0)
                added += await NotifyAsync(viewers, NotificationType.ContractExpiring, $"Contract {c.Number} ends in {daysLeft} day{(daysLeft == 1 ? "" : "s")}",
                    $"{c.Employer.Name}: {c.ContractedBeds} contracted beds until {c.EndDate:yyyy-MM-dd}. Renew it or plan the check-outs.",
                    "/contracts", $"ct-expiring:{c.Id}:{c.EndDate:yyyyMMdd}", ct,
                    "ContractExpiring", daysLeft, c.Number, c.Employer.Name, c.ContractedBeds, c.EndDate);
            else
                added += await NotifyAsync(viewers, NotificationType.ContractExpired, $"Contract {c.Number} has expired",
                    $"{c.Employer.Name}: the contract ended on {c.EndDate:yyyy-MM-dd}; housed workers no longer have a contracted bed.",
                    "/contracts", $"ct-expired:{c.Id}:{c.EndDate:yyyyMMdd}", ct,
                    "ContractExpired", c.Number, c.Employer.Name, c.EndDate);
        }
        return added;
    }

    /// <summary>
    /// National ID / Iqama expiry: once per worker per expiry date, within the configured window, to the people who edit
    /// workers in the worker's building (estate-wide editors when the worker holds no bed).
    /// </summary>
    private async Task<int> IdentityExpiryAsync(DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var warnDays = (await db.SystemSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Id == SystemSettings.SingletonId, ct))?.NationalIdExpiryWarningDays ?? 30;
        var limit = today.AddDays(warnDays);
        var workers = await db.Workers.AsNoTracking().Include(w => w.Employer)
            .Where(w => w.IsActive && w.NationalIdExpiry != null && w.NationalIdExpiry <= limit && w.NationalIdExpiry >= today.AddDays(-30))
            .Select(w => new { w.Id, w.FullName, w.EmployeeNumber, Employer = w.Employer.Name, Expiry = w.NationalIdExpiry!.Value,
                BuildingCode = db.Beds.Where(b => b.WorkerId == w.Id).Select(b => b.Room.Building.Code).FirstOrDefault() })
            .ToListAsync(ct);
        if (workers.Count == 0) return 0;
        var editors = new Dictionary<string, List<Guid>>();
        var added = 0;
        foreach (var w in workers)
        {
            var key = w.BuildingCode ?? "*";
            if (!editors.TryGetValue(key, out var targets))
                editors[key] = targets = await UsersWithPermissionAsync(Features.Permission(Features.Workers, PermissionAction.Edit), w.BuildingCode, ct);
            var daysLeft = w.Expiry.DayNumber - today.DayNumber;
            var title = daysLeft >= 0 ? $"ID of {w.FullName} expires in {daysLeft} day{(daysLeft == 1 ? "" : "s")}" : $"ID of {w.FullName} expired";
            added += await NotifyAsync(targets, NotificationType.IdentityExpiring, title,
                $"{w.FullName} ({w.EmployeeNumber}, {w.Employer}): national ID / Iqama valid until {w.Expiry:yyyy-MM-dd}. Renew it or plan the check-out.",
                $"/workers?search={Uri.EscapeDataString(w.EmployeeNumber)}", $"id-expiry:{w.Id}:{w.Expiry:yyyyMMdd}", ct,
                daysLeft >= 0 ? "IdentityExpiring" : "IdentityExpired", Math.Max(daysLeft, 0), w.FullName, w.EmployeeNumber, w.Employer, w.Expiry);
        }
        return added;
    }

    // ---- E-mail queue ----------------------------------------------------------------------------

    /// <summary>Sends due e-mail copies (at most <paramref name="batch"/>), with exponential backoff on failure. Returns the number sent.</summary>
    public async Task<int> SendPendingEmailsAsync(DateTimeOffset now, int batch, CancellationToken ct)
    {
        var due = await db.Notifications.Include(n => n.User)
            .Where(n => n.EmailStatus == NotificationEmailStatus.Pending && n.NextEmailAttemptAt <= now)
            .OrderBy(n => n.NextEmailAttemptAt).Take(batch).ToListAsync(ct);
        var sent = 0;
        foreach (var n in due)
        {
            n.EmailAttempts++;
            try
            {
                await email.SendAsync(new EmailMessage([n.User.Email], n.Title, EmailBody(n)), ct);
                n.EmailStatus = NotificationEmailStatus.Sent;
                n.EmailSentAt = now;
                n.EmailError = null;
                n.NextEmailAttemptAt = null;
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                n.EmailError = Truncate(ex.Message, 1000);
                if (n.EmailAttempts >= _opt.MaxEmailAttempts) { n.EmailStatus = NotificationEmailStatus.Failed; n.NextEmailAttemptAt = null; }
                else n.NextEmailAttemptAt = now + Backoff(n.EmailAttempts);
                log.LogWarning(ex, "E-mail for notification {Id} failed (attempt {Attempt})", n.Id, n.EmailAttempts);
            }
        }
        if (due.Count > 0) await db.SaveChangesAsync(ct);
        return sent;
    }

    public static TimeSpan Backoff(int attempts) => attempts switch { <= 1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(15), _ => TimeSpan.FromHours(1) };

    private string EmailBody(Notification n)
    {
        var link = n.Link is null ? null : string.IsNullOrWhiteSpace(_opt.WebBaseUrl) ? n.Link : _opt.WebBaseUrl.TrimEnd('/') + n.Link;
        return $"{n.Body}\r\n\r\n{(link is null ? "" : $"Open: {link}\r\n\r\n")}— CPC Accommodation ({n.CreatedAt:yyyy-MM-dd HH:mm} UTC). " +
               "You receive this because e-mail notifications are switched on for your account.";
    }

    // ---- Text helpers ----------------------------------------------------------------------------

    private static string Where(MaintenanceRequest mr) => mr.Room is null ? mr.Building.Code : $"{mr.Building.Code} / {mr.Room.Number}";
    private static string Summary(string text) => text.Length <= 140 ? text : text[..137] + "…";
    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
    /// <summary>The building code is the first segment of the "B1 / 101 / A" location snapshot, so no navigation has to be loaded.</summary>
    private static string? BuildingOf(Movement m) => (m.ToLocation ?? m.FromLocation)?.Split('/')[0].Trim();
    private static string Route(Movement m) => (m.FromLocation, m.ToLocation) switch
    {
        (null, null) => "",
        (null, var to) => $" to {to}",
        (var from, null) => $" from {from}",
        var (from, to) => $" from {from} to {to}"
    };
    private static string Verb(MovementStatus s) => VerbKey(s).ToLowerInvariant();
    /// <summary>Resource key suffix (MovementVerb.*) of the decision a status expresses; Executed is a decision that was approved and carried out.</summary>
    private static string VerbKey(MovementStatus s) => s switch
    {
        MovementStatus.Approved or MovementStatus.Executed => "Approved",
        MovementStatus.Rejected => "Rejected",
        MovementStatus.Cancelled => "Cancelled",
        _ => s.ToString()
    };
    /// <summary>"check-in", "move-out", ... (capitalised when it starts a sentence).</summary>
    private static string TypeWords(MovementType t, bool capital = false)
    {
        var s = t switch
        {
            MovementType.CheckIn => "check-in",
            MovementType.CheckOut => "check-out",
            MovementType.MoveOut => "move-out",
            _ => t.ToString().ToLowerInvariant()
        };
        return capital ? char.ToUpperInvariant(s[0]) + s[1..] : s;
    }
}

/// <summary>
/// Every minute: runs the sweeps, sends queued e-mails and runs due report schedules. Each pass has its own
/// service scope. The test host turns it off (Notifications:DispatcherEnabled=false) and calls RunOnceAsync directly.
/// </summary>
public sealed class NotificationDispatcher(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, TimeProvider clock, ILogger<NotificationDispatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.DispatcherEnabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, options.Value.PollSeconds)));
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { log.LogError(ex, "Notification pass failed"); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int Notified, int Emailed, int Reports)> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var now = clock.GetUtcNow();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var notified = await notifications.SweepAsync(now, ct);
        var reports = await scope.ServiceProvider.GetRequiredService<ReportScheduleRunner>().RunDueAsync(now, ct);
        var emailed = await notifications.SendPendingEmailsAsync(now, 50, ct);
        if (notified + emailed + reports > 0) log.LogInformation("Notifications: {Notified} created, {Emailed} e-mailed, {Reports} scheduled report(s) sent", notified, emailed, reports);
        // Same pass keeps the field app's crash-report table bounded (rows older than ClientLog.RetentionDays); one indexed delete, cheap when empty.
        var purged = await Endpoints.ClientLogEndpoints.PurgeAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), now, ct);
        if (purged > 0) log.LogInformation("Client logs: {Purged} report(s) older than {Days} days purged", purged, ClientLog.RetentionDays);
        return (notified, emailed, reports);
    }
}
