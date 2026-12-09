using Accommodation.Contracts;

namespace Accommodation.Api.Data.Entities;

public sealed class AppUser : AuditableEntity
{
    public Guid Id { get; set; }
    public string EmployeeNumber { get; set; } = "";
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    /// <summary>The name in Arabic letters (optional).</summary>
    public string? FullNameAr { get; set; }
    public string PasswordHash { get; set; } = "";
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Administrators must complete the MFA step after the password.</summary>
    public bool MfaRequired { get; set; }
    /// <summary>When true the user sees every building ("*" claim); otherwise only UserBuildings.</summary>
    public bool AllBuildings { get; set; }
    /// <summary>Send an e-mail copy of in-app notifications (the address is the user's e-mail).</summary>
    public bool EmailNotifications { get; set; } = true;
    /// <summary>"ar" when the user wants notifications and e-mails in Arabic; null or "en" = English.</summary>
    public string? PreferredLanguage { get; set; }
    public DateTimeOffset? ValidUntil { get; set; }
    /// <summary>Hash of the one-time MFA code mailed for the current challenge, its expiry and failed attempts.</summary>
    public string? MfaCodeHash { get; set; }
    public DateTimeOffset? MfaCodeExpiresAt { get; set; }
    public int MfaAttempts { get; set; }
    /// <summary>Wrong passwords since the last successful sign-in; at Auth:LockoutAttempts the account locks until LockedUntil.</summary>
    public int FailedLoginAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    /// <summary>Hash of the outstanding password-reset token and when it stops working.</summary>
    public string? PasswordResetTokenHash { get; set; }
    public DateTimeOffset? PasswordResetExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }
    public List<UserRole> Roles { get; set; } = [];
    public List<UserBuilding> Buildings { get; set; } = [];
    public List<RefreshToken> RefreshTokens { get; set; } = [];
}

public sealed class Role : AuditableEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Arabic display name (optional); Name is the English identifier the code and the seeder use.</summary>
    public string? NameAr { get; set; }
    public string? Description { get; set; }
    /// <summary>Administrator: every permission, emitted as the "*" permission claim.</summary>
    public bool GrantsAllPermissions { get; set; }
    public bool IsSystem { get; set; }
    public List<RolePermission> Permissions { get; set; } = [];
    public List<UserRole> Users { get; set; } = [];
}

public sealed class Permission : AuditableEntity
{
    public Guid Id { get; set; }
    /// <summary>"Feature.Action", e.g. "Inventory.Edit"; also "Workers.ViewSensitive".</summary>
    public string Name { get; set; } = "";
    public string Feature { get; set; } = "";
    public string Action { get; set; } = "";
    public List<RolePermission> Roles { get; set; } = [];
}

public sealed class RolePermission : AuditableEntity
{
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public Guid PermissionId { get; set; }
    public Permission Permission { get; set; } = null!;
}

public sealed class UserRole : AuditableEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
}

public sealed class UserBuilding : AuditableEntity
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid BuildingId { get; set; }
    public Building Building { get; set; } = null!;
}

public sealed class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    /// <summary>SHA-256 of the opaque token handed to the client; the clear token is never stored.</summary>
    public string TokenHash { get; set; } = "";
    public string? Device { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }

    public bool IsActive => RevokedAt is null && ExpiresAt > DateTimeOffset.UtcNow;
}

/// <summary>Replay cache for POSTs carrying an Idempotency-Key header.</summary>
public sealed class ProcessedIdempotencyKey
{
    public string Key { get; set; } = "";
    public Guid UserId { get; set; }
    public string Route { get; set; } = "";
    public int StatusCode { get; set; }
    public string? ResponseBody { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
