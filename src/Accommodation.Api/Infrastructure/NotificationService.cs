using System.Text.Json;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;
using Accommodation.Contracts;
using Accommodation.Contracts.Maintenance;
using Accommodation.Contracts.Movements;
using Accommodation.Contracts.Notifications;
using Accommodation.Contracts.Setup;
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
/// Everything a trigger knows about what happened: the placeholder values (bilingual where a name has two forms), the
/// building the event belongs to (scopes the "managers of the building" and role recipients), the user who asked for
/// the thing and the technician it is assigned to (the Requester / Technician scopes), who should not be told (the
/// actor), the office-app link and a dedupe key that keeps a sweep from telling the same thing twice.
/// </summary>
public sealed class NotificationContext
{
    public Dictionary<string, TemplateValue> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? BuildingCode { get; set; }
    public Guid? RequesterUserId { get; set; }
    public Guid? TechnicianUserId { get; set; }
    public HashSet<Guid> ExcludeUserIds { get; } = [];
    public string? Link { get; set; }
    public string? DedupeKey { get; set; }

    public NotificationContext Set(string key, string? en, string? ar = null) { Values[key] = new TemplateValue(en, ar); return this; }
    public NotificationContext Set(string key, TemplateValue value) { Values[key] = value; return this; }
    public NotificationContext Set(string key, DateTimeOffset? at) => Set(key, NotificationTemplates.Date(at));
    public NotificationContext Set(string key, DateOnly day) => Set(key, NotificationTemplates.Date(day));
    public NotificationContext Set(string key, int number) => Set(key, number.ToString(System.Globalization.CultureInfo.InvariantCulture));
    public NotificationContext Exclude(Guid? userId) { if (userId is { } id) ExcludeUserIds.Add(id); return this; }
}

/// <summary>The central entry point the workflows call; configuration decides who hears about it and how.</summary>
public interface INotificationService
{
    /// <summary>Creates the in-app notifications and queues the e-mails the event's configuration asks for. Rows are added to the context; the caller saves. Returns how many recipients were reached.</summary>
    Task<int> RaiseAsync(string eventKey, NotificationContext context, CancellationToken ct);
}

/// <summary>
/// Turns events into notifications according to Setup › Notifications: resolves recipients (managers of the building,
/// technician, requester, roles, named users, minus the actor), honours each user's own switches for optional events,
/// renders the event's templates in the recipient's language with the bilingual-name fallback, creates the in-app rows
/// and queues e-mail copies in the outbox. Also runs the periodic sweeps for conditions nobody "does" (overdue,
/// approaching, expired); the dispatcher drives those and the outbox.
/// </summary>
public sealed class NotificationService(AppDbContext db, EmailOutbox outbox, IOptions<NotificationOptions> options, TimeProvider clock, ILogger<NotificationService> log) : INotificationService
{
    private readonly NotificationOptions _opt = options.Value;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ---- Configuration ----------------------------------------------------------------------------------

    /// <summary>The stored configuration of an event, or the catalogue defaults when nothing was stored yet.</summary>
    public async Task<NotificationEventSetting> SettingAsync(NotificationEventDefinition def, CancellationToken ct) =>
        await db.NotificationEventSettings.AsNoTracking().FirstOrDefaultAsync(s => s.EventKey == def.Key, ct) ?? Defaults(def);

    public static NotificationEventSetting Defaults(NotificationEventDefinition d) => new()
    {
        EventKey = d.Key, Enabled = true, InApp = d.DefaultInApp, Email = d.DefaultEmail, RolesJson = "[]", UserIdsJson = "[]",
        ToBuildingManagers = d.DefaultToBuildingManagers, ToAssignedTechnician = d.DefaultToTechnician, ToRequester = d.DefaultToRequester,
        LeadDays = d.DefaultLeadDays, Optional = d.DefaultOptional, SubjectEn = d.SubjectEn, SubjectAr = d.SubjectAr, BodyEn = d.BodyEn, BodyAr = d.BodyAr
    };

