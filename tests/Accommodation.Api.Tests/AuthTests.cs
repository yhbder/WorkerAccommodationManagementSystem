using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Accommodation.Contracts.Auth;

namespace Accommodation.Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFactory factory)
{
    [Fact]
    public async Task Technician_login_returns_tokens_with_the_claims_the_mobile_app_expects()
    {
        var http = factory.CreateClient();
        var login = await http.LoginAsync(TestUsers.Sami);

        Assert.False(login.MfaRequired);
        Assert.NotNull(login.AccessToken);
        Assert.NotNull(login.RefreshToken);
        Assert.True(login.ExpiresAt > DateTimeOffset.UtcNow);

        using var payload = ApiTestClient.JwtPayload(login.AccessToken!);
        var root = payload.RootElement;
        Assert.Equal("Sami Noor", root.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("role").ValueKind);
        Assert.Contains("Technician", root.GetProperty("role").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["B1"], root.GetProperty("building").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Contains("Maintenance.Edit", root.GetProperty("permission").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("false", root.GetProperty("sensitive").GetString());
        Assert.True(Guid.TryParse(root.GetProperty("sub").GetString(), out _));
    }

    [Fact]
    public async Task Login_by_email_works_and_wrong_password_is_a_401_problem()
    {
        var http = factory.CreateClient();
        using var ok = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(TestUsers.Ali.Email, TestUsers.Ali.Password, null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        using var bad = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(TestUsers.Ali.Email, "wrong", null), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        var problem = await bad.ReadProblemAsync();
        Assert.Equal("Invalid credentials", problem.Title);
    }

    [Fact]
    public async Task Administrator_gets_an_mfa_challenge_and_only_the_mailed_code_completes_it()
    {
        var http = factory.CreateClient();
        var challenge = await http.LoginAsync(TestUsers.Admin);
        Assert.True(challenge.MfaRequired);
        Assert.NotNull(challenge.MfaToken);
        Assert.Null(challenge.AccessToken);

        using var tooShort = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(challenge.MfaToken!, "12"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, tooShort.StatusCode);

        using var garbage = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest("not-a-token", "123456"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, garbage.StatusCode);

        using var wrong = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(challenge.MfaToken!, "000000"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        using var ok = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(challenge.MfaToken!, factory.LatestMfaCode(TestUsers.Admin.Email)), ApiTestClient.Json);
        var login = await ok.ReadAsync<LoginResponse>();
        using var payload = ApiTestClient.JwtPayload(login.AccessToken!);
        Assert.Equal(["*"], payload.RootElement.GetProperty("permission").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal(["*"], payload.RootElement.GetProperty("building").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.Equal("true", payload.RootElement.GetProperty("sensitive").GetString());
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_logout_revokes_it()
    {
        var http = factory.CreateClient();
        var login = await http.LoginAsync(TestUsers.Ali);

        using var first = await http.PostAsJsonAsync("api/auth/refresh", new RefreshRequest(login.RefreshToken!), ApiTestClient.Json);
        var rotated = await first.ReadAsync<LoginResponse>();
        Assert.NotEqual(login.RefreshToken, rotated.RefreshToken);
        Assert.NotNull(rotated.AccessToken);

        using var reuse = await http.PostAsJsonAsync("api/auth/refresh", new RefreshRequest(login.RefreshToken!), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        using var logout = await http.PostAsJsonAsync("api/auth/logout", new LogoutRequest(rotated.RefreshToken), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using var afterLogout = await http.PostAsJsonAsync("api/auth/refresh", new RefreshRequest(rotated.RefreshToken!), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Me_reflects_the_token_and_anonymous_calls_get_a_401_problem()
    {
        var http = await factory.AsAsync(TestUsers.Noor);
        var me = await http.GetAsync<UserProfileDto>("api/me");
        Assert.Equal("Noor Khalid", me.Name);
        Assert.Equal(["Inventory Clerk"], me.Roles);
        Assert.Equal(["B1", "B2"], me.Buildings);
        Assert.Contains("Inventory.Edit", me.Permissions);
        Assert.False(me.CanViewSensitive);

        using var anonymous = await factory.CreateClient().GetAsync("api/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal("application/problem+json", anonymous.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Forgot_password_is_a_neutral_200()
    {
        using var resp = await factory.CreateClient().PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequest("nobody@test.local"), ApiTestClient.Json);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }
}
