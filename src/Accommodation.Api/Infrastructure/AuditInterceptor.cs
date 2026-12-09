using System.Text.Json;
using System.Text.Json.Serialization;
using Accommodation.Api.Auth;
using Accommodation.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Runs before every SaveChanges: stamps CreatedBy/CreatedOnUtc on added rows and ModifiedBy/ModifiedOnUtc on
/// updated rows (<see cref="AuditableEntity"/>), and, when the save happens inside an HTTP request, appends one
/// <see cref="AuditEntry"/> per created, modified or deleted business row with the changed values.
/// Join rows (user roles, user buildings, role permissions) and token/replay bookkeeping are stamped but not
/// logged: the endpoints that change them record a readable event through <see cref="AuditLog"/> instead.
/// </summary>
public sealed class AuditInterceptor(IHttpContextAccessor accessor, TimeProvider clock) : SaveChangesInterceptor
{
    public const string Created = "Created";
    public const string Modified = "Modified";
    public const string Deleted = "Deleted";
    private const string Masked = "***";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,          // property names match the DTOs' casing
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly HashSet<Type> NotLogged =
    [
        typeof(AuditEntry), typeof(RefreshToken), typeof(ProcessedIdempotencyKey),
        typeof(UserRole), typeof(UserBuilding), typeof(RolePermission), typeof(MaintenanceEvent),
        typeof(EmailOutboxMessage), typeof(UserNotificationPreference)
    ];

    /// <summary>Bookkeeping columns that never appear in a diff; LastLoginAt is covered by the Login event itself.</summary>
    private static readonly HashSet<string> StampProperties =
    [
        nameof(AuditableEntity.CreatedOnUtc), nameof(AuditableEntity.CreatedByUserId),
        nameof(AuditableEntity.ModifiedOnUtc), nameof(AuditableEntity.ModifiedByUserId),
        nameof(AppUser.LastLoginAt)
    ];

    private static readonly HashSet<string> MaskedProperties = [nameof(AppUser.PasswordHash), nameof(RefreshToken.TokenHash), nameof(SystemSettings.GoogleMapsApiKey), nameof(EmailAccountSettings.PasswordProtected)];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, ct);
    }

    private void Apply(DbContext? db)
    {
        if (db is null) return;
        var http = accessor.HttpContext;
        var user = http?.User;
        var actorId = user is null ? null : NullIfEmpty(user.UserId());
        var actorName = user?.Identity?.IsAuthenticated == true ? user.DisplayName() : null;
        var now = clock.GetUtcNow().UtcDateTime;

        var entries = new List<AuditEntry>();
        foreach (var e in db.ChangeTracker.Entries().ToList())
        {
            // Owned value objects (Address) are tracked as entries of their own; they are folded into their owner's
            // row below, so the log reads "Building modified: address.line …" rather than "Address modified".
            if (e.Metadata.IsOwned()) continue;
            var ownedChanges = OwnedChanges(e);
            if (e.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                if (ownedChanges.Count == 0) continue;
                // Only the owned part changed: stamp the owner too, which also marks the row Modified.
                if (e.Entity is AuditableEntity)
                {
                    e.Property(nameof(AuditableEntity.ModifiedOnUtc)).CurrentValue = now;
                    e.Property(nameof(AuditableEntity.ModifiedByUserId)).CurrentValue = actorId;
                }
            }

            if (e.Entity is AuditableEntity a)
            {
                if (e.State == EntityState.Added)
                {
                    a.CreatedOnUtc = now;
                    a.CreatedByUserId = actorId;
                }
                else if (e.State == EntityState.Modified)
                {
                    a.ModifiedOnUtc = now;
                    a.ModifiedByUserId = actorId;
                }
            }

            if (http is null || NotLogged.Contains(e.Entity.GetType())) continue;
            var entry = Describe(e, ownedChanges, now, actorId, actorName, http);
            if (entry is not null) entries.Add(entry);
        }
        if (entries.Count > 0) db.Set<AuditEntry>().AddRange(entries);
    }

    /// <summary>Changed values of the entry's owned references (e.g. Address), keyed "navigation.property" in camelCase.</summary>
    private static Dictionary<string, object?> OwnedChanges(EntityEntry e)
    {
        var changes = new Dictionary<string, object?>();
        foreach (var r in e.References)
        {
            if (!r.Metadata.TargetEntityType.IsOwned() || r.TargetEntry is not { } owned) continue;
            var prefix = JsonNamingPolicy.CamelCase.ConvertName(r.Metadata.Name) + ".";
            var state = e.State is EntityState.Added or EntityState.Deleted ? e.State : owned.State;
            foreach (var p in owned.Properties)
            {
                if (p.Metadata.IsPrimaryKey() || p.Metadata.IsForeignKey()) continue;
                var key = prefix + JsonNamingPolicy.CamelCase.ConvertName(p.Metadata.Name);
                switch (state)
                {
                    case EntityState.Added when p.CurrentValue is not null:
                        changes[key] = p.CurrentValue;
                        break;
                    case EntityState.Deleted when p.OriginalValue is not null:
                        changes[key] = p.OriginalValue;
                        break;
                    case EntityState.Modified when p.IsModified && !Equals(p.OriginalValue, p.CurrentValue):
                        changes[key] = new { old = p.OriginalValue, @new = p.CurrentValue };
                        break;
                }
            }
        }
        return changes;
    }

    private static AuditEntry? Describe(EntityEntry e, Dictionary<string, object?> ownedChanges, DateTime now, Guid? actorId, string? actorName, HttpContext http)
    {
        var changes = new Dictionary<string, object?>(ownedChanges);
        foreach (var p in e.Properties)
        {
            if (StampProperties.Contains(p.Metadata.Name)) continue;
            var masked = MaskedProperties.Contains(p.Metadata.Name);
            switch (e.State)
            {
                case EntityState.Added:
                    changes[p.Metadata.Name] = masked ? Masked : p.CurrentValue;
                    break;
                case EntityState.Deleted:
                    changes[p.Metadata.Name] = masked ? Masked : p.OriginalValue;
                    break;
                case EntityState.Modified when p.IsModified && !Equals(p.OriginalValue, p.CurrentValue):
                    changes[p.Metadata.Name] = new { old = masked ? Masked : p.OriginalValue, @new = masked ? Masked : p.CurrentValue };
                    break;
            }
        }
        if (e.State == EntityState.Modified && changes.Count == 0) return null;   // nothing really changed

        var key = string.Join("/", e.Properties.Where(p => p.Metadata.IsPrimaryKey()).Select(p => p.CurrentValue?.ToString()));
        return new AuditEntry
        {
            OccurredOnUtc = now,
            ActorUserId = actorId,
            ActorName = actorName,
            Action = e.State switch { EntityState.Added => Created, EntityState.Deleted => Deleted, _ => Modified },
            EntityType = e.Metadata.ClrType.Name,
            EntityId = key.Length > 64 ? key[..64] : key,
            TargetUserId = e.Entity is AppUser u ? u.Id : null,
            Changes = JsonSerializer.Serialize(changes, Json),
            IpAddress = http.Connection.RemoteIpAddress?.ToString(),
            RequestPath = Truncate(http.Request.Path.ToString(), 200)
        };
    }

    private static Guid? NullIfEmpty(Guid id) => id == Guid.Empty ? null : id;

    private static string? Truncate(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];
}
