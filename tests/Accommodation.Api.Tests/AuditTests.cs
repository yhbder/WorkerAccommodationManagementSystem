using System.Net;
using System.Net.Http.Json;
using Accommodation.Api.Data;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Common;
using Accommodation.Contracts.Workers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class AuditTests(ApiFactory factory)
{
    private static async Task<Guid> UserIdAsync(HttpClient admin, string employeeNumber) =>
        (await admin.GetAsync<PagedResult<UserDto>>($"api/admin/users?{new UserFilter { Search = employeeNumber }.ToQuery()}")).Items.Single().Id;

    private static Task<PagedResult<AuditEntryDto>> HistoryAsync(HttpClient admin, Guid userId, string? action = null) =>
        admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/users/{userId}/audit?take=100{(action is null ? "" : $"&action={action}")}");

    [Fact]
    public async Task Sign_in_attempts_mfa_and_sign_out_appear_in_the_users_history()
    {
        var plain = factory.CreateClient();
        using var bad = await plain.PostAsJsonAsync("api/auth/login", new LoginRequest(TestUsers.Sami.EmployeeNumber, "wrong-password", "audit-test"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        var login = await plain.LoginAsync(TestUsers.Sami);
        using var logout = await plain.PostAsJsonAsync("api/auth/logout", new LogoutRequest(login.RefreshToken), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var admin = await factory.AsAsync(TestUsers.Admin);
        var samiId = await UserIdAsync(admin, TestUsers.Sami.EmployeeNumber);
        var history = await HistoryAsync(admin, samiId);

        var failed = history.Items.First(a => a.Action == "LoginFailed");
        Assert.Equal(samiId, failed.TargetUserId);
        Assert.Null(failed.ActorUserId);
        Assert.Contains("InvalidCredentials", failed.Changes);
        Assert.Contains("audit-test", failed.Changes);          // the device name is kept, the password never is
        Assert.DoesNotContain("wrong-password", failed.Changes);

        var ok = history.Items.First(a => a.Action == "Login");
        Assert.Equal(samiId, ok.ActorUserId);
        Assert.Equal("Sami Noor", ok.ActorName);
        Assert.Contains("\"mfa\":false", ok.Changes);
        Assert.Contains(history.Items, a => a.Action == "Logout" && a.ActorUserId == samiId);

        // Newest first, and the action filter works.
        Assert.True(history.Items[0].OccurredOnUtc >= history.Items[^1].OccurredOnUtc);
        var onlyLogins = await HistoryAsync(admin, samiId, "Login");
        Assert.All(onlyLogins.Items, a => Assert.Equal("Login", a.Action));

        // The administrator's own MFA sign-in is in their history.
        var adminId = Guid.Parse((await admin.GetAsync<UserProfileDto>("api/me")).Id);
        var adminHistory = await HistoryAsync(admin, adminId);
        Assert.Contains(adminHistory.Items, a => a.Action == "MfaChallenged");
        Assert.Contains(adminHistory.Items, a => a.Action == "Login" && a.Changes!.Contains("\"mfa\":true"));
    }

    [Fact]
    public async Task Created_rows_carry_the_creators_id_and_changes_are_logged_with_old_and_new_values()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var adminId = Guid.Parse((await admin.GetAsync<UserProfileDto>("api/me")).Id);
        var employee = $"AU{Guid.NewGuid():N}"[..12];

        using var created = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(employee, $"{employee}@test.local", "Audited User", null, "Audited-Pass-1", false, false, ["Technician"], ["B1"], null), Guid.NewGuid().ToString());
        var user = await created.ReadAsync<UserDto>();
        using var roles = await admin.PutAsJsonAsync($"api/admin/users/{user.Id}/roles", new SetUserRolesRequest(["Inventory Clerk"]), ApiTestClient.Json);
        roles.EnsureSuccessStatusCode();
        using var renamed = await admin.PutAsJsonAsync($"api/admin/users/{user.Id}", new UpdateUserRequest(user.Email, "Audited User Renamed", null, false, null), ApiTestClient.Json);
        renamed.EnsureSuccessStatusCode();
        using var pwd = await admin.PutAsJsonAsync($"api/admin/users/{user.Id}/password", new SetPasswordRequest("Audited-Pass-2"), ApiTestClient.Json);
        pwd.EnsureSuccessStatusCode();

        // Stamps on the row itself.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
            Assert.Equal(adminId, row.CreatedByUserId);
            Assert.True(row.CreatedOnUtc > DateTime.UtcNow.AddMinutes(-5));
            Assert.Equal(adminId, row.ModifiedByUserId);
            Assert.NotNull(row.ModifiedOnUtc);
            Assert.All(await db.UserRoles.AsNoTracking().Where(r => r.UserId == user.Id).ToListAsync(), r => Assert.Equal(adminId, r.CreatedByUserId));
        }

        var history = await HistoryAsync(admin, user.Id);
        var createdEntry = history.Items.Single(a => a.Action == "Created" && a.EntityType == "AppUser");
        Assert.Equal(adminId, createdEntry.ActorUserId);
        Assert.Equal(user.Id, createdEntry.TargetUserId);
        Assert.Contains("\"fullName\":\"Audited User\"", createdEntry.Changes);
        Assert.DoesNotContain("Audited-Pass", createdEntry.Changes);
        Assert.Contains("\"passwordHash\":\"***\"", createdEntry.Changes);

        var rolesEntry = history.Items.Single(a => a.Action == "RolesChanged");
        Assert.Contains("\"before\":[\"Technician\"]", rolesEntry.Changes);
        Assert.Contains("\"after\":[\"Inventory Clerk\"]", rolesEntry.Changes);

        var modified = history.Items.Where(a => a.Action == "Modified" && a.EntityType == "AppUser").ToList();
        Assert.Contains(modified, a => a.Changes!.Contains("\"fullName\":{\"old\":\"Audited User\",\"new\":\"Audited User Renamed\"}"));
        Assert.Contains(modified, a => a.Changes!.Contains("\"passwordHash\":{\"old\":\"***\",\"new\":\"***\"}"));
        Assert.All(history.Items, a => Assert.DoesNotContain("Audited-Pass", a.Changes ?? ""));
    }

    [Fact]
    public async Task Business_rows_are_stamped_too_and_the_history_needs_Users_View()
    {
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var faisalId = Guid.Parse((await faisal.GetAsync<UserProfileDto>("api/me")).Id);
        var employer = (await faisal.GetAsync<List<EmployerDto>>("api/employers")).First();
        using var created = await faisal.PostAsync("api/workers",
            new SaveWorkerRequest(employer.Id, $"WA{Guid.NewGuid():N}"[..12], "Stamped Worker", null, "2777777777", null, null), Guid.NewGuid().ToString());
        var worker = await created.ReadAsync<WorkerDto>();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Workers.AsNoTracking().SingleAsync(w => w.Id == worker.Id);
            Assert.Equal(faisalId, row.CreatedByUserId);
            Assert.Null(row.ModifiedByUserId);
            // Seeded rows are system-created: stamped with a time but no user.
            var seeded = await db.Buildings.AsNoTracking().FirstAsync(b => b.Code == "B1");
            Assert.Null(seeded.CreatedByUserId);
            Assert.True(seeded.CreatedOnUtc > DateTime.UtcNow.AddHours(-1));
        }

        var admin = await factory.AsAsync(TestUsers.Admin);
        var history = await HistoryAsync(admin, faisalId, "Created");
        Assert.Contains(history.Items, a => a.EntityType == "Worker" && a.EntityId == worker.Id.ToString() && a.Changes!.Contains("Stamped Worker"));

        using var forbidden = await faisal.GetAsync($"api/admin/users/{faisalId}/audit");   // Camp Manager has no Users.View
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task The_estate_wide_log_filters_by_action_entity_and_actor_and_respects_building_scope()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        var adminId = Guid.Parse((await admin.GetAsync<UserProfileDto>("api/me")).Id);
        var faisal = await factory.AsAsync(TestUsers.Faisal);
        var faisalId = Guid.Parse((await faisal.GetAsync<UserProfileDto>("api/me")).Id);

        var all = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{new AuditFilter { Take = 200 }.ToQuery()}");
        Assert.True(all.TotalCount > 0);
        Assert.True(all.Items[0].OccurredOnUtc >= all.Items[^1].OccurredOnUtc);

        var logins = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{new AuditFilter { Action = "Login", Take = 200 }.ToQuery()}");
        Assert.NotEmpty(logins.Items);
        Assert.All(logins.Items, a => Assert.Equal("Login", a.Action));

        var users = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{new AuditFilter { EntityType = "AppUser", Action = "Created", Take = 200 }.ToQuery()}");
        Assert.NotEmpty(users.Items);
        Assert.All(users.Items, a => { Assert.Equal("AppUser", a.EntityType); Assert.Equal("Created", a.Action); });

        var byName = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{new AuditFilter { Search = "Faisal", Take = 200 }.ToQuery()}");
        Assert.NotEmpty(byName.Items);
        Assert.All(byName.Items, a => Assert.Equal(faisalId, a.ActorUserId));

        var byId = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{new AuditFilter { Search = adminId.ToString(), Take = 200 }.ToQuery()}");
        Assert.NotEmpty(byId.Items);
        Assert.All(byId.Items, a => Assert.True(a.ActorUserId == adminId || a.TargetUserId == adminId));

        var since = DateTimeOffset.UtcNow.AddMinutes(1);
        var none = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{new AuditFilter { From = since }.ToQuery()}");
        Assert.Equal(0, none.TotalCount);

        // A scoped user administrator (B1 only) never sees the administrator's or the camp manager's entries.
        var roleName = $"B1-Auditor-{Guid.NewGuid():N}"[..24];
        using var role = await admin.PostAsync("api/admin/roles", new SaveRoleRequest(roleName, null, ["Users.View"]), Guid.NewGuid().ToString());
        role.EnsureSuccessStatusCode();
        var employee = $"L{Guid.NewGuid():N}"[..12];
        using var user = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(employee, $"{employee}@test.local", "Scoped Auditor", null, "Scoped-Audit-1", false, false, [roleName], ["B1"], null), Guid.NewGuid().ToString());
        user.EnsureSuccessStatusCode();
        var scoped = factory.CreateClient();
        var login = await scoped.LoginAsync(new TestUser(employee, "", "", "Scoped-Audit-1", [], []));
        scoped.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", login.AccessToken);

        var scopedLog = await scoped.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/audit?{new AuditFilter { Take = 200 }.ToQuery()}");
        Assert.NotEmpty(scopedLog.Items);                       // their own sign-in and creation are inside B1
        Assert.DoesNotContain(scopedLog.Items, a => a.ActorUserId == adminId && a.TargetUserId != null && a.TargetUserId != adminId && a.Action == "Login");
        Assert.DoesNotContain(scopedLog.Items, a => a.ActorUserId == faisalId || a.TargetUserId == faisalId);
        Assert.DoesNotContain(scopedLog.Items, a => a.ActorUserId == null && a.TargetUserId == null);

        using var noPermission = await faisal.GetAsync("api/admin/audit");
        Assert.Equal(HttpStatusCode.Forbidden, noPermission.StatusCode);
    }
}
