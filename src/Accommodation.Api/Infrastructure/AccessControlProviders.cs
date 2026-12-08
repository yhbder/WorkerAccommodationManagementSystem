using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace Accommodation.Api.Infrastructure;

public sealed class AccessControlOptions
{
    public const string Section = "AccessControl";
    /// <summary>Turns the background dispatcher off (the test host drives it by hand).</summary>
    public bool DispatcherEnabled { get; set; } = true;
    public int PollSeconds { get; set; } = 60;
    public int MaxAttempts { get; set; } = 8;
    /// <summary>Use the in-memory stub instead of the HTTP client when the mode is Api (tests, demos without a vendor).</summary>
    public bool UseStub { get; set; }
    /// <summary>Vendor API key, kept in user-secrets (AccessControl:ApiKey).</summary>
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 20;
}

/// <summary>What the platform needs to grant or revoke one person's access to one group. CommandId is the idempotency key.</summary>
public sealed record AccessCredentialRequest(Guid CommandId, string EmployeeNumber, string WorkerName, string GroupCode, string? GroupExternalId, string? BuildingCode);

/// <summary>One credential the platform reports as active.</summary>
public sealed record ExternalCredential(string EmployeeNumber, string GroupCode);

/// <summary>
/// The one integration point with the central access-control platform. Implementations must be safe to call
/// again with the same CommandId (the dispatcher retries). Biometric data never passes through here.
/// </summary>
public interface IAccessControlProvider
{
    string Name { get; }
    /// <summary>Returns the platform's reference for the applied command.</summary>
    Task<string> GrantAsync(AccessCredentialRequest request, CancellationToken ct);
    Task<string> RevokeAsync(AccessCredentialRequest request, CancellationToken ct);
    /// <summary>Active credentials for a group, used by the daily reconciliation.</summary>
    Task<IReadOnlyList<ExternalCredential>> ListAsync(string groupCode, CancellationToken ct);
}

/// <summary>In-memory platform for tests and demos: records every call and can be told to fail.</summary>
public sealed class StubAccessControlProvider : IAccessControlProvider
{
    private readonly object _gate = new();
    private readonly HashSet<(string Employee, string Group)> _credentials = [];

    public string Name => "stub";
    public List<(string Operation, AccessCredentialRequest Request)> Calls { get; } = [];
    /// <summary>When set, every grant/revoke throws with this message until cleared.</summary>
    public string? FailWith { get; set; }

    public Task<string> GrantAsync(AccessCredentialRequest request, CancellationToken ct)
    {
        lock (_gate)
        {
            Calls.Add(("Grant", request));
            if (FailWith is not null) throw new HttpRequestException(FailWith);
            _credentials.Add((request.EmployeeNumber, request.GroupCode));
        }
        return Task.FromResult($"stub-{request.CommandId:N}");
    }

    public Task<string> RevokeAsync(AccessCredentialRequest request, CancellationToken ct)
    {
        lock (_gate)
        {
            Calls.Add(("Revoke", request));
            if (FailWith is not null) throw new HttpRequestException(FailWith);
            _credentials.Remove((request.EmployeeNumber, request.GroupCode));
        }
        return Task.FromResult($"stub-{request.CommandId:N}");
    }

    public Task<IReadOnlyList<ExternalCredential>> ListAsync(string groupCode, CancellationToken ct)
    {
        lock (_gate)
            return Task.FromResult<IReadOnlyList<ExternalCredential>>(_credentials.Where(c => c.Group == groupCode).Select(c => new ExternalCredential(c.Employee, c.Group)).ToList());
    }

    /// <summary>Lets a test plant a credential the platform "still has", so reconciliation has something to correct.</summary>
    public void Seed(string employeeNumber, string groupCode) { lock (_gate) _credentials.Add((employeeNumber, groupCode)); }
    public bool Has(string employeeNumber, string groupCode) { lock (_gate) return _credentials.Contains((employeeNumber, groupCode)); }
    public void Reset() { lock (_gate) { Calls.Clear(); _credentials.Clear(); FailWith = null; } }
}

/// <summary>
/// HTTP client for the vendor API against a small JSON contract, to be adjusted once the platform is confirmed:
///   POST {base}/credentials/grant   { commandId, employeeNumber, name, group, groupExternalId, building } → { reference }
///   POST {base}/credentials/revoke  same body → { reference }
///   GET  {base}/credentials?group=  → [ { employeeNumber, group } ]
/// The API key travels as a bearer token. Non-2xx answers throw, which the dispatcher turns into a retry.
/// </summary>
public sealed class HttpAccessControlProvider(IHttpClientFactory factory, IOptions<AccessControlOptions> options) : IAccessControlProvider
{
    public const string ClientName = "access-control";
    public string Name => "http";
    public string? BaseUrl { get; set; }

    private HttpClient Client()
    {
        if (string.IsNullOrWhiteSpace(BaseUrl)) throw new InvalidOperationException("The access-control base URL is not configured.");
        var http = factory.CreateClient(ClientName);
        http.BaseAddress = new Uri(BaseUrl.TrimEnd('/') + "/");
        http.Timeout = TimeSpan.FromSeconds(Math.Max(5, options.Value.TimeoutSeconds));
        if (!string.IsNullOrEmpty(options.Value.ApiKey)) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ApiKey);
        return http;
    }

    private sealed record CommandBody(Guid CommandId, string EmployeeNumber, string Name, string Group, string? GroupExternalId, string? Building);
    private sealed record ReferenceBody(string? Reference);
    private sealed record CredentialBody(string EmployeeNumber, string Group);

    public Task<string> GrantAsync(AccessCredentialRequest r, CancellationToken ct) => PostAsync("credentials/grant", r, ct);
    public Task<string> RevokeAsync(AccessCredentialRequest r, CancellationToken ct) => PostAsync("credentials/revoke", r, ct);

    private async Task<string> PostAsync(string path, AccessCredentialRequest r, CancellationToken ct)
    {
        using var http = Client();
        using var resp = await http.PostAsJsonAsync(path, new CommandBody(r.CommandId, r.EmployeeNumber, r.WorkerName, r.GroupCode, r.GroupExternalId, r.BuildingCode), ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"{path} → {(int)resp.StatusCode} {resp.ReasonPhrase}: {Truncate(await resp.Content.ReadAsStringAsync(ct))}");
        var body = await resp.Content.ReadFromJsonAsync<ReferenceBody>(ct);
        return body?.Reference ?? r.CommandId.ToString("N");
    }

    public async Task<IReadOnlyList<ExternalCredential>> ListAsync(string groupCode, CancellationToken ct)
    {
        using var http = Client();
        var list = await http.GetFromJsonAsync<List<CredentialBody>>($"credentials?group={Uri.EscapeDataString(groupCode)}", ct) ?? [];
        return list.Select(c => new ExternalCredential(c.EmployeeNumber, c.Group)).ToList();
    }

    private static string Truncate(string s) => s.Length <= 300 ? s : s[..300];
}
