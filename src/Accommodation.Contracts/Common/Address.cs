using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Accommodation.Contracts.Common;

/// <summary>
/// A location as the office records it, in the Saudi National Address layout: building number, street, district,
/// city, region, postal code and additional number, the country, the Short Address (4 letters + 4 digits, e.g.
/// RRRD2929, typed by hand and never derived from the map), the coordinates of the map pin and Google's place id
/// when the pin was picked from a search. <see cref="Line"/> is the address on one line: what Google Maps shows
/// for a picked pin, otherwise the parts composed by the API. Shared by buildings, employers and employer contacts.
/// </summary>
public sealed record AddressDto(
    string? Line = null,
    string? ShortAddress = null,
    double? Latitude = null,
    double? Longitude = null,
    string? PlaceId = null,
    string? BuildingNumber = null,
    string? Street = null,
    string? District = null,
    string? City = null,
    string? Region = null,
    string? Country = null,
    string? PostalCode = null,
    string? AdditionalNumber = null)
{
    public static readonly AddressDto Empty = new();

    [JsonIgnore] public bool IsEmpty => string.IsNullOrWhiteSpace(Line) && string.IsNullOrWhiteSpace(ShortAddress) && !HasCoordinates && !HasParts;
    [JsonIgnore] public bool HasCoordinates => Latitude is not null && Longitude is not null;
    [JsonIgnore] public bool HasParts => AddressRules.HasParts(BuildingNumber, Street, District, City, Region, Country, PostalCode, AdditionalNumber);

    /// <summary>The "Open in Google Maps" link for the pin, or null without coordinates.</summary>
    [JsonIgnore] public string? MapsUrl => HasCoordinates ? AddressRules.MapsUrl(Latitude!.Value, Longitude!.Value) : null;

    /// <summary>The address on one line: <see cref="Line"/>, else the parts composed in the National Address order.</summary>
    [JsonIgnore] public string? Display => !string.IsNullOrWhiteSpace(Line) ? Line : AddressRules.Compose(BuildingNumber, Street, District, City, Region, Country, PostalCode, AdditionalNumber);
}

/// <summary>Validation shared by the API (authoritative) and the web forms (early feedback).</summary>
public static partial class AddressRules
{
    public const int LineMaxLength = 500;
    public const int PlaceIdMaxLength = 200;
    public const int MobileMaxLength = 30;
    public const int PhoneMaxLength = 30;
    public const int StreetMaxLength = 200;
    public const int DistrictMaxLength = 200;
    public const int CityMaxLength = 100;
    public const int RegionMaxLength = 100;
    public const int CountryMaxLength = 100;
    public const int NumberMaxLength = 10;
    public const string DefaultCountry = "Saudi Arabia";

    /// <summary>Saudi National Address Short Address: four letters then four digits.</summary>
    [GeneratedRegex("^[A-Z]{4}[0-9]{4}$")]
    private static partial Regex ShortAddressRegex();

    /// <summary>National Address building number and additional number: four digits.</summary>
    [GeneratedRegex("^[0-9]{4}$")]
    private static partial Regex FourDigitsRegex();

    /// <summary>Saudi postal code: five digits.</summary>
    [GeneratedRegex("^[0-9]{5}$")]
    private static partial Regex PostalCodeRegex();

    /// <summary>
    /// A Saudi mobile number as people write it (05x xxx xxxx, +966 5x xxx xxxx, 00966…, 5xxxxxxxx) with optional spaces
    /// or dashes, or any international number in + form. The value is stored exactly as typed.
    /// </summary>
    [GeneratedRegex(@"^(?:(?:\+|00)966|0)?5[0-9]{8}$")]
    private static partial Regex SaudiMobileRegex();

    /// <summary>A Saudi landline (01x xxx xxxx, +966 1x xxx xxxx) with optional spaces or dashes; international numbers in + form are accepted too.</summary>
    [GeneratedRegex(@"^(?:(?:\+|00)966|0)?1[0-9]{8}$")]
    private static partial Regex SaudiLandlineRegex();

    [GeneratedRegex(@"^\+[1-9][0-9]{6,14}$")]
    private static partial Regex InternationalRegex();

    /// <summary>Upper-cases and trims a Short Address; null when blank.</summary>
    public static string? NormalizeShortAddress(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    public static bool IsValidShortAddress(string? value) =>
        string.IsNullOrWhiteSpace(value) || ShortAddressRegex().IsMatch(NormalizeShortAddress(value)!);

    public static bool IsValidBuildingNumber(string? value) => string.IsNullOrWhiteSpace(value) || FourDigitsRegex().IsMatch(value.Trim());
    public static bool IsValidAdditionalNumber(string? value) => string.IsNullOrWhiteSpace(value) || FourDigitsRegex().IsMatch(value.Trim());
    public static bool IsValidPostalCode(string? value) => string.IsNullOrWhiteSpace(value) || PostalCodeRegex().IsMatch(value.Trim());

    private static string Compact(string value) => value.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "");

    public static bool IsValidMobile(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var compact = Compact(value);
        return SaudiMobileRegex().IsMatch(compact) || InternationalRegex().IsMatch(compact);
    }

    /// <summary>A landline (office) number: Saudi 01x form or any international number starting with +.</summary>
    public static bool IsValidPhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var compact = Compact(value);
        return SaudiLandlineRegex().IsMatch(compact) || SaudiMobileRegex().IsMatch(compact) || InternationalRegex().IsMatch(compact);
    }

    public static bool IsValidLatitude(double? value) => value is null || (value >= -90 && value <= 90 && !double.IsNaN(value.Value));
    public static bool IsValidLongitude(double? value) => value is null || (value >= -180 && value <= 180 && !double.IsNaN(value.Value));

    public static bool HasParts(params string?[] parts) => parts.Any(p => !string.IsNullOrWhiteSpace(p));

    /// <summary>
    /// The National Address on one line: "6658 King Fahad Road, Ash Sharafiyah District, Jeddah 23213 – 3327, Makkah Province, Saudi Arabia".
    /// Null when every part is blank.
    /// </summary>
    public static string? Compose(string? buildingNumber, string? street, string? district, string? city, string? region, string? country, string? postalCode, string? additionalNumber)
    {
        static string? T(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var pieces = new List<string>();
        var first = string.Join(" ", new[] { T(buildingNumber), T(street) }.Where(s => s is not null));
        if (first.Length > 0) pieces.Add(first);
        if (T(district) is { } d) pieces.Add(d);
        var cityLine = T(city);
        var codes = string.Join(" – ", new[] { T(postalCode), T(additionalNumber) }.Where(s => s is not null));
        if (cityLine is not null && codes.Length > 0) cityLine += " " + codes; else if (cityLine is null && codes.Length > 0) cityLine = codes;
        if (cityLine is not null) pieces.Add(cityLine);
        if (T(region) is { } r && !string.Equals(r, city?.Trim(), StringComparison.OrdinalIgnoreCase)) pieces.Add(r);
        if (T(country) is { } c) pieces.Add(c);
        return pieces.Count == 0 ? null : string.Join(", ", pieces);
    }

    public static string MapsUrl(double latitude, double longitude) =>
        $"https://www.google.com/maps/search/?api=1&query={latitude.ToString("0.######", CultureInfo.InvariantCulture)},{longitude.ToString("0.######", CultureInfo.InvariantCulture)}";
}