    public static List<string> Roles(NotificationEventSetting s) => Deserialize<string>(s.RolesJson);
    public static List<Guid> UserIds(NotificationEventSetting s) => Deserialize<Guid>(s.UserIdsJson);
    private static List<T> Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, Json) ?? []; } catch (JsonException) { return []; }
    }
    public static string Serialize<T>(IEnumerable<T> values) => JsonSerializer.Serialize(values.Distinct().ToList(), Json);

    private async Task<int> LeadDaysAsync(string eventKey, CancellationToken ct)
    {
        var def = NotificationCatalog.Get(eventKey);
        var s = await SettingAsync(def, ct);
        return Math.Max(0, s.LeadDays ?? def.DefaultLeadDays ?? 0);
    }

    // ---- Raising ----------------------------------------------------------------------------------------

    public async Task<int> RaiseAsync(string eventKey, NotificationContext ctx, CancellationToken ct)
    {
        var def = NotificationCatalog.Get(eventKey);
        var s = await SettingAsync(def, ct);
        if (!s.Enabled || (!s.InApp && !s.Email)) return 0;

        var ids = await ResolveRecipientsAsync(def, s, ctx, ct);
        ids.ExceptWith(ctx.ExcludeUserIds);
        if (ids.Count == 0) return 0;

        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.Email, u.EmailNotifications, u.PreferredLanguage }).ToListAsync(ct);
        var prefs = s.Optional
            ? await db.UserNotificationPreferences.AsNoTracking().Where(p => p.EventKey == def.Key && ids.Contains(p.UserId)).ToDictionaryAsync(p => p.UserId, ct)
            : [];
        var already = await AlreadyNotifiedAsync(ctx.DedupeKey, ids, ct);

        var now = clock.GetUtcNow();
        var added = 0;
        foreach (var u in users)
        {
            if (already.Contains(u.Id)) continue;
            prefs.TryGetValue(u.Id, out var pref);
            var inApp = s.InApp && (pref?.InApp ?? true);
            var email = s.Email && u.EmailNotifications && u.Email.Contains('@') && (pref?.Email ?? true);
            if (!inApp && !email) continue;

            var arabic = string.Equals(u.PreferredLanguage, "ar", StringComparison.OrdinalIgnoreCase);
            var subject = NotificationTemplates.Render(NotificationTemplates.Pick(s.SubjectEn, s.SubjectAr, arabic), ctx.Values, arabic);
            var body = NotificationTemplates.Render(NotificationTemplates.Pick(s.BodyEn, s.BodyAr, arabic), ctx.Values, arabic);
            if (subject.Length == 0) subject = def.Key;

            Notification? n = null;
            if (inApp)
            {
                n = new Notification
                {
                    Id = Guid.NewGuid(), UserId = u.Id, Type = def.Type, Title = Truncate(subject, 200), Body = Truncate(body, 2000), Link = ctx.Link,
                    CreatedAt = now, DedupeKey = ctx.DedupeKey, EmailStatus = email ? NotificationEmailStatus.Pending : NotificationEmailStatus.NotRequested,
                    NextEmailAttemptAt = email ? now : null
                };
                db.Notifications.Add(n);
            }
            if (email)
                outbox.Enqueue(new EmailMessage([u.Email], subject, EmailBody(body, ctx.Link, arabic, now)), EmailOutboxMessage.KindNotification, u.Id, n?.Id, ctx.DedupeKey);
            added++;
        }
        if (added > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogDebug("Notification {Event}: {Count} recipient(s)", def.Key, added);
        }
        return added;
    }

    private async Task<HashSet<Guid>> ResolveRecipientsAsync(NotificationEventDefinition def, NotificationEventSetting s, NotificationContext ctx, CancellationToken ct)
    {
        var ids = new HashSet<Guid>();
        List<Guid>? managers = null;
        async Task<List<Guid>> ManagersAsync() => managers ??= def.ManagerPermission is null ? [] : await UsersWithPermissionAsync(def.ManagerPermission, ctx.BuildingCode, ct);

        if (s.ToBuildingManagers && def.SupportsBuildingManagers) ids.UnionWith(await ManagersAsync());
        if (s.ToAssignedTechnician && def.SupportsTechnician)
        {
            // A record without a technician falls back to the building's managers, so an unassigned overdue request is never silent.
            if (ctx.TechnicianUserId is { } tech) ids.Add(tech);
            else ids.UnionWith(await ManagersAsync());
        }
        if (s.ToRequester && def.SupportsRequester && ctx.RequesterUserId is { } requester) ids.Add(requester);

        var roles = Roles(s);
        if (roles.Count > 0)
        {
            var q = db.Users.Where(u => u.IsActive && u.Roles.Any(r => roles.Contains(r.Role.Name)));
            if (ctx.BuildingCode is { } code) q = q.Where(u => u.AllBuildings || u.Buildings.Any(b => b.Building.Code == code));
            ids.UnionWith(await q.Select(u => u.Id).ToListAsync(ct));
        }
        var named = UserIds(s);
        if (named.Count > 0) ids.UnionWith(await db.Users.Where(u => u.IsActive && named.Contains(u.Id)).Select(u => u.Id).ToListAsync(ct));
        return ids;
    }

    private async Task<HashSet<Guid>> AlreadyNotifiedAsync(string? dedupeKey, HashSet<Guid> ids, CancellationToken ct)
    {
        if (dedupeKey is null) return [];
        var done = (await db.Notifications.Where(n => n.DedupeKey == dedupeKey && ids.Contains(n.UserId)).Select(n => n.UserId).ToListAsync(ct)).ToHashSet();
        done.UnionWith(await db.EmailOutbox.Where(m => m.DedupeKey == dedupeKey && m.UserId != null && ids.Contains(m.UserId.Value)).Select(m => m.UserId!.Value).ToListAsync(ct));
        done.UnionWith(db.ChangeTracker.Entries<Notification>().Where(e => e.Entity.DedupeKey == dedupeKey).Select(e => e.Entity.UserId));
        done.UnionWith(db.ChangeTracker.Entries<EmailOutboxMessage>().Where(e => e.Entity.DedupeKey == dedupeKey && e.Entity.UserId is not null).Select(e => e.Entity.UserId!.Value));
        return done;
    }

    /// <summary>Active users who hold the permission (directly or through an all-permissions role) and may see the building.</summary>
    public async Task<List<Guid>> UsersWithPermissionAsync(string permission, string? buildingCode, CancellationToken ct)
    {
        var q = db.Users.Where(u => u.IsActive && u.Roles.Any(r => r.Role.GrantsAllPermissions || r.Role.Permissions.Any(p => p.Permission.Name == permission)));
        if (buildingCode is not null) q = q.Where(u => u.AllBuildings || u.Buildings.Any(b => b.Building.Code == buildingCode));
        return await q.Select(u => u.Id).ToListAsync(ct);
    }

    private string EmailBody(string body, string? link, bool arabic, DateTimeOffset now)
    {
        var absolute = link is null ? null : string.IsNullOrWhiteSpace(_opt.WebBaseUrl) ? link : _opt.WebBaseUrl.TrimEnd('/') + link;
        return arabic
            ? $"{body}\r\n\r\n{(absolute is null ? "" : $"افتح: {absolute}\r\n\r\n")}— إسكان CPC ({now:yyyy-MM-dd HH:mm} UTC). تصلك هذه الرسالة لأن إشعارات البريد الإلكتروني مفعّلة لحسابك."
            : $"{body}\r\n\r\n{(absolute is null ? "" : $"Open: {absolute}\r\n\r\n")}— CPC Accommodation ({now:yyyy-MM-dd HH:mm} UTC). You receive this because e-mail notifications are switched on for your account.";
    }

    // ---- Triggers called by the workflows ------------------------------------------------------------

    public async Task<int> RequestCreatedAsync(MaintenanceRequest mr, Guid byUserId, CancellationToken ct)
    {
        var category = await CategoryAsync(mr.Category, ct);
        var ctx = new NotificationContext { BuildingCode = mr.Building.Code, RequesterUserId = mr.ReportedByUserId, Link = $"/maintenance/{mr.Id}" }
            .Set("RequestNumber", mr.Number).Set("Location", Where(mr)).Set("Building", mr.Building.Name, mr.Building.NameAr).Set("Category", category)
            .Set("Priority", Priority(mr.Priority)).Set("Description", Summary(mr.Description)).Set("ReportedBy", mr.ReportedByName).Set("DueDate", mr.DueAt)
            .Exclude(byUserId);
        return await RaiseAsync(NotificationEvents.MaintenanceRequestCreated, ctx, ct);
    }

    public Task<int> RequestAssignedAsync(MaintenanceRequest mr, Guid technicianId, Guid byUserId, string byName, CancellationToken ct)
    {
        if (technicianId == byUserId) return Task.FromResult(0);
        var ctx = new NotificationContext { BuildingCode = mr.Building.Code, TechnicianUserId = technicianId, RequesterUserId = mr.ReportedByUserId, Link = $"/maintenance/{mr.Id}" }
            .Set("RequestNumber", mr.Number).Set("Location", Where(mr)).Set("Building", mr.Building.Name, mr.Building.NameAr).Set("Description", Summary(mr.Description))
            .Set("Priority", Priority(mr.Priority)).Set("DueDate", mr.DueAt).Set("AssignedBy", byName).Set("Technician", mr.Technician?.FullName, mr.Technician?.FullNameAr)
            .Exclude(byUserId);
        return RaiseAsync(NotificationEvents.MaintenanceRequestAssigned, ctx, ct);
    }

    public Task<int> RequestCompletedAsync(MaintenanceRequest mr, Guid byUserId, string byName, CancellationToken ct)
    {
        var ctx = new NotificationContext { BuildingCode = mr.Building.Code, RequesterUserId = mr.ReportedByUserId, TechnicianUserId = mr.TechnicianId, Link = $"/maintenance/{mr.Id}", DedupeKey = $"mr-completed:{mr.Id}" }
            .Set("RequestNumber", mr.Number).Set("Location", Where(mr)).Set("Building", mr.Building.Name, mr.Building.NameAr).Set("Description", Summary(mr.Description))
            .Set("CompletedBy", byName).Set("Technician", mr.Technician?.FullName, mr.Technician?.FullNameAr).Set("CompletedAt", mr.CompletedAt)
            .Exclude(byUserId);
        return RaiseAsync(NotificationEvents.MaintenanceRequestCompleted, ctx, ct);
    }

    public Task<int> MovementApprovalRequestedAsync(Movement m, CancellationToken ct)
    {
        var ctx = new NotificationContext { BuildingCode = BuildingOf(m), RequesterUserId = m.RequestedByUserId, Link = $"/movements/{m.Id}", DedupeKey = $"mv-approval:{m.Id}" }
            .Set("MovementNumber", m.Number).Set("MovementType", TypeWords(m.Type)).Set("WorkerName", m.Worker.FullName, m.Worker.FullNameAr).Set("EmployeeNumber", m.Worker.EmployeeNumber)
            .Set("From", m.FromLocation ?? "—").Set("To", m.ToLocation ?? "—").Set("RequestedBy", m.RequestedByName)
            .Set("OverContractNote", m.OverContract ? new TemplateValue("The employer is over its contracted beds.", "صاحب العمل تجاوز الأسرّة المتعاقد عليها.") : new TemplateValue(""))
            .Exclude(m.RequestedByUserId);
        return RaiseAsync(NotificationEvents.MovementApprovalRequested, ctx, ct);
    }

    /// <summary>A pending batch gets one notification per approver rather than one per movement.</summary>
    public Task<int> BulkApprovalRequestedAsync(Guid batchId, int count, MovementType type, Movement first, CancellationToken ct)
    {
        var ctx = new NotificationContext { BuildingCode = BuildingOf(first), RequesterUserId = first.RequestedByUserId, Link = "/movements?pending=true", DedupeKey = $"mv-approval-batch:{batchId}" }
            .Set("Count", count).Set("MovementType", TypeWords(type)).Set("FirstNumber", first.Number).Set("RequestedBy", first.RequestedByName)
            .Exclude(first.RequestedByUserId);
        return RaiseAsync(NotificationEvents.MovementBatchApprovalRequested, ctx, ct);
    }

    public Task<int> MovementDecidedAsync(Movement m, CancellationToken ct)
    {
        var ctx = new NotificationContext { BuildingCode = BuildingOf(m), RequesterUserId = m.RequestedByUserId, Link = $"/movements/{m.Id}", DedupeKey = $"mv-decided:{m.Id}" }
            .Set("MovementNumber", m.Number).Set("MovementType", TypeWords(m.Type)).Set("WorkerName", m.Worker.FullName, m.Worker.FullNameAr)
            .Set("From", m.FromLocation ?? "—").Set("To", m.ToLocation ?? "—").Set("Decision", Decision(m.Status)).Set("DecidedBy", m.DecidedByName)
            .Set("DecisionNote", m.DecisionNote is null ? new TemplateValue("") : new TemplateValue($"Note: {m.DecisionNote}", $"ملاحظة: {m.DecisionNote}"))
            .Exclude(m.DecidedByUserId);
        return RaiseAsync(NotificationEvents.MovementDecided, ctx, ct);
    }

    public Task<int> ReservationExpiredAsync(Movement m, CancellationToken ct) =>
        RaiseAsync(NotificationEvents.ReservationExpired, ReservationContext(m, $"mv-expired:{m.Id}"), ct);

    private NotificationContext ReservationContext(Movement m, string dedupe) =>
        new NotificationContext { BuildingCode = BuildingOf(m), RequesterUserId = m.RequestedByUserId, Link = $"/movements/{m.Id}", DedupeKey = dedupe }
            .Set("MovementNumber", m.Number).Set("WorkerName", m.Worker.FullName, m.Worker.FullNameAr).Set("Location", m.ToLocation ?? "—").Set("ReservedUntil", m.ReservedUntil ?? clock.GetUtcNow());

    public Task<int> InventoryCountSubmittedAsync(InventoryReport r, CancellationToken ct)
    {
        var ctx = new NotificationContext { BuildingCode = r.Building.Code, RequesterUserId = r.CountedByUserId, Link = $"/inventory/reports/{r.Id}", DedupeKey = $"inv-count:{r.Id}" }
            .Set("Building", r.Building.Code).Set("Room", r.Room is null ? new TemplateValue("(whole building)", "(المبنى كاملاً)") : new TemplateValue($"/ {r.Room.Number}"))
            .Set("CountedBy", r.CountedByName).Set("BedsCounted", r.BedsCounted).Set("Discrepancies", r.Discrepancies).Set("CountedAt", r.CountedAt)
            .Exclude(r.CountedByUserId);
        return RaiseAsync(NotificationEvents.InventoryCountSubmitted, ctx, ct);
    }

    public Task<int> UserAccountCreatedAsync(AppUser user, IEnumerable<Role> roles, string createdByName, Guid createdById, CancellationToken ct)
    {
        var list = roles.ToList();
        var ctx = new NotificationContext { RequesterUserId = user.Id, Link = "/profile", DedupeKey = $"user-created:{user.Id}" }
            .Set("FullName", user.FullName, user.FullNameAr).Set("EmployeeNumber", user.EmployeeNumber).Set("Email", user.Email)
            .Set("Roles", string.Join(", ", list.Select(r => r.Name)), string.Join("، ", list.Select(r => r.NameAr ?? r.Name)))
            .Set("CreatedBy", createdByName).Set("WebUrl", _opt.WebBaseUrl ?? "")
            .Exclude(createdById);
        return RaiseAsync(NotificationEvents.UserAccountCreated, ctx, ct);
    }

    public Task<int> PasswordChangedAsync(AppUser user, string changedByName, CancellationToken ct)
    {
        var ctx = new NotificationContext { RequesterUserId = user.Id, Link = "/profile" }
            .Set("FullName", user.FullName, user.FullNameAr).Set("ChangedBy", changedByName).Set("ChangedAt", clock.GetUtcNow());
        return RaiseAsync(NotificationEvents.PasswordChanged, ctx, ct);
    }

    // ---- Sweeps (idempotent through dedupe keys) ---------------------------------------------------

    /// <summary>
    /// Finds conditions that need telling about and notifies once per condition. <paramref name="daily"/> adds the
    /// "approaching" checks (contracts, identity documents, bed end dates, preventive visits due), which the dispatcher
    /// runs once a day. Saves; returns how many notifications were added.
    /// </summary>
    public async Task<int> SweepAsync(DateTimeOffset now, CancellationToken ct, bool daily = true)
    {
        var added = 0;
        added += await OverdueRequestsAsync(now, ct);
        added += await OverdueVisitsAsync(now, ct);
        added += await ExpiringReservationsAsync(now, ct);
        if (daily)
        {
            added += await ContractsAsync(now, ct);
            added += await IdentityExpiryAsync(now, ct);
            added += await BedEndDatesAsync(now, ct);
            added += await PreventiveVisitsDueAsync(now, ct);
        }
        if (added > 0) await db.SaveChangesAsync(ct);
        return added;
    }

    private async Task<int> OverdueRequestsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var overdue = await db.MaintenanceRequests.Include(r => r.Building).Include(r => r.Room).Include(r => r.Technician)
            .Where(r => r.Status != MaintenanceStatus.Completed && r.Status != MaintenanceStatus.Cancelled && r.DueAt < now)
            .ToListAsync(ct);
        var added = 0;
        foreach (var mr in overdue)
        {
            var ctx = new NotificationContext { BuildingCode = mr.Building.Code, TechnicianUserId = mr.TechnicianId, RequesterUserId = mr.ReportedByUserId, Link = $"/maintenance/{mr.Id}", DedupeKey = $"mr-overdue:{mr.Id}" }
                .Set("RequestNumber", mr.Number).Set("Location", Where(mr)).Set("Building", mr.Building.Name, mr.Building.NameAr).Set("Description", Summary(mr.Description))
                .Set("DueDate", mr.DueAt).Set("Status", Status(mr.Status)).Set("Technician", mr.Technician?.FullName, mr.Technician?.FullNameAr);
            added += await RaiseAsync(NotificationEvents.MaintenanceRequestOverdue, ctx, ct);
        }
        return added;
    }

    private async Task<int> OverdueVisitsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var overdue = await db.PreventiveOccurrences.Include(o => o.Plan).ThenInclude(p => p.Building).Include(o => o.Technician)
            .Where(o => (o.Status == PreventiveOccurrenceStatus.Scheduled || o.Status == PreventiveOccurrenceStatus.InProgress) && o.DueAt < now)
            .ToListAsync(ct);
        var added = 0;
        foreach (var o in overdue)
            added += await RaiseAsync(NotificationEvents.PreventiveVisitOverdue, VisitContext(o, $"pv-overdue:{o.Id}"), ct);
        return added;
    }

    private async Task<int> PreventiveVisitsDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        var lead = await LeadDaysAsync(NotificationEvents.PreventiveVisitDue, ct);
        var limit = now.AddDays(lead + 1);
        var due = await db.PreventiveOccurrences.Include(o => o.Plan).ThenInclude(p => p.Building).Include(o => o.Technician)
            .Where(o => o.Status == PreventiveOccurrenceStatus.Scheduled && o.DueAt >= now && o.DueAt < limit)
            .ToListAsync(ct);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var added = 0;
        foreach (var o in due)
        {
            var ctx = VisitContext(o, $"pv-due:{o.Id}:{o.DueAt:yyyyMMdd}");
            ctx.Set("DaysLeft", Math.Max(0, DateOnly.FromDateTime(o.DueAt.UtcDateTime).DayNumber - today.DayNumber));
            added += await RaiseAsync(NotificationEvents.PreventiveVisitDue, ctx, ct);
        }
        return added;
    }

    private static NotificationContext VisitContext(PreventiveOccurrence o, string dedupe) =>
        new NotificationContext { BuildingCode = o.Plan.Building.Code, TechnicianUserId = o.TechnicianId ?? o.Plan.TechnicianId, Link = $"/maintenance/preventive/visits/{o.Id}", DedupeKey = dedupe }
            .Set("PlanTitle", o.Plan.Title).Set("Building", o.Plan.Building.Code).Set("DueDate", o.DueAt).Set("Category", o.Plan.Category)
            .Set("Technician", o.Technician?.FullName, o.Technician?.FullNameAr);

    private async Task<int> ExpiringReservationsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var limit = now.AddHours(2);
        var expiring = await db.Movements.Include(m => m.Worker)
            .Where(m => m.Type == MovementType.Reservation && m.Status == MovementStatus.Executed && m.ReservedUntil != null && m.ReservedUntil > now && m.ReservedUntil <= limit
                        && m.ToBed != null && m.ToBed.Status == BedStatus.Reserved && m.ToBed.ReservedForWorkerId == m.WorkerId)
            .ToListAsync(ct);
        var added = 0;
        foreach (var m in expiring)
            added += await RaiseAsync(NotificationEvents.ReservationExpiring, ReservationContext(m, $"mv-expiring:{m.Id}"), ct);
        return added;
    }

    private async Task<int> ContractsAsync(DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var limit = today.AddDays(await LeadDaysAsync(NotificationEvents.ContractExpiring, ct));
        var contracts = await db.EmployerContracts.Include(c => c.Employer)
            .Where(c => c.IsActive && c.EndDate <= limit && c.EndDate >= today.AddDays(-7))
            .ToListAsync(ct);
        var added = 0;
        foreach (var c in contracts)
        {
            var daysLeft = c.EndDate.DayNumber - today.DayNumber;
            var ctx = new NotificationContext { Link = "/contracts" }
                .Set("ContractNumber", c.Number).Set("Employer", c.Employer.Name, c.Employer.NameAr).Set("ContractedBeds", c.ContractedBeds).Set("EndDate", c.EndDate);
            if (daysLeft >= 0)
            {
                ctx.DedupeKey = $"ct-expiring:{c.Id}:{c.EndDate:yyyyMMdd}";
                ctx.Set("DaysLeft", daysLeft);
                added += await RaiseAsync(NotificationEvents.ContractExpiring, ctx, ct);
            }
            else
            {
                ctx.DedupeKey = $"ct-expired:{c.Id}:{c.EndDate:yyyyMMdd}";
                added += await RaiseAsync(NotificationEvents.ContractExpired, ctx, ct);
            }
        }
        return added;
    }

    /// <summary>National ID / Iqama expiry: once per worker per expiry date, within the configured lead time, to the worker editors of the worker's building (estate-wide when unhoused).</summary>
    private async Task<int> IdentityExpiryAsync(DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var limit = today.AddDays(await LeadDaysAsync(NotificationEvents.IdentityExpiring, ct));
        var workers = await db.Workers.AsNoTracking()
            .Where(w => w.IsActive && w.NationalIdExpiry != null && w.NationalIdExpiry <= limit && w.NationalIdExpiry >= today.AddDays(-30))
            .Select(w => new { w.Id, w.FullName, w.FullNameAr, w.EmployeeNumber, Employer = w.Employer.Name, EmployerAr = w.Employer.NameAr, Expiry = w.NationalIdExpiry!.Value,
                BuildingCode = db.Beds.Where(b => b.WorkerId == w.Id).Select(b => b.Room.Building.Code).FirstOrDefault() })
            .ToListAsync(ct);
        var added = 0;
        foreach (var w in workers)
        {
            var daysLeft = w.Expiry.DayNumber - today.DayNumber;
            var ctx = new NotificationContext { BuildingCode = w.BuildingCode, Link = $"/workers?search={Uri.EscapeDataString(w.EmployeeNumber)}", DedupeKey = $"id-expiry:{w.Id}:{w.Expiry:yyyyMMdd}" }
                .Set("WorkerName", w.FullName, w.FullNameAr).Set("EmployeeNumber", w.EmployeeNumber).Set("Employer", w.Employer, w.EmployerAr).Set("ExpiryDate", w.Expiry)
                .Set("DaysLeft", Math.Max(daysLeft, 0)).Set("Building", w.BuildingCode ?? "—");
            added += await RaiseAsync(daysLeft >= 0 ? NotificationEvents.IdentityExpiring : NotificationEvents.IdentityExpired, ctx, ct);
        }
        return added;
    }

    /// <summary>Housed workers whose expected check-out falls within the lead time: once per worker and date, to the movement editors of the building.</summary>
    private async Task<int> BedEndDatesAsync(DateTimeOffset now, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var limit = today.AddDays(await LeadDaysAsync(NotificationEvents.BedEndDateApproaching, ct));
        var rows = await db.Beds.AsNoTracking()
            .Where(b => b.WorkerId != null && b.Worker!.IsActive && b.Worker.ExpectedCheckOut != null && b.Worker.ExpectedCheckOut >= today && b.Worker.ExpectedCheckOut <= limit)
            .Select(b => new { b.Worker!.Id, b.Worker.FullName, b.Worker.FullNameAr, b.Worker.EmployeeNumber, Employer = b.Worker.Employer.Name, EmployerAr = b.Worker.Employer.NameAr,
                EndDate = b.Worker.ExpectedCheckOut!.Value, BuildingCode = b.Room.Building.Code, Location = b.Room.Building.Code + " / " + b.Room.Number + " / " + b.Code })
            .ToListAsync(ct);
        var added = 0;
        foreach (var r in rows)
        {
            var ctx = new NotificationContext { BuildingCode = r.BuildingCode, Link = $"/workers?search={Uri.EscapeDataString(r.EmployeeNumber)}", DedupeKey = $"bed-end:{r.Id}:{r.EndDate:yyyyMMdd}" }
                .Set("WorkerName", r.FullName, r.FullNameAr).Set("EmployeeNumber", r.EmployeeNumber).Set("Employer", r.Employer, r.EmployerAr).Set("Location", r.Location)
                .Set("Building", r.BuildingCode).Set("EndDate", r.EndDate).Set("DaysLeft", r.EndDate.DayNumber - today.DayNumber);
            added += await RaiseAsync(NotificationEvents.BedEndDateApproaching, ctx, ct);
        }
        return added;
    }

    // ---- Text helpers ----------------------------------------------------------------------------

    private async Task<TemplateValue> CategoryAsync(string code, CancellationToken ct)
    {
        var item = await db.LookupItems.AsNoTracking().Where(x => x.Kind == LookupKind.MaintenanceCategory && x.Code == code).Select(x => new { x.Name, x.NameAr }).FirstOrDefaultAsync(ct);
        return item is null ? new TemplateValue(code) : new TemplateValue(item.Name, item.NameAr);
    }

    private static string Where(MaintenanceRequest mr) => mr.Room is null ? mr.Building.Code : $"{mr.Building.Code} / {mr.Room.Number}";
    private static string Summary(string text) => text.Length <= 140 ? text : text[..137] + "…";
    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
    /// <summary>The building code is the first segment of the "B1 / 101 / A" location snapshot, so no navigation has to be loaded.</summary>
    private static string? BuildingOf(Movement m) => (m.ToLocation ?? m.FromLocation)?.Split('/')[0].Trim();

    public static TemplateValue Priority(MaintenancePriority p) => p switch
    {
        MaintenancePriority.Low => new("low", "منخفضة"),
        MaintenancePriority.Normal => new("normal", "عادية"),
        MaintenancePriority.High => new("high", "عالية"),
        MaintenancePriority.Urgent => new("urgent", "عاجلة"),
        _ => new(ServerText.Words(p))
    };

    public static TemplateValue Status(MaintenanceStatus s) => s switch
    {
        MaintenanceStatus.New => new("new", "جديد"),
        MaintenanceStatus.Assigned => new("assigned", "مُسند"),
        MaintenanceStatus.InProgress => new("in progress", "قيد التنفيذ"),
        MaintenanceStatus.OnHold => new("on hold", "معلّق"),
        MaintenanceStatus.Completed => new("completed", "مكتمل"),
        MaintenanceStatus.Cancelled => new("cancelled", "ملغي"),
        _ => new(ServerText.Words(s))
    };

    /// <summary>"approved" / "rejected" / "cancelled" (Executed is a decision that was approved and carried out).</summary>
    public static TemplateValue Decision(MovementStatus s) => s switch
    {
        MovementStatus.Approved or MovementStatus.Executed => new("approved", "تمت الموافقة عليها"),
        MovementStatus.Rejected => new("rejected", "رُفضت"),
        MovementStatus.Cancelled => new("cancelled", "أُلغيت"),
        _ => new(s.ToString().ToLowerInvariant())
    };

    /// <summary>"Check-in", "Move-out", ... with the Arabic movement words.</summary>
    public static TemplateValue TypeWords(MovementType t) => t switch
    {
        MovementType.Reservation => new("Reservation", "حجز"),
        MovementType.CheckIn => new("Check-in", "تسجيل دخول"),
        MovementType.Transfer => new("Transfer", "نقل"),
        MovementType.CheckOut => new("Check-out", "تسجيل خروج"),
        MovementType.MoveOut => new("Move-out", "خروج نهائي"),
        _ => new(t.ToString())
    };
}

