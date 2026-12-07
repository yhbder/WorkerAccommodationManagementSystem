namespace Accommodation.Mobile;

/// <summary>
/// Build-time configuration. No secrets here: the APK/IPA is readable.
/// </summary>
public static class AppConfig
{
    public static string ApiBaseUrl =>
#if DEBUG
        DeviceInfo.Platform == DevicePlatform.Android
            ? "https://10.0.2.2:7201/"      // Android emulator -> host machine
            // Desktop debugging: ACCOMMODATION_API_URL lets a second API instance (another branch, another port) be targeted without a rebuild.
            : Environment.GetEnvironmentVariable("ACCOMMODATION_API_URL") is { Length: > 0 } url ? url : "https://localhost:7201/";
#else
        "https://accommodation-api.cpc.example.com/";
#endif

    /// <summary>
    /// A room count is submitted against the data the clerk was looking at (SnapshotAt). Older
    /// baselines are refused locally; the API applies the same 24 h rule and answers 409.
    /// </summary>
    public static readonly TimeSpan MaxSnapshotAge = TimeSpan.FromHours(24);

    public const string PrefCulture = "app_culture";
    public const string PrefThemeChoice = "app_theme_choice";
    public const string PrefShowHijri = "show_hijri";
    public const string PrefLastBuilding = "last_building";
}
