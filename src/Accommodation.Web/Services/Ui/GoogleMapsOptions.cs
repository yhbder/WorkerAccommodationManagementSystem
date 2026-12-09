namespace Accommodation.Web.Services.Ui;

/// <summary>
/// Google Maps JavaScript API settings for the address card. The key is never committed: Development keeps it in
/// user secrets (GoogleMaps:ApiKey), servers set the environment variable GoogleMaps__ApiKey. Without a key the
/// address card hides the map and search and the office types the address and coordinates by hand.
/// </summary>
public sealed class GoogleMapsOptions
{
    public const string Section = "GoogleMaps";

    /// <summary>A browser key restricted to the office app's HTTP referrers, with Maps JavaScript API, Places API and Geocoding API enabled.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Optional cloud map id (needed for advanced markers); DEMO_MAP_ID works for development.</summary>
    public string MapId { get; set; } = "DEMO_MAP_ID";

    /// <summary>Region bias for search results (ccTLD).</summary>
    public string Region { get; set; } = "SA";

    /// <summary>Default map centre when a record has no coordinates yet (Dammam).</summary>
    public double DefaultLatitude { get; set; } = 26.4207;
    public double DefaultLongitude { get; set; } = 50.0888;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
