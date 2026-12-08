using Accommodation.Mobile.Services.Data;

namespace Accommodation.Mobile.Services.Api;

public enum ApiEnvironmentName { Development, Staging, Production }

/// <summary>One server the app can talk to. <see cref="Url"/> always ends with a slash.</summary>
public sealed record ApiEnvironment(ApiEnvironmentName Name, string Url)
{
    public Uri BaseAddress { get; } = new(Url.EndsWith('/') ? Url : Url + "/");
}

/// <summary>
/// The single place that knows which server the app talks to. Every HttpClient, the sign-in flow,
/// the token refresh and the sync queue go through <see cref="BaseAddress"/> (see
/// <see cref="ApiBaseAddressHandler"/>), so nothing caches the URL. The tester's choice lives in
/// Preferences; without one the build-time default applies (Development in Debug, Production in Release).
/// </summary>
public sealed class ApiEnvironmentService
{
    private readonly IPreferences _prefs;
    private readonly LocalDb _db;
    private ApiEnvironment _current;

    public ApiEnvironmentService(IPreferences prefs, LocalDb db)
    {
        _prefs = prefs;
        _db = db;
        All = new ApiEnvironment[]
        {
            new(ApiEnvironmentName.Development, DevelopmentUrl()),
            new(ApiEnvironmentName.Staging, AppConfig.StagingUrl),
            new(ApiEnvironmentName.Production, AppConfig.ProductionUrl)
        };
        _current = Find(_prefs.Get(AppConfig.PrefApiEnvironment, AppConfig.DefaultApiEnvironment));
    }

    public IReadOnlyList<ApiEnvironment> All { get; }
    public ApiEnvironment Current => _current;
    public Uri BaseAddress => _current.BaseAddress;

    /// <summary>Raised after a switch, once the tokens, cache and queue are gone.</summary>
    public event Action? Changed;

    /// <summary>
    /// Points the app at another server. The caller signs the user out first (the refresh token is
    /// revoked on the old server); this method wipes everything that belongs to the old server - the
    /// SQLite caches with their pending operations and the remembered building - then persists the choice.
    /// </summary>
    public async Task SwitchAsync(ApiEnvironmentName name)
    {
        var target = All.First(e => e.Name == name);
        if (target.Name == _current.Name) return;

        await _db.DeleteAllAsync();
        _prefs.Remove(AppConfig.PrefLastBuilding);
        _prefs.Set(AppConfig.PrefApiEnvironment, name.ToString());
        _current = target;
        Changed?.Invoke();
    }

    private ApiEnvironment Find(string? name) =>
        All.FirstOrDefault(e => string.Equals(e.Name.ToString(), name, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    private static string DevelopmentUrl()
    {
        if (DeviceInfo.Platform == DevicePlatform.Android) return AppConfig.DevelopmentAndroidUrl;
#if DEBUG
        // Desktop debugging: ACCOMMODATION_API_URL lets a second API instance (another branch, another port) be targeted without a rebuild.
        if (Environment.GetEnvironmentVariable("ACCOMMODATION_API_URL") is { Length: > 0 } url) return url;
#endif
        return AppConfig.DevelopmentUrl;
    }
}

/// <summary>
/// Outermost handler of both HttpClients. The clients are created once (the typed client lives in
/// singletons such as the SyncQueue), so their BaseAddress is only the environment at creation time.
/// This handler re-targets every request at the environment chosen now, so a switch takes effect
/// immediately without rebuilding the service graph.
/// </summary>
public sealed class ApiBaseAddressHandler(ApiEnvironmentService env) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var current = env.BaseAddress;
        if (request.RequestUri is { IsAbsoluteUri: true } uri && !current.IsBaseOf(uri)
            && env.All.Select(e => e.BaseAddress).FirstOrDefault(b => b.IsBaseOf(uri)) is { } old)
        {
            // Built against another environment's base: keep the route, replace the base. An absolute address on
            // any other host was meant for that host and is left alone (rewriting it would send it, with the
            // bearer token added further in, to the API instead).
            request.RequestUri = new Uri(current, old.MakeRelativeUri(uri).ToString());
        }
        return base.SendAsync(request, ct);
    }
}