/// <summary>
/// Every minute: runs the sweeps (the daily "approaching" checks once a day), runs due report schedules and drains the
/// e-mail outbox. Each pass has its own service scope. The test host turns it off (Notifications:DispatcherEnabled=false)
/// and calls RunOnceAsync directly.
/// </summary>
public sealed class NotificationDispatcher(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, TimeProvider clock, ILogger<NotificationDispatcher> log) : BackgroundService
{
    private DateOnly? _dailyDoneOn;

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

    public async Task<(int Notified, int Emailed, int Reports)> RunOnceAsync(CancellationToken ct, bool forceDaily = false)
    {
        using var scope = scopes.CreateScope();
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var daily = forceDaily || _dailyDoneOn != today;
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var notified = await notifications.SweepAsync(now, ct, daily);
        if (daily) _dailyDoneOn = today;
        var reports = await scope.ServiceProvider.GetRequiredService<ReportScheduleRunner>().RunDueAsync(now, ct);
        var emailed = await scope.ServiceProvider.GetRequiredService<EmailOutbox>().DrainAsync(clock.GetUtcNow(), 50, ct);
        if (notified + emailed + reports > 0) log.LogInformation("Notifications: {Notified} created, {Emailed} e-mailed, {Reports} scheduled report(s) sent", notified, emailed, reports);
        // Same pass keeps the field app's crash-report table bounded (rows older than ClientLog.RetentionDays); one indexed delete, cheap when empty.
        var purged = await Endpoints.ClientLogEndpoints.PurgeAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), now, ct);
        if (purged > 0) log.LogInformation("Client logs: {Purged} report(s) older than {Days} days purged", purged, ClientLog.RetentionDays);
        return (notified, emailed, reports);
    }
}
