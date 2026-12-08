namespace Accommodation.Api.Infrastructure;

/// <summary>
/// What the API accepts from the field app (section "MobileApp"). Exposed anonymously by
/// <c>GET api/public/app-version</c>; the app compares its own version at start-up. Raising
/// <see cref="MinimumVersion"/> is a configuration change on the API: old devices are then told to update
/// instead of failing on changed endpoints. No redeploy of the app is involved.
/// </summary>
public sealed class MobileAppOptions
{
    public const string Section = "MobileApp";

    /// <summary>Oldest app version still allowed to sign in; below it the app shows the blocking update page.</summary>
    public string MinimumVersion { get; set; } = "1.0";
    /// <summary>Newest released version; below it (but at or above the minimum) the app shows a dismissible banner.</summary>
    public string LatestVersion { get; set; } = "1.0";
    /// <summary>Where the device gets the new version: the MDM portal, a store page or an .appinstaller address. Nothing store-specific is assumed.</summary>
    public string? DownloadUrl { get; set; }
    /// <summary>Optional text shown on the update page instead of the app's default message.</summary>
    public string? Message { get; set; }
}
