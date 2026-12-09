namespace Accommodation.Mobile.Services.Api;

/// <summary>
/// Whether the API answered the last call. Connectivity only says whether the device has a network; a reachable
/// network with an unreachable API (server down, wrong Wi-Fi, VPN off) looks exactly like being offline to the user,
/// so the strip under the app bar and the list pages treat both the same. Set by <see cref="ReachabilityHandler"/> on
/// every request, cleared by the next request that gets any HTTP answer at all.
/// </summary>
public sealed class ApiReachability
{
    private readonly object _gate = new();

    /// <summary>True after a call failed to reach the API (connection refused, DNS, timeout) and none has succeeded since.</summary>
    public bool Unreachable { get; private set; }
    public DateTime? UnreachableSinceUtc { get; private set; }

    public event Action? Changed;

    public void MarkFailed()
    {
        lock (_gate)
        {
            if (Unreachable) return;
            Unreachable = true;
            UnreachableSinceUtc = DateTime.UtcNow;
        }
        Changed?.Invoke();
    }

    public void MarkReachable()
    {
        lock (_gate)
        {
            if (!Unreachable) return;
            Unreachable = false;
            UnreachableSinceUtc = null;
        }
        Changed?.Invoke();
    }
}

/// <summary>Outermost handler of both API clients: records whether the request got through to the server.</summary>
public sealed class ReachabilityHandler(ApiReachability reachability) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            var response = await base.SendAsync(request, ct);
            reachability.MarkReachable();                       // any status code means the server answered
            return response;
        }
        catch (HttpRequestException) { reachability.MarkFailed(); throw; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { reachability.MarkFailed(); throw; }
    }
}
