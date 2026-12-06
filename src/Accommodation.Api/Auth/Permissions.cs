using System.Security.Claims;
using Accommodation.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Auth;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// Same pattern as the clients: the permission name IS the policy name, so
/// [Authorize(Policy = "Inventory.View")] / RequireAuthorization("Inventory.View") needs no registration.
/// </summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options)
    : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        var known = await base.GetPolicyAsync(policyName);
        if (known is not null) return known;
        if (!policyName.Contains('.')) return null;

        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(policyName))
            .Build();
    }
}

public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.Can(requirement.Permission)) context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class UserExtensions
{
    public static bool Can(this ClaimsPrincipal user, string permission) =>
        user.HasClaim(AppClaimTypes.Permission, permission) || user.HasClaim(AppClaimTypes.Permission, AppClaimTypes.Wildcard);

    public static bool Can(this ClaimsPrincipal user, string feature, PermissionAction action) =>
        user.Can(Features.Permission(feature, action));

    public static bool HasAllBuildings(this ClaimsPrincipal user) => user.HasClaim(AppClaimTypes.Building, AppClaimTypes.Wildcard);

    public static bool InBuilding(this ClaimsPrincipal user, string buildingCode) =>
        user.HasAllBuildings() || user.HasClaim(AppClaimTypes.Building, buildingCode);

    public static IReadOnlyList<string> Buildings(this ClaimsPrincipal user) =>
        user.FindAll(AppClaimTypes.Building).Select(c => c.Value).ToList();

    public static bool CanViewSensitive(this ClaimsPrincipal user) =>
        user.Can(Features.WorkersViewSensitive) ||
        string.Equals(user.FindFirst(AppClaimTypes.Sensitive)?.Value, "true", StringComparison.OrdinalIgnoreCase);

    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(AppClaimTypes.Subject)?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var id)
            ? id : Guid.Empty;

    public static string DisplayName(this ClaimsPrincipal user) =>
        user.FindFirst(AppClaimTypes.Name)?.Value ?? user.Identity?.Name ?? "unknown";
}
