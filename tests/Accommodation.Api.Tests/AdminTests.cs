using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Accommodation.Contracts;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Common;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class AdminTests(ApiFactory factory)
{
    private static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..Math.Min(28, prefix.Length + 20)];

    private static Task<HttpResponseMessage> PutAsync<T>(HttpClient http, string url, T body) =>
        http.PutAsJsonAsync(url, body, ApiTestClient.Json);

    private static async Task<HttpClient> LoginFreshAsync(ApiFactory f, string user, string password)
    {
        var http = f.CreateClient();
        using var resp = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(user, password, "tests"), ApiTestClient.Json);
        var login = await resp.ReadAsync<LoginResponse>();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return http;
    }

    [Fact]
    public async Task Admin_creates_a_user_whose_roles_and_buildings_show_up_in_their_token()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var employee = Unique("T");
        var password = "Fresh-User-Pass-1";

        using var created = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(employee, $"{employee}@test.local", "Created By Test", "0500000000", password, false, false, ["Technician"], ["B1"], null),
            Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var user = await created.ReadAsync<UserDto>();
        Assert.Equal(["Technician"], user.Roles);
        Assert.Equal(["B1"], user.Buildings);
        Assert.True(user.IsActive);

        var asUser = await LoginFreshAsync(factory, employee, password);
        var me = await asUser.GetAsync<UserProfileDto>("api/me");
        Assert.Equal(["Technician"], me.Roles);
        Assert.Equal(["B1"], me.Buildings);
        Assert.Contains("Maintenance.Edit", me.Permissions);

        // Change roles + building access; the next sign-in reflects it.
        using var roles = await PutAsync(admin, $"api/admin/users/{user.Id}/roles", new SetUserRolesRequest(["Inventory Clerk"]));
        Assert.Equal(["Inventory Clerk"], (await roles.ReadAsync<UserDto>()).Roles);
        using var buildings = await PutAsync(admin, $"api/admin/users/{user.Id}/buildings", new SetUserBuildingsRequest(true, []));
        Assert.True((await buildings.ReadAsync<UserDto>()).AllBuildings);

        var again = await LoginFreshAsync(factory, employee, password);
        var me2 = await again.GetAsync<UserProfileDto>("api/me");
        Assert.Equal(["Inventory Clerk"], me2.Roles);
        Assert.Equal(["*"], me2.Buildings);

        // Listing and filters
        var page = await admin.GetAsync<PagedResult<UserDto>>($"api/admin/users?{new UserFilter { Search = employee }.ToQuery()}");
        Assert.Single(page.Items);
        var clerks = await admin.GetAsync<PagedResult<UserDto>>($"api/admin/users?{new UserFilter { Role = "Inventory Clerk", Take = 100 }.ToQuery()}");
        Assert.Contains(clerks.Items, u => u.Id == user.Id);

        // Profile update + duplicate e-mail guard
        using var updated = await PutAsync(admin, $"api/admin/users/{user.Id}", new UpdateUserRequest($"{employee}@test.local", "Renamed By Test", null, true, null));
        var dto = await updated.ReadAsync<UserDto>();
        Assert.Equal("Renamed By Test", dto.FullName);
        Assert.True(dto.MfaRequired);
        using var dup = await PutAsync(admin, $"api/admin/users/{user.Id}", new UpdateUserRequest(TestUsers.Ali.Email, "x", null, false, null));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
    }

    [Fact]
    public async Task Deactivation_blocks_sign_in_and_revokes_refresh_tokens()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var employee = Unique("D");
        var password = "Deactivate-Pass-1";
        using var created = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(employee, $"{employee}@test.local", "To Deactivate", null, password, false, false, ["Technician"], ["B2"], null), Guid.NewGuid().ToString());
        var user = await created.ReadAsync<UserDto>();

        var plain = factory.CreateClient();
        var login = await plain.LoginAsync(new TestUser(employee, "", "", password, [], []));

        using var off = await PutAsync(admin, $"api/admin/users/{user.Id}/active", new SetUserActiveRequest(false));
        Assert.False((await off.ReadAsync<UserDto>()).IsActive);

        using var blocked = await plain.PostAsJsonAsync("api/auth/login", new LoginRequest(employee, password, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Locked, blocked.StatusCode);
        using var refresh = await plain.PostAsJsonAsync("api/auth/refresh", new RefreshRequest(login.RefreshToken!), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);

        using var on = await PutAsync(admin, $"api/admin/users/{user.Id}/active", new SetUserActiveRequest(true));
        Assert.True((await on.ReadAsync<UserDto>()).IsActive);

        // New password works, old one does not.
        using var pwd = await PutAsync(admin, $"api/admin/users/{user.Id}/password", new SetPasswordRequest("Changed-Pass-22"));
        Assert.Equal(HttpStatusCode.NoContent, pwd.StatusCode);
        using var oldPwd = await plain.PostAsJsonAsync("api/auth/login", new LoginRequest(employee, password, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPwd.StatusCode);
        using var newPwd = await plain.PostAsJsonAsync("api/auth/login", new LoginRequest(employee, "Changed-Pass-22", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, newPwd.StatusCode);

        using var tooShort = await PutAsync(admin, $"api/admin/users/{user.Id}/password", new SetPasswordRequest("short"));
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);

        // Self-deactivation is refused.
        var adminId = (await admin.GetAsync<UserProfileDto>("api/me")).Id;
        using var self = await PutAsync(admin, $"api/admin/users/{adminId}/active", new SetUserActiveRequest(false));
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
    }

    [Fact]
    public async Task Users_without_the_permission_get_403_on_the_admin_endpoints()
    {
        var noor = await factory.AsAsync(TestUsers.Noor);
        using var users = await noor.GetAsync("api/admin/users");
        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
        using var roles = await noor.GetAsync("api/admin/roles");
        Assert.Equal(HttpStatusCode.Forbidden, roles.StatusCode);
        using var create = await noor.PostAsync("api/admin/users",
            new CreateUserRequest("X1", "x1@test.local", "X", null, "Some-Pass-123", false, false, [], [], null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Custom_roles_drive_the_permission_claims_and_system_roles_are_protected()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);

        var permissions = await admin.GetAsync<List<PermissionDto>>("api/admin/permissions");
        Assert.Equal(Features.All.Count * Enum.GetValues<PermissionAction>().Length + 1, permissions.Count);
        Assert.Contains(permissions, p => p.Name == Features.WorkersViewSensitive);

        var roles = await admin.GetAsync<List<RoleDto>>("api/admin/roles");
        var administrator = roles.Single(r => r.GrantsAllPermissions);
        var technician = roles.Single(r => r.Name == WellKnownRoles.Technician);
        Assert.True(technician.IsSystem);
        Assert.Contains("Maintenance.Edit", technician.Permissions);

        var roleName = Unique("Auditor-");
        using var created = await admin.PostAsync("api/admin/roles", new SaveRoleRequest(roleName, "Read-only reporting", ["Dashboard.View", "Reports.View"]), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var role = await created.ReadAsync<RoleDto>();
        Assert.Equal(["Dashboard.View", "Reports.View"], role.Permissions);

        using var unknown = await admin.PostAsync("api/admin/roles", new SaveRoleRequest(Unique("Bad-"), null, ["Nope.View"]), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var employee = Unique("A");
        using var userResp = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(employee, $"{employee}@test.local", "Auditor User", null, "Auditor-Pass-1", false, true, [roleName], [], null), Guid.NewGuid().ToString());
        var user = await userResp.ReadAsync<UserDto>();

        var asAuditor = await LoginFreshAsync(factory, employee, "Auditor-Pass-1");
        var me = await asAuditor.GetAsync<UserProfileDto>("api/me");
        Assert.Equal(["Dashboard.View", "Reports.View"], me.Permissions.OrderBy(p => p).ToArray());
        using var forbidden = await asAuditor.GetAsync("api/workers");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // Edit the matrix: Reports.Export added, Dashboard.View removed; a fresh token reflects it.
        using var edited = await PutAsync(admin, $"api/admin/roles/{role.Id}", new SaveRoleRequest(roleName, null, ["Reports.View", "Reports.Export"]));
        var editedRole = await edited.ReadAsync<RoleDto>();
        Assert.Equal(["Reports.Export", "Reports.View"], editedRole.Permissions);
        Assert.Equal(1, editedRole.UserCount);
        var again = await LoginFreshAsync(factory, employee, "Auditor-Pass-1");
        Assert.Equal(["Reports.Export", "Reports.View"], (await again.GetAsync<UserProfileDto>("api/me")).Permissions.OrderBy(p => p).ToArray());

        // Protections: in use, system, administrator.
        using var inUse = await admin.DeleteAsync($"api/admin/roles/{role.Id}");
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);
        using var sys = await admin.DeleteAsync($"api/admin/roles/{technician.Id}");
        Assert.Equal(HttpStatusCode.Conflict, sys.StatusCode);
        using var renameSys = await PutAsync(admin, $"api/admin/roles/{technician.Id}", new SaveRoleRequest("Techie", null, technician.Permissions));
        Assert.Equal(HttpStatusCode.Conflict, renameSys.StatusCode);
        using var editAdmin = await PutAsync(admin, $"api/admin/roles/{administrator.Id}", new SaveRoleRequest(administrator.Name, null, []));
        Assert.Equal(HttpStatusCode.Conflict, editAdmin.StatusCode);

        // Remove the role from the user, then delete it.
        using var cleared = await PutAsync(admin, $"api/admin/users/{user.Id}/roles", new SetUserRolesRequest([]));
        Assert.Empty((await cleared.ReadAsync<UserDto>()).Roles);
        using var deleted = await admin.DeleteAsync($"api/admin/roles/{role.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await admin.GetAsync($"api/admin/roles/{role.Id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task A_scoped_user_administrator_cannot_grant_what_they_do_not_hold()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);

        var roleName = Unique("B1-Admin-");
        using var roleResp = await admin.PostAsync("api/admin/roles",
            new SaveRoleRequest(roleName, null, ["Users.View", "Users.Edit", "Roles.View"]), Guid.NewGuid().ToString());
        roleResp.EnsureSuccessStatusCode();

        var employee = Unique("S");
        using var userResp = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(employee, $"{employee}@test.local", "Scoped Admin", null, "Scoped-Pass-1", false, false, [roleName], ["B1"], null), Guid.NewGuid().ToString());
        userResp.EnsureSuccessStatusCode();

        var scoped = await LoginFreshAsync(factory, employee, "Scoped-Pass-1");

        // Sees only users inside B1 (or without buildings); never estate-wide users such as the administrator.
        var visible = await scoped.GetAsync<PagedResult<UserDto>>("api/admin/users?take=200");
        Assert.DoesNotContain(visible.Items, u => u.AllBuildings);
        Assert.All(visible.Items, u => Assert.True(u.Buildings.Count == 0 || u.Buildings.Contains("B1")));

        var target = Unique("N");
        using var outside = await scoped.PostAsync("api/admin/users",
            new CreateUserRequest(target, $"{target}@test.local", "New Tech", null, "New-Tech-Pass-1", false, false, ["Technician"], ["B2"], null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, outside.StatusCode);

        using var all = await scoped.PostAsync("api/admin/users",
            new CreateUserRequest(target, $"{target}@test.local", "New Tech", null, "New-Tech-Pass-1", false, true, ["Technician"], [], null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, all.StatusCode);

        using var adminRole = await scoped.PostAsync("api/admin/users",
            new CreateUserRequest(target, $"{target}@test.local", "New Tech", null, "New-Tech-Pass-1", false, false, ["Administrator"], ["B1"], null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, adminRole.StatusCode);

        using var inside = await scoped.PostAsync("api/admin/users",
            new CreateUserRequest(target, $"{target}@test.local", "New Tech", null, "New-Tech-Pass-1", false, false, ["Technician"], ["B1"], null), Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Created, inside.StatusCode);

        // An estate-wide user (the camp manager) is outside a scoped administrator's reach.
        var faisal = (await admin.GetAsync<PagedResult<UserDto>>($"api/admin/users?{new UserFilter { Search = TestUsers.Faisal.EmployeeNumber }.ToQuery()}")).Items.Single();
        using var reach = await scoped.GetAsync($"api/admin/users/{faisal.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, reach.StatusCode);
        using var edit = await PutAsync(scoped, $"api/admin/users/{faisal.Id}/active", new SetUserActiveRequest(false));
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
    }
}
