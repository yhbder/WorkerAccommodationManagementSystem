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
            : "https://localhost:7201/";
#else
        "https://accommodation-api.cpc.example.com/";
#endif

    /// <summary>Snapshots older than this cannot be submitted as an inventory report.</summary>
    public static readonly TimeSpan MaxSnapshotAge = TimeSpan.FromHours(12);

    public const string PrefCulture = "app_culture";
    public const string PrefThemeChoice = "app_theme_choice";
    public const string PrefShowHijri = "show_hijri";
    public const string PrefLastBuilding = "last_building";
}
