using System.Text.Json;
using Accommodation.Contracts.Public;
using Accommodation.Mobile.Services.Api;
using Accommodation.Mobile.Services.Auth;

namespace Accommodation.Mobile.Services.Device;

public enum AppVersionState
{
    /// <summary>No answer yet, or none reachable: the app carries on (fail open).</summary>
    Unknown,
    UpToDate,
    /// <summary>At or above the minimum but below the latest: a dismissible banner, once a day.</summary>
    UpdateAvailable,
    /// <summary>Below the minimum the API accepts: the blocking /update-required page.</summary>
    UpdateRequired
}

/// <summary>
/// Version gate (docs/mobile-distribution.md section 5.2). At start and after a server switch, <see cref="CheckAsync"/>
/// asks <c>GET api/public/app-version</c> (anonymous, 5 s budget) and compares <c>AppInfo.Current.Version</c> with
/// the answer. The field app must work without a connection, so an unreachable API falls back to the last answer
/// stored in Preferences for the same server, and to "unknown" on a fresh install: only a successful answer that
/// says "too old" blocks. The comparison is always made against the version installed now, so an app updated
/// while offline is not blocked by a stale stored answer.
/// </summary>
public sealed class AppVersionService(IHttpClientFactory http, IPreferences prefs, IConnectivity net, ApiEnvironmentService env)
{
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    public AppVersionState State { get; private set; }
    public AppVersionDto? Answer { get; private set; }
    public Version Installed => AppInfo.Current.Version;

    /// <summary>Raised after every check and when the banner is dismissed.</summary>
    public event Action? Changed;

    public async Task<AppVersionState> CheckAsync(CancellationToken ct = default)
    {
        AppVersionDto? answer = null;
        if (net.NetworkAccess == NetworkAccess.Internet)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(Budget);
                // The plain (no bearer) client: the endpoint is anonymous and the user may not be signed in yet.
                answer = await http.CreateClient(ApiAccountService.AuthClientName)
                    .GetFromJsonAsync<AppVersionDto>("api/public/app-version", ApiJson.Options, cts.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                answer = null;                                   // unreachable or not our API: fail open below
            }
        }

        if (answer is not null) prefs.Set(StoreKey, JsonSerializer.Serialize(answer, ApiJson.Options));
        else answer = Stored();

        Answer = answer;
        State = Evaluate(answer, Installed);
        Changed?.Invoke();
        return State;
    }

    /// <summary>Visible when an update is available and the banner was not dismissed today.</summary>
    public bool ShouldShowBanner =>
        State == AppVersionState.UpdateAvailable && prefs.Get(AppConfig.PrefUpdateBannerDismissed, "") != Today;

    public void DismissBanner()
    {
        prefs.Set(AppConfig.PrefUpdateBannerDismissed, Today);
        Changed?.Invoke();
    }

    public static AppVersionState Evaluate(AppVersionDto? answer, Version installed)
    {
        if (answer is null) return AppVersionState.Unknown;
        if (Parse(answer.MinimumVersion) is { } min && installed < min) return AppVersionState.UpdateRequired;
        if (Parse(answer.LatestVersion) is { } latest && installed < latest) return AppVersionState.UpdateAvailable;
        return AppVersionState.UpToDate;
    }

    /// <summary>"1", "1.2", "1.2.3" and "1.2.3.4" all compare; anything else is ignored (fail open).</summary>
    public static Version? Parse(string? text)
    {
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (!t.Contains('.')) t += ".0";
        return Version.TryParse(t, out var v) ? v : null;
    }

    private static string Today => DateTime.Today.ToString("yyyy-MM-dd");
    private string StoreKey => $"{AppConfig.PrefAppVersionAnswer}:{env.Current.Name}";

    private AppVersionDto? Stored()
    {
        try
        {
            var json = prefs.Get<string?>(StoreKey, null);
            return string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<AppVersionDto>(json, ApiJson.Options);
        }
        catch { return null; }
    }
}
