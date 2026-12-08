using System.Reflection;

namespace Accommodation.Mobile;

/// <summary>
/// Build-time configuration. No secrets here: the APK/IPA is readable.
/// The API addresses per environment and the default environment are MSBuild properties
/// (<c>ApiEnvironment</c>, <c>ApiStagingUrl</c>, <c>ApiProductionUrl</c> in the .csproj, overridable with
/// <c>-p:</c> on the command line) baked into the assembly as <see cref="AssemblyMetadataAttribute"/>.
/// The environment the app actually talks to is chosen at runtime by
/// <see cref="Services.Api.ApiEnvironmentService"/> (Preferences, picker on the sign-in page).
/// </summary>
public static class AppConfig
{
    /// <summary>Development API as seen from the Android emulator (10.0.2.2 is the host machine's loopback).</summary>
    public const string DevelopmentAndroidUrl = "https://10.0.2.2:7201/";
    public const string DevelopmentUrl = "https://localhost:7201/";

    /// <summary>Environment chosen at build time (<c>-p:ApiEnvironment=Staging</c>); Development in Debug, Production in Release.</summary>
    public static string DefaultApiEnvironment => BuildMetadata("ApiEnvironment") ?? "Development";
    public static string StagingUrl => BuildMetadata("ApiStagingUrl") ?? "https://accommodation-api-staging.cpc.example.com/";
    public static string ProductionUrl => BuildMetadata("ApiProductionUrl") ?? "https://accommodation-api.cpc.example.com/";

    /// <summary>
    /// A room count is submitted against the data the clerk was looking at (SnapshotAt). Older
    /// baselines are refused locally; the API applies the same 24 h rule and answers 409.
    /// </summary>
    public static readonly TimeSpan MaxSnapshotAge = TimeSpan.FromHours(24);

    public const string PrefCulture = "app_culture";
    public const string PrefThemeChoice = "app_theme_choice";
    public const string PrefShowHijri = "show_hijri";
    public const string PrefLastBuilding = "last_building";
    public const string PrefApiEnvironment = "api_environment";
    /// <summary>Last answer of GET api/public/app-version, per server (suffix ":{environment}"); used when the API is unreachable.</summary>
    public const string PrefAppVersionAnswer = "app_version_answer";
    /// <summary>Day (yyyy-MM-dd) the "new version available" banner was dismissed; it comes back the next day.</summary>
    public const string PrefUpdateBannerDismissed = "update_banner_dismissed";

    private static string? BuildMetadata(string key) =>
        typeof(AppConfig).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value is { Length: > 0 } value ? value : null;
}
