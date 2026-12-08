using System.Text.Json;
using System.Text.Json.Serialization;
using Accommodation.Api.Auth;
using Accommodation.Api.Data;
using Accommodation.Api.Data.Entities;

namespace Accommodation.Api.Infrastructure;

/// <summary>
/// Records semantic audit events that a row diff would not express well: sign-in attempts, MFA, sign-out,
/// role and building-access changes. Row-level changes are logged automatically by <see cref="AuditInterceptor"/>.
/// </summary>
public sealed class AuditLog(AppDbContext db, IHttpContextAccessor accessor, TimeProvider clock)
{
    public const string Login = "Login";
    public const string LoginFailed = "LoginFailed";
    public const string MfaChallenged = "MfaChallenged";
    public const string MfaFailed = "MfaFailed";
    public const string Logout = "Logout";
    public const string RolesChanged = "RolesChanged";
    public const string BuildingAccessChanged = "BuildingAccessChanged";
    public const string DataImported = "DataImported";
    public const string PasswordResetRequested = "PasswordResetRequested";
    public const string PasswordReset = "PasswordReset";
    public const string PasswordResetFailed = "PasswordResetFailed";
    public const string AccountLocked = "AccountLocked";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>
    /// Appends an event and saves it. The actor defaults to the signed-in user; sign-in events pass the account
    /// explicitly because the request itself is anonymous.
    /// </summary>
    public async Task RecordAsync(string action, Guid? targetUserId, object? details = null,
        string entityType = nameof(AppUser), string? entityId = null, AppUser? actor = null, CancellationToken ct = default)
    {
        var http = accessor.HttpContext;
        var user = http?.User;
        var actorId = actor?.Id ?? (user is null || user.UserId() == Guid.Empty ? null : user.UserId());
        var actorName = actor?.FullName ?? (user?.Identity?.IsAuthenticated == true ? user.DisplayName() : null);

        db.Set<AuditEntry>().Add(new AuditEntry
        {
            OccurredOnUtc = clock.GetUtcNow().UtcDateTime,
            ActorUserId = actorId,
            ActorName = actorName,
            Action = action,
            EntityType = entityType,
            EntityId = entityId ?? targetUserId?.ToString(),
            TargetUserId = targetUserId,
            Changes = details is null ? null : JsonSerializer.Serialize(details, Json),
            IpAddress = http?.Connection.RemoteIpAddress?.ToString(),
            RequestPath = http?.Request.Path.Value is { Length: > 200 } p ? p[..200] : http?.Request.Path.Value
        });
        await db.SaveChangesAsync(ct);
    }
}
