using System.Net;
using System.Net.Http.Json;
using Accommodation.Contracts.Admin;
using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Accommodation.Api.Tests;

/// <summary>
/// Password guessing: an account locks after the configured number of wrong passwords (423 with the lockout flag, same
/// 401 as before up to that point so the account list cannot be probed), a good password clears the count, an
/// administrator reset unlocks, and the sign-in endpoints throttle a chatty client address with 429.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LockoutTests(ApiFactory factory)
{
    private static async Task<UserDto> NewUserAsync(HttpClient admin, string password)
    {
        var number = $"LK{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        using var created = await admin.PostAsync("api/admin/users",
            new CreateUserRequest(number, $"{number.ToLowerInvariant()}@test.local", $"Lockout {number}", null, password, false, false, ["Inventory Clerk"], ["B1"], null), Guid.NewGuid().ToString());
        return await created.ReadAsync<UserDto>();
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_and_an_administrator_reset_unlocks_it()
    {
        var admin = await factory.AsAsync(TestUsers.Admin);
        const string password = "Lockout-Pass-1";
        var user = await NewUserAsync(admin, password);
        var http = factory.CreateClient();

        // Two wrong, one right: the count starts over.
        for (var i = 0; i < 2; i++)
        {
            using var wrong = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(user.EmployeeNumber, "nope-" + i, "tests"), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }
        using var good = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(user.EmployeeNumber, password, "tests"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);

        // Five wrong in a row: the fifth still answers 401 like the others, the sixth is refused as locked.
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(user.EmployeeNumber, "nope-" + i, "tests"), ApiTestClient.Json);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            Assert.Equal("Invalid credentials", (await wrong.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(ApiTestClient.Json))!.Title);
        }
        using var locked = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(user.EmployeeNumber, password, "tests"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        var problem = await locked.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>(ApiTestClient.Json);
        Assert.Equal("Account locked", problem!.Title);
        Assert.True(problem.Extensions.TryGetValue("locked", out var flag) && flag?.ToString() == "True");
        Assert.True(problem.Extensions.TryGetValue("retryAfterSeconds", out var retry) && int.Parse(retry!.ToString()!) > 0);

        // The lockout is in the audit trail for that user.
        var audit = await admin.GetAsync<PagedResult<AuditEntryDto>>($"api/admin/users/{user.Id}/audit?take=50");
        Assert.Contains(audit.Items, a => a.Action == "AccountLocked");
        Assert.Contains(audit.Items, a => a.Action == "LoginFailed");

        // An administrator password reset clears the lock; the new password signs in at once.
        using var reset = await admin.PutAsJsonAsync($"api/admin/users/{user.Id}/password", new SetPasswordRequest("Lockout-Pass-2"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        using var again = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(user.EmployeeNumber, "Lockout-Pass-2", "tests"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task A_chatty_address_is_throttled_on_the_sign_in_endpoints()
    {
        // A second host on the same database with a tiny per-address budget; the main host keeps its wide one.
        using var throttled = factory.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, cfg) =>
            cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:RequestsPerMinute"] = "3" })));
        var http = throttled.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            using var resp = await http.PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest("nobody@test.local"), ApiTestClient.Json);
            statuses.Add(resp.StatusCode);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests) Assert.Equal("60", resp.Headers.RetryAfter?.ToString());
        }
        Assert.Equal(3, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(2, statuses.Count(s => s == HttpStatusCode.TooManyRequests));

        // Refresh and logout stay outside the budget, so a signed-in client is not cut off by a noisy neighbour.
        using var logout = await http.PostAsJsonAsync("api/auth/logout", new LogoutRequest(null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
    }
}
