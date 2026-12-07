using System.Security.Claims;
using Accommodation.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Accommodation.Web.Services.Authorization;

public sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>
/// The permission name IS the policy name: [Authorize(Policy = "Users.Edit")] resolves on demand, the
/// same way the API and the mobile app do it. Adding a feature or action needs no registration.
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

    public static bool IsTechnician(this ClaimsPrincipal user) => user.IsInRole(WellKnownRoles.Technician);

    public static string? UserId(this ClaimsPrincipal user) =>
        user.FindFirst(AppClaimTypes.Subject)?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    public static string DisplayName(this ClaimsPrincipal user) =>
        user.FindFirst(AppClaimTypes.Name)?.Value ?? user.Identity?.Name ?? "";

    public static string? EmployeeNumber(this ClaimsPrincipal user) => user.FindFirst("employee")?.Value;
}
