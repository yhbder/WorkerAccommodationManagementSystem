using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Accommodation.Contracts.Common;

/// <summary>
/// A location as the office records it: the address as Google Maps displays it, the coordinates of the map pin,
/// Google's place id when the location was picked from a search, and the Saudi National Address Short Address
/// (4 letters + 4 digits, e.g. RRRD2929), which is typed by hand and never derived from the map.
/// Shared by buildings, employers and employer contacts.
/// </summary>
public sealed record AddressDto(
    string? Line = null,
    string? ShortAddress = null,
    double? Latitude = null,
    double? Longitude = null,
    string? PlaceId = null)
{
    public static readonly AddressDto Empty = new();

    [JsonIgnore] public bool IsEmpty => string.IsNullOrWhiteSpace(Line) && string.IsNullOrWhiteSpace(ShortAddress) && !HasCoordinates;
    [JsonIgnore] public bool HasCoordinates => Latitude is not null && Longitude is not null;

    /// <summary>The "Open in Google Maps" link for the pin, or null without coordinates.</summary>
    [JsonIgnore] public string? MapsUrl => HasCoordinates ? AddressRules.MapsUrl(Latitude!.Value, Longitude!.Value) : null;
}

/// <summary>Validation shared by the API (authoritative) and the web forms (early feedback).</summary>
public static partial class AddressRules
{
    public const int LineMaxLength = 500;
    public const int PlaceIdMaxLength = 200;
    public const int MobileMaxLength = 30;

    /// <summary>Saudi National Address Short Address: four letters then four digits.</summary>
    [GeneratedRegex("^[A-Z]{4}[0-9]{4}$")]
    private static partial Regex ShortAddressRegex();

    /// <summary>
    /// A Saudi mobile number as people write it (05x xxx xxxx, +966 5x xxx xxxx, 00966…, 5xxxxxxxx) with optional spaces
    /// or dashes, or any international number in + form. The value is stored exactly as typed.
    /// </summary>
    [GeneratedRegex(@"^(?:(?:\+|00)966|0)?5[0-9]{8}$")]
    private static partial Regex SaudiMobileRegex();

    [GeneratedRegex(@"^\+[1-9][0-9]{6,14}$")]
    private static partial Regex InternationalRegex();

    /// <summary>Upper-cases and trims a Short Address; null when blank.</summary>
    public static string? NormalizeShortAddress(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    public static bool IsValidShortAddress(string? value) =>
        string.IsNullOrWhiteSpace(value) || ShortAddressRegex().IsMatch(NormalizeShortAddress(value)!);

    public static bool IsValidMobile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var compact = value.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "");
        return SaudiMobileRegex().IsMatch(compact) || InternationalRegex().IsMatch(compact);
    }

    public static bool IsValidLatitude(double? value) => value is null || (value >= -90 && value <= 90 && !double.IsNaN(value.Value));
    public static bool IsValidLongitude(double? value) => value is null || (value >= -180 && value <= 180 && !double.IsNaN(value.Value));

    public static string MapsUrl(double latitude, double longitude) =>
        $"https://www.google.com/maps/search/?api=1&query={latitude.ToString("0.######", CultureInfo.InvariantCulture)},{longitude.ToString("0.######", CultureInfo.InvariantCulture)}";
}
