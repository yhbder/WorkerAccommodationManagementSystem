using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Accommodation.Api.Infrastructure;
using Accommodation.Contracts.Auth;
using Accommodation.Contracts.Inventory;
using Microsoft.AspNetCore.Http;

namespace Accommodation.Api.Tests;

/// <summary>Thin helpers over HttpClient using the same serializer options as the clients.</summary>
public static class ApiTestClient
{
    public static JsonSerializerOptions Json => ApiJson.Options;

    public static async Task<LoginResponse> LoginAsync(this HttpClient http, TestUser user, string? password = null)
    {
        using var resp = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(user.EmployeeNumber, password ?? user.Password, "tests"), Json);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
    }

    /// <summary>A client carrying a fresh bearer token for the user (completing MFA for administrators with the code the API mailed).</summary>
    public static async Task<HttpClient> AsAsync(this ApiFactory factory, TestUser user)
    {
        var http = factory.CreateClient();
        var login = await http.LoginAsync(user);
        if (login.MfaRequired)
        {
            using var mfa = await http.PostAsJsonAsync("api/auth/mfa", new MfaRequest(login.MfaToken!, factory.LatestMfaCode(user.Email)), Json);
            mfa.EnsureSuccessStatusCode();
            login = (await mfa.Content.ReadFromJsonAsync<LoginResponse>(Json))!;
        }
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return http;
    }

    /// <summary>The 6-digit code from the newest sign-in mail the API wrote to the pickup directory for the address.</summary>
    public static string LatestMfaCode(this ApiFactory factory, string email)
    {
        var dir = Path.Combine(factory.AttachmentsRoot, "mail");
        foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*.eml").OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.CreationTimeUtc))
        {
            var text = File.ReadAllText(file.FullName).Replace("\r\n ", "").Replace("\r\n\t", "");
            if (!text.Contains(email, StringComparison.OrdinalIgnoreCase) || !text.Contains("sign-in code")) continue;
            var m = System.Text.RegularExpressions.Regex.Match(text, @"code is (\d{6})");
            if (m.Success) return m.Groups[1].Value;
        }
        throw new InvalidOperationException($"No sign-in code mail for {email} in {dir}");
    }

    public static async Task<T> GetAsync<T>(this HttpClient http, string url)
    {
        using var resp = await http.GetAsync(url);
        Assert.True(resp.IsSuccessStatusCode, $"GET {url} -> {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return (await resp.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public static Task<HttpResponseMessage> PostAsync<TBody>(this HttpClient http, string url, TBody body, string? idempotencyKey = null)
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body, options: Json) };
        if (idempotencyKey is not null) msg.Headers.Add("Idempotency-Key", idempotencyKey);
        return http.SendAsync(msg);
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage resp)
    {
        Assert.True(resp.IsSuccessStatusCode, $"{resp.RequestMessage?.Method} {resp.RequestMessage?.RequestUri} -> {(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return (await resp.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public static async Task<HttpValidationProblemDetails> ReadProblemAsync(this HttpResponseMessage resp)
    {
        Assert.Contains("application/problem+json", resp.Content.Headers.ContentType?.MediaType ?? "");
        return (await resp.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(Json))!;
    }

    public static async Task<BuildingDto> BuildingAsync(this HttpClient http, string code) =>
        (await http.GetAsync<List<BuildingDto>>("api/buildings/mine")).Single(b => b.Code == code);

    public static Task<BuildingSnapshotDto> SnapshotAsync(this HttpClient http, Guid buildingId) =>
        http.GetAsync<BuildingSnapshotDto>($"api/inventory/buildings/{buildingId}/snapshot");

    /// <summary>
    /// A worker without a bed to move around. The seeded pool of unhoused workers is shared by every test class and
    /// a test that fails before its check-out keeps one, so when the pool is empty a new worker is created instead.
    /// W19001 holds the seeded reservation and is never borrowed. <paramref name="fresh"/> always creates one, for a test
    /// that needs a worker without history (an access command still pending from an earlier check-in is deduplicated).
    /// </summary>
    public static async Task<Accommodation.Contracts.Workers.WorkerDto> UnhousedWorkerAsync(this HttpClient http, string employerCode = "ALR", bool fresh = false)
    {
        if (!fresh)
        {
            var workers = await http.GetAsync<Accommodation.Contracts.Common.PagedResult<Accommodation.Contracts.Workers.WorkerDto>>("api/workers?take=200");
            if (workers.Items.LastOrDefault(w => w.BedId is null && w.EmployeeNumber != "W19001") is { } spare) return spare;
        }
        var employer = (await http.GetAsync<List<Accommodation.Contracts.Workers.EmployerDto>>("api/employers")).Single(e => e.Code == employerCode);
        var number = $"UH{Guid.NewGuid():N}"[..12];
        using var resp = await http.PostAsync("api/workers",
            new Accommodation.Contracts.Workers.SaveWorkerRequest(employer.Id, number, $"Spare {number}", "Indian", $"27{Random.Shared.NextInt64(10_000_000, 99_999_999)}", null, null), Guid.NewGuid().ToString());
        return await resp.ReadAsync<Accommodation.Contracts.Workers.WorkerDto>();
    }

    /// <summary>Decodes the JWT payload the way MauiAuthStateProvider does (no signature check).</summary>
    public static JsonDocument JwtPayload(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        return JsonDocument.Parse(Convert.FromBase64String(payload));
    }
}
