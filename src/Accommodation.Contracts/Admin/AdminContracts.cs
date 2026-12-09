using Accommodation.Contracts.Common;

namespace Accommodation.Contracts.Admin;

/// <summary>A system user as the administration screens see it (never includes the password hash).</summary>
public sealed record UserDto(
    Guid Id,
    string EmployeeNumber,
    string Email,
    string FullName,
    string? Phone,
    bool IsActive,
    bool MfaRequired,
    bool AllBuildings,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Buildings,
    DateTimeOffset? ValidUntil,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt,
    bool EmailNotifications = true,
    string? FullNameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(FullName, FullNameAr);
}

public sealed record CreateUserRequest(
    string EmployeeNumber,
    string Email,
    string FullName,
    string? Phone,
    string Password,
    bool MfaRequired,
    bool AllBuildings,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Buildings,
    DateTimeOffset? ValidUntil,
    string? FullNameAr = null);

public sealed record UpdateUserRequest(
    string Email,
    string FullName,
    string? Phone,
    bool MfaRequired,
    DateTimeOffset? ValidUntil,
    bool EmailNotifications = true,
    string? FullNameAr = null);

public sealed record SetUserRolesRequest(IReadOnlyList<string> Roles);

/// <summary>AllBuildings = true grants the "*" building claim; otherwise Buildings holds building codes.</summary>
public sealed record SetUserBuildingsRequest(bool AllBuildings, IReadOnlyList<string> Buildings);

public sealed record SetUserActiveRequest(bool IsActive);

public sealed record SetPasswordRequest(string NewPassword);

public sealed class UserFilter
{
    public string? Search { get; set; }
    public string? Role { get; set; }
    public bool? IsActive { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; } = 50;

    public string ToQuery()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Search)) parts.Add($"search={Uri.EscapeDataString(Search)}");
        if (!string.IsNullOrWhiteSpace(Role)) parts.Add($"role={Uri.EscapeDataString(Role)}");
        if (IsActive is not null) parts.Add($"isActive={IsActive.Value.ToString().ToLowerInvariant()}");
        parts.Add($"skip={Skip}");
        parts.Add($"take={Take}");
        return string.Join('&', parts);
    }
}

/// <summary>Permissions are "Feature.Action" names; an Administrator role has GrantsAllPermissions instead of a list.</summary>
public sealed record RoleDto(
    Guid Id,
    string Name,
    string? Description,
    bool GrantsAllPermissions,
    bool IsSystem,
    IReadOnlyList<string> Permissions,
    int UserCount,
    /// <summary>Arabic display name; Name stays the identifier roles are assigned by.</summary>
    string? NameAr = null)
{
    /// <summary>The name for the current UI language: Arabic under "ar" when entered, else English.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => Bilingual.Display(Name, NameAr);
}

public sealed record SaveRoleRequest(string Name, string? Description, IReadOnlyList<string> Permissions, string? NameAr = null);

public sealed record PermissionDto(string Name, string Feature, string Action);
